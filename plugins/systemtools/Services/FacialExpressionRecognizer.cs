using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SystemTools.Shared;

namespace SystemTools.Services;

public sealed class DetectedFace
{
    public int Index { get; set; }

    /// <summary>检测框（原图坐标，已按仓库做法向外扩展 20%）。</summary>
    public int X1 { get; set; }
    public int Y1 { get; set; }
    public int X2 { get; set; }
    public int Y2 { get; set; }

    public string CropPath { get; set; } = string.Empty;
    public string ExpressionEn { get; set; } = string.Empty;
    public string ExpressionZh { get; set; } = string.Empty;
    public double ExpressionConfidence { get; set; }

    public string AiText { get; set; } = string.Empty;
    public string AiError { get; set; } = string.Empty;
}

public sealed class FaceAnalysisResult
{
    public string AnnotatedPath { get; set; } = string.Empty;
    public IReadOnlyList<DetectedFace> Faces { get; set; } = Array.Empty<DetectedFace>();
}

public sealed record FaceDetectionBox(int X1, int Y1, int X2, int Y2, float Score);

/// <summary>
/// 使用 AND-Q/Facial-Expression-Recognition 的 YOLOv11 人脸检测模型和表情分类模型（已导出为 ONNX）
/// 检测画面中的多张人脸，逐张裁剪并识别表情。
/// </summary>
public sealed class FacialExpressionRecognizer : IDisposable
{
    // 960 输入比上游默认的 640 更能检出课堂远景里的小人脸；
    // 640 输入在 640×480 教室抓拍上即使把置信度降到 0.5，也常只有 0–1 张。
    public const int FaceInputSize = 960;
    public const int EmotionInputSize = 224;
    private const float LetterboxFill = 114f;
    private const double FaceNmsIouThreshold = 0.7;

    private readonly InferenceSession _faceSession;
    private readonly InferenceSession? _emotionSession;
    private readonly string _faceInputName;
    private readonly string _emotionInputName = string.Empty;
    private readonly IReadOnlyList<(string En, string Zh)> _labels;

    public string FaceModelPath { get; }
    public string EmotionModelPath { get; }

    static FacialExpressionRecognizer()
    {
        RegisterOnnxRuntimeResolver();
    }

    public FacialExpressionRecognizer(bool loadEmotionModel = true)
    {
        var modelDirectory = ResolveModelDirectory(requireEmotionModel: loadEmotionModel);
        FaceModelPath = Path.Combine(modelDirectory, "yolov11n-face.onnx");
        EmotionModelPath = Path.Combine(modelDirectory, "fer2013_plus_best.onnx");

        if (!File.Exists(FaceModelPath))
        {
            throw new FileNotFoundException($"找不到人脸检测模型：{FaceModelPath}");
        }

        if (loadEmotionModel && !File.Exists(EmotionModelPath))
        {
            throw new FileNotFoundException($"找不到表情识别模型：{EmotionModelPath}");
        }

        var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = Math.Max(1, Math.Min(Environment.ProcessorCount, 4)),
            InterOpNumThreads = 1
        };

        _faceSession = new InferenceSession(FaceModelPath, options);
        _faceInputName = _faceSession.InputMetadata.Keys.First();
        if (loadEmotionModel)
        {
            _emotionSession = new InferenceSession(EmotionModelPath, options);
            _emotionInputName = _emotionSession.InputMetadata.Keys.First();
            _labels = LoadLabels(modelDirectory);
        }
        else
        {
            _labels = Array.Empty<(string En, string Zh)>();
        }
    }

    public static string ResolveModelDirectory(bool requireEmotionModel = true)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(GlobalConstants.Information.PluginFolder))
        {
            candidates.Add(Path.Combine(GlobalConstants.Information.PluginFolder, "Assets", "FacialExpression"));
        }

        try
        {
            candidates.Add(Path.Combine(DependencyPaths.GetFaceModelsDirectory(), "FacialExpression"));
        }
        catch
        {
            // 依赖目录不可用时只尝试插件目录。
        }

        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(candidate, "yolov11n-face.onnx")) &&
                (!requireEmotionModel || File.Exists(Path.Combine(candidate, "fer2013_plus_best.onnx"))))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            "找不到 FacialExpression 模型文件（yolov11n-face.onnx" +
            (requireEmotionModel ? "、fer2013_plus_best.onnx" : string.Empty) + "）。" +
            "请确认插件目录 Assets\\FacialExpression 完整，或把它们放到 Cache\\SystemTools\\Models\\FacialExpression。");
    }

    /// <summary>
    /// 仅供后台监控使用：只运行人脸检测，不加载/不运行表情分类模型，尽量节省 CPU。
    /// 返回的框已按上游做法向外扩展 20%，与 Analyze 的裁剪框一致。
    /// </summary>
    public IReadOnlyList<FaceDetectionBox> DetectFacesOnly(
        Bitmap source,
        double confidenceThreshold,
        int maxFaces,
        CancellationToken cancellationToken = default)
    {
        var boxes = DetectFaces(source, confidenceThreshold, maxFaces, cancellationToken);
        return boxes
            .Select(box => new FaceDetectionBox(box.X1, box.Y1, box.X2, box.Y2, box.Score))
            .ToList();
    }

    public FaceAnalysisResult Analyze(
        string imagePath,
        string outputDirectory,
        double confidenceThreshold,
        int maxFaces,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            throw new FileNotFoundException($"找不到待分析图片：{imagePath}");
        }

        Directory.CreateDirectory(outputDirectory);

        using var source = new Bitmap(imagePath);
        using var sourceArgb = source.Clone(
            new Rectangle(0, 0, source.Width, source.Height),
            PixelFormat.Format32bppArgb);

        var boxes = DetectFaces(sourceArgb, confidenceThreshold, maxFaces, cancellationToken);
        logger.LogInformation("人脸检测完成：检测到 {Count} 张人脸（阈值 {Threshold:F2}）", boxes.Count, confidenceThreshold);

        var faces = new List<DetectedFace>();
        for (int i = 0; i < boxes.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var box = boxes[i];
            int x1 = box.X1;
            int y1 = box.Y1;
            int x2 = box.X2;
            int y2 = box.Y2;
            if (x2 - x1 < 2 || y2 - y1 < 2)
            {
                continue;
            }

            var cropPath = Path.Combine(outputDirectory, $"face-{i + 1:00}.png");
            using (var crop = sourceArgb.Clone(new Rectangle(x1, y1, x2 - x1, y2 - y1), PixelFormat.Format32bppArgb))
            {
                crop.Save(cropPath, ImageFormat.Png);

                var (labelEn, labelZh, probability) = ClassifyEmotion(crop, cancellationToken);
                faces.Add(new DetectedFace
                {
                    Index = i + 1,
                    X1 = x1,
                    Y1 = y1,
                    X2 = x2,
                    Y2 = y2,
                    CropPath = cropPath,
                    ExpressionEn = labelEn,
                    ExpressionZh = labelZh,
                    ExpressionConfidence = probability
                });

                logger.LogInformation(
                    "人脸 #{Index}: bbox=({X1},{Y1})-({X2},{Y2}) 表情={Emotion} 置信度={Confidence:F2} 裁剪={CropPath}",
                    i + 1, x1, y1, x2, y2, labelZh, probability, cropPath);
            }
        }

        var annotatedPath = Path.Combine(outputDirectory, "annotated.png");
        SaveAnnotatedImage(sourceArgb, faces, annotatedPath);

        return new FaceAnalysisResult
        {
            AnnotatedPath = annotatedPath,
            Faces = faces
        };
    }

    private List<(int X1, int Y1, int X2, int Y2, float Score)> DetectFaces(
        Bitmap source,
        double confidenceThreshold,
        int maxFaces,
        CancellationToken cancellationToken)
    {
        int width = source.Width;
        int height = source.Height;
        using var letterbox = CreateLetterboxBitmap(source, FaceInputSize, out double scale, out int padX, out int padY);
        var tensor = CreateDetectionTensor(letterbox);

        using var results = _faceSession.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor(_faceInputName, tensor)
        });

        var first = results.First();
        var tensorOutput = first.AsTensor<float>();
        var dims = tensorOutput.Dimensions.ToArray();
        var raw = first.AsEnumerable<float>().ToArray();

        int anchors;
        bool channelFirst;
        if (dims.Length == 3 && dims[1] == 5)
        {
            channelFirst = true;
            anchors = dims[2];
        }
        else if (dims.Length == 3 && dims[2] == 5)
        {
            channelFirst = false;
            anchors = dims[1];
        }
        else
        {
            throw new InvalidDataException(
                $"无法识别的人脸检测输出形状：[{string.Join(",", dims)}]，预期 [1,5,N] 或 [1,N,5]。");
        }

        float Value(int channel, int anchor) =>
            channelFirst ? raw[(channel * anchors) + anchor] : raw[(anchor * 5) + channel];

        var candidates = new List<(float X1, float Y1, float X2, float Y2, float Score)>();
        float threshold = (float)Math.Clamp(confidenceThreshold, 0.01, 0.99);
        for (int a = 0; a < anchors; a++)
        {
            if ((a & 1023) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            float score = Value(4, a);
            if (score < threshold)
            {
                continue;
            }

            float cx = Value(0, a);
            float cy = Value(1, a);
            float bw = Value(2, a);
            float bh = Value(3, a);

            float x1 = (float)((cx - (bw / 2) - padX) / scale);
            float y1 = (float)((cy - (bh / 2) - padY) / scale);
            float x2 = (float)((cx + (bw / 2) - padX) / scale);
            float y2 = (float)((cy + (bh / 2) - padY) / scale);

            x1 = Math.Clamp(x1, 0, width);
            y1 = Math.Clamp(y1, 0, height);
            x2 = Math.Clamp(x2, 0, width);
            y2 = Math.Clamp(y2, 0, height);
            if (x2 - x1 < 2 || y2 - y1 < 2)
            {
                continue;
            }

            candidates.Add((x1, y1, x2, y2, score));
        }

        var kept = Nms(candidates, FaceNmsIouThreshold).Take(Math.Max(1, maxFaces)).ToList();
        kept.Sort((a, b) => a.X1.CompareTo(b.X1));

        var result = new List<(int X1, int Y1, int X2, int Y2, float Score)>();
        foreach (var candidate in kept)
        {
            int x1 = (int)candidate.X1;
            int y1 = (int)candidate.Y1;
            int x2 = (int)candidate.X2;
            int y2 = (int)candidate.Y2;

            // 与 AND-Q/Facial-Expression-Recognition 一致：向四周扩展 20% 后再裁剪，
            // 让表情模型能看到更完整的脸部轮廓。
            int expandX = (int)((x2 - x1) * 0.2);
            int expandY = (int)((y2 - y1) * 0.2);
            x1 = Math.Max(0, x1 - expandX);
            y1 = Math.Max(0, y1 - expandY);
            x2 = Math.Min(width, x2 + expandX);
            y2 = Math.Min(height, y2 + expandY);
            if (x2 - x1 >= 2 && y2 - y1 >= 2)
            {
                result.Add((x1, y1, x2, y2, candidate.Score));
            }
        }

        return result;
    }

    private (string En, string Zh, double Probability) ClassifyEmotion(Bitmap faceCrop, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_emotionSession is null)
        {
            throw new InvalidOperationException("创建识别器时未加载表情分类模型。");
        }

        using var gray = CreateGrayscaleBitmap(faceCrop);
        using var emotionBitmap = CreateCenterCropSquare(gray, EmotionInputSize);
        var tensor = CreateEmotionTensor(emotionBitmap);
        using var results = _emotionSession.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor(_emotionInputName, tensor)
        });

        var probabilities = results.First().AsEnumerable<float>().ToArray();
        if (probabilities.Length == 0)
        {
            return ("unknown", "未知", 0);
        }

        int best = 0;
        for (int i = 1; i < probabilities.Length; i++)
        {
            if (probabilities[i] > probabilities[best])
            {
                best = i;
            }
        }

        var label = best < _labels.Count ? _labels[best] : (En: $"class_{best}", Zh: $"类别{best}");
        return (label.En, label.Zh, Math.Clamp(probabilities[best], 0, 1));
    }

    private static DenseTensor<float> CreateDetectionTensor(Bitmap letterbox)
    {
        int size = FaceInputSize;
        float[] input = new float[3 * size * size];
        var data = letterbox.LockBits(
            new Rectangle(0, 0, size, size),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[data.Stride * size];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            int area = size * size;
            for (int y = 0; y < size; y++)
            {
                int row = y * data.Stride;
                for (int x = 0; x < size; x++)
                {
                    int offset = row + (x * 4);
                    int index = (y * size) + x;
                    input[index] = pixels[offset + 2] / 255f;            // R
                    input[area + index] = pixels[offset + 1] / 255f;     // G
                    input[(2 * area) + index] = pixels[offset] / 255f;   // B
                }
            }
        }
        finally
        {
            letterbox.UnlockBits(data);
        }

        return new DenseTensor<float>(input, new[] { 1, 3, size, size });
    }

    private static DenseTensor<float> CreateEmotionTensor(Bitmap emotionBitmap)
    {
        int size = EmotionInputSize;
        float[] input = new float[3 * size * size];
        var data = emotionBitmap.LockBits(
            new Rectangle(0, 0, size, size),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[data.Stride * size];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            int area = size * size;
            for (int y = 0; y < size; y++)
            {
                int row = y * data.Stride;
                for (int x = 0; x < size; x++)
                {
                    int offset = row + (x * 4);
                    int index = (y * size) + x;
                    // 模型按灰度图训练：三个通道使用同一个灰度值，输入为 0~1 的 RGB。
                    float gray = (0.299f * pixels[offset + 2] + 0.587f * pixels[offset + 1] + 0.114f * pixels[offset]) / 255f;
                    input[index] = gray;
                    input[area + index] = gray;
                    input[(2 * area) + index] = gray;
                }
            }
        }
        finally
        {
            emotionBitmap.UnlockBits(data);
        }

        return new DenseTensor<float>(input, new[] { 1, 3, size, size });
    }

    private static Bitmap CreateLetterboxBitmap(Bitmap source, int size, out double scale, out int padX, out int padY)
    {
        scale = Math.Min((double)size / source.Width, (double)size / source.Height);
        int newWidth = (int)Math.Round(source.Width * scale);
        int newHeight = (int)Math.Round(source.Height * scale);
        padX = (size - newWidth) / 2;
        padY = (size - newHeight) / 2;

        var canvas = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(canvas);
        graphics.Clear(Color.FromArgb((int)LetterboxFill, (int)LetterboxFill, (int)LetterboxFill));
        graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.CompositingMode = CompositingMode.SourceCopy;
        graphics.DrawImage(source, new Rectangle(padX, padY, newWidth, newHeight));
        return canvas;
    }

    private static Bitmap CreateGrayscaleBitmap(Bitmap source)
    {
        var result = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        var srcData = source.LockBits(
            new Rectangle(0, 0, source.Width, source.Height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        var dstData = result.LockBits(
            new Rectangle(0, 0, result.Width, result.Height),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            var src = new byte[srcData.Stride * source.Height];
            var dst = new byte[dstData.Stride * source.Height];
            Marshal.Copy(srcData.Scan0, src, 0, src.Length);
            for (int y = 0; y < source.Height; y++)
            {
                int srcRow = y * srcData.Stride;
                int dstRow = y * dstData.Stride;
                for (int x = 0; x < source.Width; x++)
                {
                    int s = srcRow + (x * 4);
                    int d = dstRow + (x * 4);
                    byte gray = (byte)Math.Clamp(
                        (int)Math.Round(0.299 * src[s + 2] + 0.587 * src[s + 1] + 0.114 * src[s]),
                        0, 255);
                    dst[d] = gray;
                    dst[d + 1] = gray;
                    dst[d + 2] = gray;
                    dst[d + 3] = 255;
                }
            }

            Marshal.Copy(dst, 0, dstData.Scan0, dst.Length);
        }
        finally
        {
            source.UnlockBits(srcData);
            result.UnlockBits(dstData);
        }

        return result;
    }

    private static Bitmap CreateCenterCropSquare(Bitmap source, int size)
    {
        double scale = (double)size / Math.Min(source.Width, source.Height);
        int resizedWidth = Math.Max(size, (int)Math.Round(source.Width * scale));
        int resizedHeight = Math.Max(size, (int)Math.Round(source.Height * scale));

        using var resized = new Bitmap(resizedWidth, resizedHeight, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(resized))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.DrawImage(source, new Rectangle(0, 0, resizedWidth, resizedHeight));
        }

        int left = (resizedWidth - size) / 2;
        int top = (resizedHeight - size) / 2;
        return resized.Clone(new Rectangle(left, top, size, size), PixelFormat.Format32bppArgb);
    }

    private static List<(float X1, float Y1, float X2, float Y2, float Score)> Nms(
        List<(float X1, float Y1, float X2, float Y2, float Score)> candidates,
        double iouThreshold)
    {
        var ordered = candidates.OrderByDescending(candidate => candidate.Score).ToList();
        var kept = new List<(float X1, float Y1, float X2, float Y2, float Score)>();
        foreach (var candidate in ordered)
        {
            bool suppressed = false;
            foreach (var existing in kept)
            {
                if (IoU(candidate, existing) > iouThreshold)
                {
                    suppressed = true;
                    break;
                }
            }

            if (!suppressed)
            {
                kept.Add(candidate);
            }
        }

        return kept;
    }

    private static double IoU(
        (float X1, float Y1, float X2, float Y2, float Score) a,
        (float X1, float Y1, float X2, float Y2, float Score) b)
    {
        float interX1 = Math.Max(a.X1, b.X1);
        float interY1 = Math.Max(a.Y1, b.Y1);
        float interX2 = Math.Min(a.X2, b.X2);
        float interY2 = Math.Min(a.Y2, b.Y2);
        double interArea = Math.Max(0, interX2 - interX1) * Math.Max(0, interY2 - interY1);
        double areaA = Math.Max(0, a.X2 - a.X1) * Math.Max(0, a.Y2 - a.Y1);
        double areaB = Math.Max(0, b.X2 - b.X1) * Math.Max(0, b.Y2 - b.Y1);
        double union = areaA + areaB - interArea;
        return union <= 0 ? 0 : interArea / union;
    }

    private static void SaveAnnotatedImage(Bitmap source, IReadOnlyList<DetectedFace> faces, string path)
    {
        using var annotated = source.Clone(
            new Rectangle(0, 0, source.Width, source.Height),
            PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(annotated);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var boxPen = new Pen(Color.Lime, 2);
        using var labelBrush = new SolidBrush(Color.FromArgb(200, 0, 0, 0));
        using var textBrush = new SolidBrush(Color.White);
        using var font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold, GraphicsUnit.Pixel);

        foreach (var face in faces)
        {
            graphics.DrawRectangle(boxPen, face.X1, face.Y1, Math.Max(1, face.X2 - face.X1), Math.Max(1, face.Y2 - face.Y1));
            var text = $"#{face.Index} {face.ExpressionZh} {face.ExpressionConfidence:P0}";
            var textSize = graphics.MeasureString(text, font);
            float textX = Math.Clamp(face.X1, 0, Math.Max(0, source.Width - textSize.Width));
            float textY = face.Y1 - textSize.Height >= 0 ? face.Y1 - textSize.Height : Math.Min(source.Height - textSize.Height, face.Y2);
            graphics.FillRectangle(labelBrush, textX, textY, textSize.Width, textSize.Height);
            graphics.DrawString(text, font, textBrush, textX, textY);
        }

        annotated.Save(path, ImageFormat.Png);
    }

    private static IReadOnlyList<(string En, string Zh)> LoadLabels(string modelDirectory)
    {
        var fallback = new List<(string En, string Zh)>
        {
            ("anger", "愤怒"),
            ("disgust", "厌恶"),
            ("happiness", "高兴"),
            ("neutral", "中性"),
            ("sad", "悲伤"),
            ("surprise", "惊讶")
        };

        try
        {
            var path = Path.Combine(modelDirectory, "labels.json");
            if (!File.Exists(path))
            {
                return fallback;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("labels", out var labelsElement) ||
                labelsElement.ValueKind != JsonValueKind.Array)
            {
                return fallback;
            }

            var labels = new List<(string En, string Zh)>();
            foreach (var item in labelsElement.EnumerateArray())
            {
                var en = item.TryGetProperty("en", out var enElement) ? enElement.GetString() ?? string.Empty : string.Empty;
                var zh = item.TryGetProperty("zh", out var zhElement) ? zhElement.GetString() ?? string.Empty : string.Empty;
                if (!string.IsNullOrWhiteSpace(en))
                {
                    labels.Add((en, string.IsNullOrWhiteSpace(zh) ? en : zh));
                }
            }

            return labels.Count > 0 ? labels : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    /// <summary>
    /// Windows 的 System32 里也可能有同名 onnxruntime.dll（Windows ML），
    /// 默认 DllImport 会先加载它并报 OrtGetApiBase 入口点缺失。
    /// 这里把 ONNX Runtime 程序集的 native 解析固定到插件的 Cache\runtimes\win-x64\native。
    /// </summary>
    private static void RegisterOnnxRuntimeResolver()
    {
        try
        {
            var onnxAssembly = typeof(SessionOptions).Assembly;
            var candidates = new List<string>();
            try
            {
                candidates.Add(Path.Combine(
                    DependencyPaths.GetDependencyRoot(), "runtimes", "win-x64", "native"));
            }
            catch
            {
                // 依赖目录不可用时只尝试插件目录。
            }

            if (!string.IsNullOrWhiteSpace(GlobalConstants.Information.PluginFolder))
            {
                candidates.Add(GlobalConstants.Information.PluginFolder);
                candidates.Add(Path.Combine(GlobalConstants.Information.PluginFolder, "runtimes", "win-x64", "native"));
            }

            NativeLibrary.SetDllImportResolver(onnxAssembly, (libraryName, assembly, searchPath) =>
            {
                if (!libraryName.StartsWith("onnxruntime", StringComparison.OrdinalIgnoreCase))
                {
                    return IntPtr.Zero;
                }

                var fileName = libraryName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                    ? libraryName
                    : libraryName + ".dll";
                foreach (var directory in candidates)
                {
                    var candidate = Path.Combine(directory, fileName);
                    if (File.Exists(candidate))
                    {
                        return NativeLibrary.Load(candidate);
                    }
                }

                return IntPtr.Zero;
            });
        }
        catch
        {
            // 已经设置过 resolver 或其他调用方自行配置时保持原状。
        }
    }

    public void Dispose()
    {
        _faceSession.Dispose();
        _emotionSession?.Dispose();
    }
}
