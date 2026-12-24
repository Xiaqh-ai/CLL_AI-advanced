using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SystemTools.Settings;
using SystemTools.Shared;

namespace SystemTools.Services;

/// <summary>
/// 后台低帧率人脸监控（CASL 控制开始/停止）。
/// 本服务只做本地人脸捕捉：YOLO 人脸检测 + 轨迹/Dlib 去重；发现新脸时把整帧 PNG
/// 直接写到 CASL 指定的 faceOutputFolder（平铺，无 event 子目录）。
/// 不调用任何线上大模型；AI 判断由 CASL 的 ai_judge 等语句读取该文件夹完成。
/// </summary>
public sealed class FaceExpressionMonitorService
{
    private readonly ILogger<FaceExpressionMonitorService> _logger;
    private readonly object _gate = new();
    private FaceMonitorSession? _session;

    public FaceExpressionMonitorService(ILogger<FaceExpressionMonitorService> logger)
    {
        _logger = logger;
    }

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _session is not null;
            }
        }
    }

    public async Task<bool> StartAsync(FaceExpressionMonitorSettings settings, CancellationToken cancellationToken = default)
    {
        if (settings is null)
        {
            throw new ArgumentNullException(nameof(settings));
        }

        lock (_gate)
        {
            if (_session is not null)
            {
                throw new InvalidOperationException("人脸监控已经在运行；请先调用 face_monitor_stop() 停止当前监控。");
            }
        }

        var session = await FaceMonitorSession.CreateAsync(settings, _logger, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            if (_session is not null)
            {
                session.Dispose();
                throw new InvalidOperationException("人脸监控已经在运行；请先调用 face_monitor_stop() 停止当前监控。");
            }

            _session = session;
        }

        session.Start();
        _ = session.Completion.ContinueWith(
            _ =>
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_session, session))
                    {
                        _session = null;
                    }
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        _logger.LogInformation(
            "人脸监控已启动：{Fps} fps，阈值 {Confidence:F2}，最多 {MaxFaces} 张脸；整帧输出目录：{Folder}；本服务不调用线上 AI。",
            session.Fps, session.FaceConfidence, session.MaxFaces, session.FaceOutputFolder);
        return true;
    }

    public async Task<bool> StopAsync()
    {
        FaceMonitorSession? session;
        lock (_gate)
        {
            session = _session;
        }

        if (session is null)
        {
            _logger.LogInformation("收到停止人脸监控请求，但当前没有正在运行的监控。");
            return false;
        }

        await session.StopAsync().ConfigureAwait(false);
        lock (_gate)
        {
            if (ReferenceEquals(_session, session))
            {
                _session = null;
            }
        }

        return true;
    }

    /// <summary>ClassIsland 退出时调用：尽快停止摄像头，不阻塞 UI 线程太久。</summary>
    public void StopForShutdown()
    {
        FaceMonitorSession? session;
        lock (_gate)
        {
            session = _session;
        }

        session?.RequestStop();
    }
}

internal sealed class FaceMonitorSession : IDisposable
{
    private const double TrackMatchIouThreshold = 0.25;
    private const double TrackLifetimeSeconds = 5.0;

    private readonly ILogger _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<FaceTrack> _tracks = new();
    private readonly List<float[]> _knownFaceEncodings = new();
    private readonly FacialExpressionRecognizer _recognizer;
    private readonly FaceRecognitionService? _faceRecognition;
    private readonly string _ffmpegPath;
    private readonly DateTimeOffset _startedAt;
    private readonly object _runtimeGate = new();
    private RawCameraStream? _activeStream;
    private int _nextTrackId;
    private int _framesProcessed;
    private int _facesDetected;
    private int _newFaces;
    private int _framesSaved;
    private int _duplicateFacesSkipped;

    public string FaceOutputFolder { get; }
    public int Fps { get; }
    public double FaceConfidence { get; }
    public int MaxFaces { get; }
    public string DeviceName { get; }
    public string ImagePath { get; }
    public Task Completion { get; private set; } = Task.CompletedTask;

    private FaceMonitorSession(
        ILogger logger,
        FaceExpressionMonitorSettings settings,
        string faceOutputFolder,
        string ffmpegPath,
        FacialExpressionRecognizer recognizer,
        FaceRecognitionService? faceRecognition)
    {
        _logger = logger;
        Fps = Math.Clamp(settings.Fps <= 0 ? 1 : settings.Fps, 1, 5);
        FaceConfidence = Math.Clamp(settings.FaceConfidence <= 0 ? 0.5 : settings.FaceConfidence, 0.01, 0.99);
        MaxFaces = Math.Clamp(settings.MaxFaces <= 0 ? 12 : settings.MaxFaces, 1, 20);
        DeviceName = settings.DeviceName?.Trim() ?? string.Empty;
        ImagePath = string.IsNullOrWhiteSpace(settings.ImagePath)
            ? string.Empty
            : Path.GetFullPath(settings.ImagePath.Trim());
        FaceOutputFolder = faceOutputFolder;
        _ffmpegPath = ffmpegPath;
        _recognizer = recognizer;
        _faceRecognition = faceRecognition;
        _startedAt = DateTimeOffset.Now;
    }

    public static async Task<FaceMonitorSession> CreateAsync(
        FaceExpressionMonitorSettings settings,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(settings.FaceOutputFolder))
        {
            throw new Exception("faceOutputFolder 不能为空；请填写 CASL 要读取的人脸整帧输出文件夹。");
        }

        string imagePath = string.IsNullOrWhiteSpace(settings.ImagePath)
            ? string.Empty
            : Path.GetFullPath(settings.ImagePath.Trim());
        string deviceName = settings.DeviceName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(imagePath) && string.IsNullOrWhiteSpace(deviceName))
        {
            throw new Exception("deviceName 不能为空；或者用 imagePath 指定用于测试的静态图片。");
        }

        if (!string.IsNullOrWhiteSpace(imagePath) && !File.Exists(imagePath))
        {
            throw new FileNotFoundException($"找不到 imagePath 指定的图片：{imagePath}");
        }

        string ffmpegPath = DependencyPaths.GetFfmpegPath();
        if (!File.Exists(ffmpegPath))
        {
            throw new FileNotFoundException($"找不到 ffmpeg.exe：{ffmpegPath}");
        }

        // 人脸检测 + 本地 Dlib 去重模型加载放到后台线程，避免阻塞 ClassIsland UI / CASL 调度线程。
        var session = await Task.Run(() =>
        {
            var recognizer = new FacialExpressionRecognizer(loadEmotionModel: false);
            FaceRecognitionService? faceRecognition = null;
            try
            {
                try
                {
                    faceRecognition = new FaceRecognitionService(DependencyPaths.GetDependencyRoot());
                    if (!faceRecognition.Initialize())
                    {
                        faceRecognition.Dispose();
                        faceRecognition = null;
                        logger.LogInformation("本地人脸识别去重模型不可用，退化为按人脸轨迹去重（同一张脸持续在画面只捕捉一次）。");
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "初始化本地人脸识别去重失败，退化为按人脸轨迹去重。");
                    faceRecognition?.Dispose();
                    faceRecognition = null;
                }

                string outputFolder = Path.GetFullPath(settings.FaceOutputFolder.Trim());
                Directory.CreateDirectory(outputFolder);
                return new FaceMonitorSession(
                    logger, settings, outputFolder, ffmpegPath, recognizer, faceRecognition);
            }
            catch
            {
                recognizer.Dispose();
                faceRecognition?.Dispose();
                throw;
            }
        }, cancellationToken).ConfigureAwait(false);

        return session;
    }

    public void Start()
    {
        Completion = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        _logger.LogInformation(
            "人脸监控后台循环开始：设备='{Device}'，图片='{Image}'，{Fps} fps；只做本地人脸捕捉，整帧输出到 {Folder}",
            DeviceName, ImagePath, Fps, FaceOutputFolder);
        try
        {
            await CameraLoopAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 正常停止。
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "人脸监控后台循环异常结束");
        }
        finally
        {
            _recognizer.Dispose();
            _faceRecognition?.Dispose();
            _logger.LogInformation(
                "人脸监控已停止：处理 {Frames} 帧，累计检测人脸 {Faces} 次，新脸 {NewFaces} 张，输出整帧 {Saved} 张，去重跳过 {Dup} 次；输出目录：{Folder}；未调用线上 AI。",
                Volatile.Read(ref _framesProcessed), Volatile.Read(ref _facesDetected),
                Volatile.Read(ref _newFaces), Volatile.Read(ref _framesSaved),
                Volatile.Read(ref _duplicateFacesSkipped), FaceOutputFolder);
        }
    }

    private async Task CameraLoopAsync()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            using var stream = new RawCameraStream(Fps, _logger);
            lock (_runtimeGate)
            {
                _activeStream = stream;
            }

            try
            {
                stream.Start(_ffmpegPath, DeviceName, ImagePath);
                while (!token.IsCancellationRequested)
                {
                    Bitmap? frame;
                    try
                    {
                        frame = await stream.ReadFrameAsync(token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "读取监控帧失败");
                        break;
                    }

                    if (frame is null)
                    {
                        string error = stream.GetErrorText();
                        if (!string.IsNullOrWhiteSpace(error))
                        {
                            _logger.LogWarning("监控流已退出：{Error}", error);
                        }
                        else
                        {
                            _logger.LogWarning("监控流已退出（没有更多帧）");
                        }

                        break;
                    }

                    using (frame)
                    {
                        ProcessFrame(frame, token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "启动摄像头监控流失败，3 秒后重试");
            }
            finally
            {
                lock (_runtimeGate)
                {
                    if (ReferenceEquals(_activeStream, stream))
                    {
                        _activeStream = null;
                    }
                }

                stream.Stop();
            }

            if (token.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void ProcessFrame(Bitmap frame, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _framesProcessed);
        IReadOnlyList<FaceDetectionBox> boxes;
        try
        {
            boxes = _recognizer.DetectFacesOnly(frame, FaceConfidence, MaxFaces, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "监控帧人脸检测失败，跳过本帧");
            return;
        }

        var now = DateTimeOffset.Now;
        _tracks.RemoveAll(track => (now - track.LastSeen).TotalSeconds > TrackLifetimeSeconds);
        if (boxes.Count == 0)
        {
            return;
        }

        Interlocked.Add(ref _facesDetected, boxes.Count);

        var matchedTrackIndexes = new HashSet<int>();
        var isMatched = new bool[boxes.Count];
        for (int i = 0; i < boxes.Count; i++)
        {
            int bestIndex = -1;
            double bestIou = TrackMatchIouThreshold;
            for (int j = 0; j < _tracks.Count; j++)
            {
                if (matchedTrackIndexes.Contains(j))
                {
                    continue;
                }

                double iou = IoU(boxes[i], _tracks[j].Box);
                if (iou > bestIou)
                {
                    bestIou = iou;
                    bestIndex = j;
                }
            }

            if (bestIndex >= 0)
            {
                matchedTrackIndexes.Add(bestIndex);
                isMatched[i] = true;
                var track = _tracks[bestIndex];
                track.Box = boxes[i];
                track.LastSeen = now;
            }
        }

        int newFacesThisFrame = 0;
        for (int i = 0; i < boxes.Count; i++)
        {
            if (isMatched[i])
            {
                continue;
            }

            // 新轨迹：再用 Dlib 人脸特征判断是不是本次监控中已经捕捉过的同一张脸。
            // 是同一张脸则跳过（同一张脸只捕捉一次）；否则记为新脸。
            float[]? encoding = TryComputeFaceEncoding(frame, boxes[i]);
            if (encoding is not null && IsKnownFaceEncoding(encoding))
            {
                Interlocked.Increment(ref _duplicateFacesSkipped);
                _tracks.Add(new FaceTrack
                {
                    Id = ++_nextTrackId,
                    Box = boxes[i],
                    LastSeen = now
                });
                _logger.LogInformation("检测到本次监控已捕捉过的同一张脸，跳过重复整帧输出。");
                continue;
            }

            if (encoding is not null)
            {
                _knownFaceEncodings.Add(encoding);
            }

            int trackId = ++_nextTrackId;
            _tracks.Add(new FaceTrack
            {
                Id = trackId,
                Box = boxes[i],
                LastSeen = now
            });
            newFacesThisFrame++;
            _logger.LogInformation(
                "捕捉到新脸：轨迹 #{TrackId}，bbox=({X1},{Y1})-({X2},{Y2})",
                trackId, boxes[i].X1, boxes[i].Y1, boxes[i].X2, boxes[i].Y2);
        }

        if (newFacesThisFrame > 0)
        {
            Interlocked.Add(ref _newFaces, newFacesThisFrame);
            SaveFullFrame(frame, now, newFacesThisFrame);
        }
    }

    /// <summary>
    /// 把本次检测到新脸的整帧直接写到 CASL 指定的输出文件夹（平铺，无 event 子目录）。
    /// 先写临时文件再原子改名，避免 CASL 的 ai_judge 读到写入一半的 PNG。
    /// </summary>
    private void SaveFullFrame(Bitmap frame, DateTimeOffset now, int newFaces)
    {
        try
        {
            Directory.CreateDirectory(FaceOutputFolder);
            string baseName = $"face-{now:yyyyMMdd-HHmmss-fff}";
            string finalPath = Path.Combine(FaceOutputFolder, baseName + ".png");
            int suffix = 1;
            while (File.Exists(finalPath))
            {
                finalPath = Path.Combine(FaceOutputFolder, baseName + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png");
                suffix++;
            }

            string tempPath = finalPath + ".tmp";
            try
            {
                frame.Save(tempPath, ImageFormat.Png);
                File.Move(tempPath, finalPath);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                    // 忽略临时文件清理异常。
                }
            }

            Interlocked.Increment(ref _framesSaved);
            _logger.LogInformation(
                "已输出整帧（新脸 {NewFaces} 张）到 {Path}；等待 CASL 的 AI 判断读取。",
                newFaces, finalPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "输出整帧到 {Folder} 失败", FaceOutputFolder);
        }
    }

    /// <summary>
    /// 用本机 Dlib 人脸识别模型计算人脸特征，用于同一会话内的去重。
    /// 模型缺失/人脸太小/失败时返回 null，不影响主流程。
    /// </summary>
    private float[]? TryComputeFaceEncoding(Bitmap frame, FaceDetectionBox box)
    {
        if (_faceRecognition is null)
        {
            return null;
        }

        try
        {
            int width = Math.Max(1, box.X2 - box.X1);
            int height = Math.Max(1, box.Y2 - box.Y1);
            using var crop = frame.Clone(new Rectangle(box.X1, box.Y1, width, height), PixelFormat.Format32bppArgb);

            // Dlib 的前景人脸检测在特别小的教室人脸裁剪上容易失败；放大到至少 160px 再提取编码。
            int minSide = Math.Min(width, height);
            double scale = minSide < 160 ? 160.0 / minSide : 1.0;
            int targetWidth = Math.Max(1, (int)Math.Round(width * scale));
            int targetHeight = Math.Max(1, (int)Math.Round(height * scale));
            using var scaled = new Bitmap(targetWidth, targetHeight, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(scaled))
            {
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                graphics.DrawImage(crop, new Rectangle(0, 0, targetWidth, targetHeight));
            }

            var data = scaled.LockBits(
                new Rectangle(0, 0, targetWidth, targetHeight),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            byte[] rgb = new byte[targetWidth * targetHeight * 3];
            try
            {
                var pixels = new byte[data.Stride * targetHeight];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                for (int y = 0; y < targetHeight; y++)
                {
                    int row = y * data.Stride;
                    for (int x = 0; x < targetWidth; x++)
                    {
                        int s = row + (x * 4);
                        int d = ((y * targetWidth) + x) * 3;
                        rgb[d] = pixels[s + 2];     // R
                        rgb[d + 1] = pixels[s + 1]; // G
                        rgb[d + 2] = pixels[s];     // B
                    }
                }
            }
            finally
            {
                scaled.UnlockBits(data);
            }

            return _faceRecognition.ExtractFaceEncoding(rgb, targetWidth, targetHeight);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "计算人脸去重特征失败；本张脸仍会正常捕捉");
            return null;
        }
    }

    private bool IsKnownFaceEncoding(float[] encoding)
    {
        if (_faceRecognition is null || _knownFaceEncodings.Count == 0)
        {
            return false;
        }

        const double duplicateDistanceThreshold = 0.5;
        foreach (var known in _knownFaceEncodings)
        {
            if (known.Length != encoding.Length)
            {
                continue;
            }

            double distance = _faceRecognition.ComputeDistance(known, encoding);
            if (distance < duplicateDistanceThreshold)
            {
                return true;
            }
        }

        return false;
    }

    private static double IoU(FaceDetectionBox a, FaceDetectionBox b)
    {
        int interX1 = Math.Max(a.X1, b.X1);
        int interY1 = Math.Max(a.Y1, b.Y1);
        int interX2 = Math.Min(a.X2, b.X2);
        int interY2 = Math.Min(a.Y2, b.Y2);
        double inter = Math.Max(0, interX2 - interX1) * Math.Max(0, interY2 - interY1);
        double areaA = Math.Max(0, a.X2 - a.X1) * Math.Max(0, a.Y2 - a.Y1);
        double areaB = Math.Max(0, b.X2 - b.X1) * Math.Max(0, b.Y2 - b.Y1);
        double union = areaA + areaB - inter;
        return union <= 0 ? 0 : inter / union;
    }

    public async Task StopAsync()
    {
        RequestStop();
        try
        {
            await Completion.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("停止人脸监控时等待后台循环超时；摄像头进程已强制结束。");
        }
        catch (OperationCanceledException)
        {
            // 正常停止。
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "等待人脸监控退出时忽略异常");
        }
    }

    public void RequestStop()
    {
        try
        {
            _cts.Cancel();
        }
        catch
        {
            // 忽略重复取消。
        }

        RawCameraStream? stream;
        lock (_runtimeGate)
        {
            stream = _activeStream;
        }

        stream?.Stop();
    }

    public void Dispose()
    {
        RequestStop();
        _cts.Dispose();
    }

    private sealed class FaceTrack
    {
        public int Id { get; init; }
        public FaceDetectionBox Box { get; set; } = new(0, 0, 0, 0, 0);
        public DateTimeOffset LastSeen { get; set; }
    }
}
