using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace SystemTools.Services;

/// <summary>
/// 常驻摄像头读取器：只启动一次 FFmpeg，以低帧率输出 640×480 的 rawvideo 帧，
/// 由 C# 按固定帧大小直接从管道读取；避免每帧重新打开摄像头。
/// 也支持用静态图片循环作为输入（用于无摄像头/无隐私场景的联调）。
/// </summary>
public sealed class RawCameraStream : IDisposable
{
    public const int FrameWidth = 640;
    public const int FrameHeight = 480;
    public const int FrameBytes = FrameWidth * FrameHeight * 3;

    private readonly int _fps;
    private readonly ILogger _logger;
    private readonly List<string> _errorLines = new();
    private Process? _process;
    private bool _stopped;

    public RawCameraStream(int fps, ILogger logger)
    {
        _fps = Math.Clamp(fps, 1, 5);
        _logger = logger;
    }

    public bool HasExited => _process?.HasExited ?? true;

    public string GetErrorText()
    {
        lock (_errorLines)
        {
            return string.Join(Environment.NewLine, _errorLines);
        }
    }

    public bool Start(string ffmpegPath, string deviceName, string imagePath)
    {
        if (!File.Exists(ffmpegPath))
        {
            throw new FileNotFoundException($"找不到 ffmpeg.exe：{ffmpegPath}");
        }

        string filter =
            $"fps={_fps},scale={FrameWidth}:{FrameHeight}:force_original_aspect_ratio=decrease," +
            $"pad={FrameWidth}:{FrameHeight}:(ow-iw)/2:(oh-ih)/2";

        string inputArgs;
        if (!string.IsNullOrWhiteSpace(imagePath))
        {
            inputArgs = $"-re -loop 1 -framerate {_fps} -i \"{imagePath}\"";
        }
        else
        {
            inputArgs = $"-f dshow -i video=\"{deviceName}\"";
        }

        string arguments =
            $"-hide_banner -loglevel error -nostdin {inputArgs} " +
            $"-vf \"{filter}\" -an -f rawvideo -pix_fmt bgr24 pipe:1";

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        _process = Process.Start(psi) ?? throw new Exception("无法启动 FFmpeg 进程");
        _process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data))
            {
                return;
            }

            lock (_errorLines)
            {
                _errorLines.Add(e.Data.Trim());
                if (_errorLines.Count > 20)
                {
                    _errorLines.RemoveAt(0);
                }
            }
        };
        _process.BeginErrorReadLine();

        _logger.LogInformation(
            "摄像头监控流已启动（FFmpeg PID={Pid}，{Fps} fps，640×480，来源：{Source}）",
            _process.Id, _fps, string.IsNullOrWhiteSpace(imagePath) ? "摄像头 " + deviceName : "图片 " + imagePath);
        return true;
    }

    /// <summary>读取下一帧；FFmpeg 退出或流结束时返回 null。</summary>
    public async Task<Bitmap?> ReadFrameAsync(CancellationToken cancellationToken)
    {
        var process = _process;
        if (process is null)
        {
            return null;
        }

        var buffer = new byte[FrameBytes];
        try
        {
            await process.StandardOutput.BaseStream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (EndOfStreamException)
        {
            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
        catch (IOException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        return ConvertBgrToBitmap(buffer);
    }

    private static Bitmap ConvertBgrToBitmap(byte[] bgr)
    {
        var bitmap = new Bitmap(FrameWidth, FrameHeight, PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(
            new Rectangle(0, 0, FrameWidth, FrameHeight),
            ImageLockMode.WriteOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            var pixels = new byte[stride * FrameHeight];
            for (int y = 0; y < FrameHeight; y++)
            {
                int srcRow = y * FrameWidth * 3;
                int dstRow = y * stride;
                for (int x = 0; x < FrameWidth; x++)
                {
                    int s = srcRow + (x * 3);
                    int d = dstRow + (x * 4);
                    pixels[d] = bgr[s];         // B
                    pixels[d + 1] = bgr[s + 1]; // G
                    pixels[d + 2] = bgr[s + 2]; // R
                    pixels[d + 3] = 255;        // A
                }
            }

            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return bitmap;
    }

    public void Stop()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        var process = _process;
        _process = null;
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                if (!process.WaitForExit(1500))
                {
                    _logger.LogWarning("FFmpeg 监控进程未能在 1.5 秒内退出");
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "停止 FFmpeg 监控进程时忽略异常");
        }
        finally
        {
            try
            {
                process.CancelErrorRead();
                process.Dispose();
            }
            catch
            {
                // 忽略释放异常。
            }
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
