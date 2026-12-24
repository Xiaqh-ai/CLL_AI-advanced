using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ClassIsland.Core.Abstractions.Automation;
using ClassIsland.Core.Attributes;
using Microsoft.Extensions.Logging;
using SystemTools.Settings;
using SystemTools.Shared;

namespace SystemTools.Actions;

[ActionInfo("SystemTools.CameraCapture", "摄像头抓拍", "\uE39E", false)]
public class CameraCaptureAction(ILogger<CameraCaptureAction> logger) : ActionBase<CameraCaptureSettings>
{
    private const int MinAutoFocusFrames = 1;
    private const int MaxAutoFocusFrames = 10;
    private const int DefaultAutoFocusFrames = 4;

    private readonly ILogger<CameraCaptureAction> _logger = logger;

    protected override async Task OnInvoke()
    {
        _logger.LogDebug("CameraCaptureAction OnInvoke 开始");

        if (string.IsNullOrWhiteSpace(Settings.SaveFolder))
        {
            _logger.LogWarning("保存路径为空");
            throw new Exception("保存路径不能为空");
        }

        if (string.IsNullOrWhiteSpace(Settings.DeviceName))
        {
            _logger.LogWarning("设备名为空");
            throw new Exception("摄像头设备名不能为空");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "SystemTools-camera-" + Guid.NewGuid().ToString("N"));

        try
        {
            if (!Directory.Exists(Settings.SaveFolder))
            {
                _logger.LogInformation("创建保存目录: {Dir}", Settings.SaveFolder);
                Directory.CreateDirectory(Settings.SaveFolder);
            }

            string fileName = $"摄像头抓拍{DateTime.Now:yyyy-MM-dd-HH-mm-ss}.png";
            string fullPath = Path.Combine(Settings.SaveFolder, fileName);

            _logger.LogInformation("正在抓拍摄像头 '{Device}' 图像到: {Path}",
                Settings.DeviceName, fullPath);

            string ffmpegPath = DependencyPaths.GetFfmpegPath();

            if (!File.Exists(ffmpegPath))
            {
                throw new Exception($"找不到 ffmpeg.exe: {ffmpegPath}");
            }

            // 摄像头刚打开时镜头还停在上一位置，自动对焦需要 1~3 秒才能稳定；
            // 旧实现用 -frames:v 1 立刻取第一帧，因此经常拿到对焦前的模糊画面。
            // 这里约每秒取一帧，等待对焦后再按 Laplacian 方差选出最清晰的一帧。
            int autoFocusFrames = Settings.AutoFocusFrames <= 0
                ? DefaultAutoFocusFrames
                : Settings.AutoFocusFrames;
            autoFocusFrames = Math.Clamp(autoFocusFrames, MinAutoFocusFrames, MaxAutoFocusFrames);

            Directory.CreateDirectory(tempDirectory);
            string framePattern = Path.Combine(tempDirectory, "frame-%02d.png");

            _logger.LogInformation(
                "正在等待摄像头 '{Device}' 自动对焦：约 {Seconds} 秒内采样 {Frames} 帧",
                Settings.DeviceName, autoFocusFrames, autoFocusFrames);

            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = $"-hide_banner -loglevel warning -f dshow -i video=\"{Settings.DeviceName}\" -vf fps=1 -frames:v {autoFocusFrames} -y \"{framePattern}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var process = Process.Start(psi);
            if (process != null)
            {
                var outputTask = process.StandardOutput.ReadToEndAsync();
                var errorTask = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                string output = await outputTask;
                string error = await errorTask;

                if (process.ExitCode == 0)
                {
                    var frames = Directory
                        .GetFiles(tempDirectory, "frame-*.png")
                        .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    if (frames.Count == 0)
                    {
                        throw new Exception("摄像头抓拍失败: FFmpeg 未生成任何画面");
                    }

                    string selectedFrame = SelectSharpestFrame(frames, out int selectedIndex, out double selectedScore);
                    File.Copy(selectedFrame, fullPath, overwrite: true);

                    _logger.LogInformation(
                        "自动对焦采样完成：采样 {Frames} 帧，选择第 {Index} 帧（清晰度 {Score:F1}），保存到: {Path}",
                        frames.Count, selectedIndex + 1, selectedScore, fullPath);
                    _logger.LogInformation("摄像头抓拍成功: {FileName}", fileName);
                }
                else
                {
                    _logger.LogWarning("FFmpeg 失败，退出码: {ExitCode}, 错误: {Error}",
                        process.ExitCode, string.IsNullOrWhiteSpace(error) ? output : error);
                    throw new Exception($"摄像头抓拍失败: {error}");
                }
            }
            else
            {
                throw new Exception("无法启动 FFmpeg 进程");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "摄像头抓拍失败");
            throw;
        }
        finally
        {
            TryDeleteDirectory(tempDirectory);
        }

        await base.OnInvoke();
        _logger.LogDebug("CameraCaptureAction OnInvoke 完成");
    }

    private static string SelectSharpestFrame(
        IReadOnlyList<string> frames,
        out int selectedIndex,
        out double selectedScore)
    {
        selectedIndex = 0;
        selectedScore = -1;
        string selected = frames[0];

        for (int i = 0; i < frames.Count; i++)
        {
            double score = ComputeLaplacianVariance(frames[i]);
            if (score > selectedScore)
            {
                selectedScore = score;
                selectedIndex = i;
                selected = frames[i];
            }
        }

        // 所有帧都无法解码时，至少保留最后一帧，避免抓拍直接失败。
        if (selectedScore < 0)
        {
            selectedIndex = frames.Count - 1;
            selected = frames[selectedIndex];
            selectedScore = 0;
        }

        return selected;
    }

    /// <summary>
    /// 用灰度 Laplacian 响应的方差衡量清晰度；数值越大，边缘越清晰。
    /// </summary>
    private static double ComputeLaplacianVariance(string path)
    {
        try
        {
            using var source = new Bitmap(path);
            using var bitmap = source.Clone(
                new Rectangle(0, 0, source.Width, source.Height),
                PixelFormat.Format32bppArgb);

            int width = bitmap.Width;
            int height = bitmap.Height;
            if (width < 3 || height < 3)
            {
                return 0;
            }

            var data = bitmap.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                var pixels = new byte[stride * height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

                var gray = new double[width * height];
                for (int y = 0; y < height; y++)
                {
                    int rowStart = y * stride;
                    int grayRowStart = y * width;
                    for (int x = 0; x < width; x++)
                    {
                        int offset = rowStart + (x * 4);
                        gray[grayRowStart + x] =
                            (0.114 * pixels[offset]) +
                            (0.587 * pixels[offset + 1]) +
                            (0.299 * pixels[offset + 2]);
                    }
                }

                double sum = 0;
                double sumSquares = 0;
                long count = 0;
                for (int y = 1; y < height - 1; y++)
                {
                    int rowStart = y * width;
                    for (int x = 1; x < width - 1; x++)
                    {
                        int index = rowStart + x;
                        double laplacian =
                            (4 * gray[index]) -
                            gray[index - width] -
                            gray[index + width] -
                            gray[index - 1] -
                            gray[index + 1];
                        sum += laplacian;
                        sumSquares += laplacian * laplacian;
                        count++;
                    }
                }

                if (count == 0)
                {
                    return 0;
                }

                double mean = sum / count;
                return Math.Max(0, (sumSquares / count) - (mean * mean));
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"计算画面清晰度失败: {ex.Message}");
            return -1;
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"清理摄像头临时目录失败: {ex.Message}");
        }
    }
}
