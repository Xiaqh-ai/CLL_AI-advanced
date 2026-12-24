using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace SystemTools.Services;

public sealed class CameraFrameCaptureResult
{
    public string FramePath { get; init; } = string.Empty;
    public int FramesSampled { get; init; }
    public int SelectedIndex { get; init; }
    public double SelectedScore { get; init; }
}

/// <summary>
/// 摄像头抓拍：先约每秒采样一帧等待自动对焦，再用 Laplacian 方差选择最清晰的一帧。
/// 供 CameraCaptureAction 和多脸识别行动共用（本类不持久化配置）。
/// </summary>
public static class CameraFrameCapture
{
    private const int MinAutoFocusFrames = 1;
    private const int MaxAutoFocusFrames = 10;
    private const int DefaultAutoFocusFrames = 4;

    public static async Task<CameraFrameCaptureResult> CaptureAsync(
        string ffmpegPath,
        string deviceName,
        string outputPath,
        int autoFocusFrames,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(ffmpegPath))
        {
            throw new FileNotFoundException($"找不到 ffmpeg.exe：{ffmpegPath}");
        }

        autoFocusFrames = autoFocusFrames <= 0 ? DefaultAutoFocusFrames : autoFocusFrames;
        autoFocusFrames = Math.Clamp(autoFocusFrames, MinAutoFocusFrames, MaxAutoFocusFrames);

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "SystemTools-camera-" + Guid.NewGuid().ToString("N"));
        string framePattern = Path.Combine(tempDirectory, "frame-%02d.png");
        Directory.CreateDirectory(tempDirectory);
        try
        {
            logger?.LogInformation(
                "正在等待摄像头 '{Device}' 自动对焦：约 {Seconds} 秒内采样 {Frames} 帧",
                deviceName, autoFocusFrames, autoFocusFrames);

            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = $"-hide_banner -loglevel warning -f dshow -i video=\"{deviceName}\" -vf fps=1 -frames:v {autoFocusFrames} -y \"{framePattern}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var process = Process.Start(psi) ?? throw new Exception("无法启动 FFmpeg 进程");
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            try
            {
                await process.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                throw;
            }

            string output = await outputTask;
            string error = await errorTask;
            if (process.ExitCode != 0)
            {
                logger?.LogWarning("FFmpeg 失败，退出码: {ExitCode}, 错误: {Error}", process.ExitCode, error);
                throw new Exception($"摄像头抓拍失败: {(string.IsNullOrWhiteSpace(error) ? output : error)}");
            }

            var frames = Directory
                .GetFiles(tempDirectory, "frame-*.png")
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (frames.Count == 0)
            {
                throw new Exception("摄像头抓拍失败: FFmpeg 未生成任何画面");
            }

            string selectedFrame = SelectSharpestFrame(frames, out int selectedIndex, out double selectedScore);
            File.Copy(selectedFrame, outputPath, overwrite: true);
            logger?.LogInformation(
                "自动对焦采样完成：采样 {Frames} 帧，选择第 {Index} 帧（清晰度 {Score:F1}），保存到: {Path}",
                frames.Count, selectedIndex + 1, selectedScore, outputPath);

            return new CameraFrameCaptureResult
            {
                FramePath = outputPath,
                FramesSampled = frames.Count,
                SelectedIndex = selectedIndex,
                SelectedScore = selectedScore
            };
        }
        finally
        {
            TryDeleteDirectory(tempDirectory);
        }
    }

    public static string SelectSharpestFrame(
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

        if (selectedScore < 0)
        {
            selectedIndex = frames.Count - 1;
            selected = frames[selectedIndex];
            selectedScore = 0;
        }

        return selected;
    }

    public static double ComputeLaplacianVariance(string path)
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

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // 忽略取消时的清理异常。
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
