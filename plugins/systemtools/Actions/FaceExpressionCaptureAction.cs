using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClassIsland.Core.Abstractions.Automation;
using ClassIsland.Core.Attributes;
using Microsoft.Extensions.Logging;
using SystemTools.Services;
using SystemTools.Settings;
using SystemTools.Shared;

namespace SystemTools.Actions;

/// <summary>
/// 抓拍摄像头（或指定图片），检测多张人脸，逐张裁剪，运行本地表情模型，
/// 并把每一张单独的人脸依次发送给 AIIsland 配置的视觉 AI 识别。
/// 通过 SystemTools 动作可由 CASL 的 action("SystemTools.FaceExpressionCapture", {...}) 定时调用。
/// </summary>
[ActionInfo("SystemTools.FaceExpressionCapture", "多脸表情识别（单次）", "\uE77B", false)]
public class FaceExpressionCaptureAction(ILogger<FaceExpressionCaptureAction> logger) : ActionBase<FaceExpressionCaptureSettings>
{
    private static readonly SemaphoreSlim ExecutionGate = new(1, 1);
    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private const string DefaultAiPrompt =
        "请用中文简洁识别这张人脸的表情（如高兴、愤怒、悲伤、惊讶、厌恶、中性），并简要说明判断依据（不超过 150 字）；只描述图片中能确定的信息。";

    private readonly ILogger<FaceExpressionCaptureAction> _logger = logger;

    protected override async Task OnInvoke()
    {
        _logger.LogDebug("FaceExpressionCaptureAction OnInvoke 开始");

        if (string.IsNullOrWhiteSpace(Settings.SaveFolder))
        {
            _logger.LogWarning("保存路径为空");
            throw new Exception("保存路径不能为空");
        }

        if (string.IsNullOrWhiteSpace(Settings.ImagePath) && string.IsNullOrWhiteSpace(Settings.DeviceName))
        {
            _logger.LogWarning("摄像头设备名为空");
            throw new Exception("摄像头设备名不能为空（或填写 ImagePath 直接分析本地图片）");
        }

        if (!await ExecutionGate.WaitAsync(0))
        {
            throw new Exception("已有一次多脸识别任务在运行，请等待完成或避免并发触发。");
        }

        try
        {
            // ActionBase.InterruptCancellationToken 在部分直接调用场景下为 null；
            // 识别任务本身是短任务，使用 None 更稳妥。
            CancellationToken cancellationToken = CancellationToken.None;
            string saveRoot = Path.GetFullPath(Settings.SaveFolder.Trim());
            Directory.CreateDirectory(saveRoot);
            string runFolder = CreateRunFolder(saveRoot);

            FaceAiSettings? aiSettings = null;
            string aiConfigPath = string.Empty;
            string aiConfigError = string.Empty;
            if (Settings.EnableAiRecognition)
            {
                // AI 配置缺失属于用户需要处理的配置问题，直接失败，避免悄悄只做本地识别。
                aiConfigPath = FaceExpressionAiClient.ResolveSettingsPath(Settings.AiSettingsPath);
                aiSettings = FaceExpressionAiClient.LoadSettings(aiConfigPath);
                _logger.LogInformation("AI 识别已启用，配置文件：{Path}", aiConfigPath);
            }
            else
            {
                _logger.LogInformation("AI 识别已关闭，仅保存本地表情模型结果。");
            }

            string framePath = Path.Combine(runFolder, "frame.png");
            int autoFocusFrames = Math.Clamp(Settings.AutoFocusFrames <= 0 ? 4 : Settings.AutoFocusFrames, 1, 10);

            if (!string.IsNullOrWhiteSpace(Settings.ImagePath))
            {
                string sourceImage = Path.GetFullPath(Settings.ImagePath.Trim());
                if (!File.Exists(sourceImage))
                {
                    throw new FileNotFoundException($"找不到 ImagePath 指定的图片：{sourceImage}");
                }

                File.Copy(sourceImage, framePath, overwrite: true);
                _logger.LogInformation("使用本地图片进行多脸识别：{Source}", sourceImage);
            }
            else
            {
                string ffmpegPath = DependencyPaths.GetFfmpegPath();
                if (!File.Exists(ffmpegPath))
                {
                    throw new FileNotFoundException($"找不到 ffmpeg.exe：{ffmpegPath}");
                }

                _logger.LogInformation(
                    "开始摄像头多脸抓拍：设备='{Device}'，保存目录={Folder}",
                    Settings.DeviceName, runFolder);
                await CameraFrameCapture.CaptureAsync(
                    ffmpegPath,
                    Settings.DeviceName,
                    framePath,
                    autoFocusFrames,
                    _logger,
                    cancellationToken);
            }

            double confidence = Math.Clamp(Settings.FaceConfidence <= 0 ? 0.5 : Settings.FaceConfidence, 0.01, 0.99);
            int maxFaces = Math.Clamp(Settings.MaxFaces <= 0 ? 12 : Settings.MaxFaces, 1, 20);

            // 模型加载和多脸推理放到后台线程，避免定时任务在 UI 线程上短暂卡住 ClassIsland。
            FaceAnalysisResult analysis = await Task.Run(() =>
            {
                using var recognizer = new FacialExpressionRecognizer();
                return recognizer.Analyze(
                    framePath,
                    runFolder,
                    confidence,
                    maxFaces,
                    _logger,
                    cancellationToken);
            }, cancellationToken);

            if (analysis.Faces.Count == 0)
            {
                _logger.LogWarning("没有检测到人脸（阈值 {Confidence:F2}），本次不调用 AI。", confidence);
            }

            int aiSucceeded = 0;
            int aiFailed = 0;
            string aiModel = string.Empty;
            if (aiSettings is not null && analysis.Faces.Count > 0)
            {
                var aiClient = new FaceExpressionAiClient(_logger);
                string basePrompt = string.IsNullOrWhiteSpace(Settings.AiPrompt) ? DefaultAiPrompt : Settings.AiPrompt.Trim();
                foreach (var face in analysis.Faces)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string prompt =
                        basePrompt +
                        $"\n\n这是从一张画面中单独裁剪出的第 {face.Index}/{analysis.Faces.Count} 张人脸，请只分析这一张脸。";
                    _logger.LogInformation("正在把第 {Index}/{Total} 张人脸单独发送给 AI 识别（{Crop}）...",
                        face.Index, analysis.Faces.Count, face.CropPath);
                    var result = await aiClient.RecognizeFaceAsync(aiSettings, face.CropPath, prompt, cancellationToken);
                    face.AiText = result.Text;
                    face.AiError = result.Error;
                    if (!string.IsNullOrWhiteSpace(result.Model))
                    {
                        aiModel = result.Model;
                    }

                    if (result.Success)
                    {
                        aiSucceeded++;
                        string aiFile = Path.Combine(runFolder, $"face-{face.Index:00}.ai.txt");
                        await File.WriteAllTextAsync(aiFile, result.Text, cancellationToken);
                        _logger.LogInformation(
                            "人脸 #{Index} AI 识别完成（模型 {Model}）：{Text}",
                            face.Index, result.Model, Shorten(result.Text, 240));
                    }
                    else
                    {
                        aiFailed++;
                        _logger.LogWarning(
                            "人脸 #{Index} AI 识别失败：{Error}",
                            face.Index, result.Error);
                    }
                }
            }

            string manifestPath = Path.Combine(runFolder, "result.json");
            var manifest = new
            {
                createdAt = DateTimeOffset.Now.ToString("o"),
                deviceName = Settings.DeviceName,
                sourceImage = Settings.ImagePath,
                framePath,
                annotatedPath = analysis.AnnotatedPath,
                faceCount = analysis.Faces.Count,
                models = new
                {
                    faceDetection = "yolov11n-face.onnx",
                    expression = "fer2013_plus_best.onnx"
                },
                ai = new
                {
                    enabled = Settings.EnableAiRecognition,
                    configPath = aiConfigPath,
                    configError = aiConfigError,
                    model = aiModel,
                    succeeded = aiSucceeded,
                    failed = aiFailed
                },
                faces = analysis.Faces.Select(face => new
                {
                    index = face.Index,
                    bbox = new[] { face.X1, face.Y1, face.X2, face.Y2 },
                    cropPath = face.CropPath,
                    expression = face.ExpressionEn,
                    expressionZh = face.ExpressionZh,
                    expressionConfidence = Math.Round(face.ExpressionConfidence, 4),
                    aiText = face.AiText,
                    aiError = face.AiError
                }).ToArray()
            };
            await File.WriteAllTextAsync(
                manifestPath,
                JsonSerializer.Serialize(manifest, ManifestJsonOptions),
                cancellationToken);

            _logger.LogInformation(
                "多脸识别完成：检测 {Faces} 张人脸，AI 成功 {AiOk} 张、失败 {AiFail} 张；结果目录：{Folder}；清单：{Manifest}",
                analysis.Faces.Count, aiSucceeded, aiFailed, runFolder, manifestPath);
            foreach (var face in analysis.Faces)
            {
                _logger.LogInformation(
                    "结果汇总 人脸#{Index}: {Expression} {Confidence:F0}% | AI: {Ai}",
                    face.Index,
                    face.ExpressionZh,
                    face.ExpressionConfidence * 100,
                    string.IsNullOrWhiteSpace(face.AiText)
                        ? (string.IsNullOrWhiteSpace(face.AiError) ? "未调用" : "失败：" + face.AiError)
                        : Shorten(face.AiText, 200));
            }
        }
        finally
        {
            ExecutionGate.Release();
        }

        await base.OnInvoke();
        _logger.LogDebug("FaceExpressionCaptureAction OnInvoke 完成");
    }

    private static string CreateRunFolder(string saveRoot)
    {
        string baseFolder = Path.Combine(saveRoot, DateTime.Now.ToString("yyyy-MM-dd-HH-mm-ss"));
        string candidate = baseFolder;
        int suffix = 1;
        while (Directory.Exists(candidate))
        {
            candidate = baseFolder + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            suffix++;
        }

        Directory.CreateDirectory(candidate);
        return candidate;
    }

    private static string Shorten(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var singleLine = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return singleLine.Length <= maxLength ? singleLine : singleLine[..maxLength] + "…";
    }
}
