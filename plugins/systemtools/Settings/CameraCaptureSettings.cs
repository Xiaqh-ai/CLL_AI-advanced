using System.Text.Json.Serialization;

namespace SystemTools.Settings;

public class CameraCaptureSettings
{
    [JsonPropertyName("deviceName")] 
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("saveFolder")]
    public string SaveFolder { get; set; } = string.Empty;

    /// <summary>
    /// 打开摄像头后每秒采集一帧，共采集多少帧供自动对焦稳定并挑选最清晰的一帧。
    /// 1 表示不等待（约 1 秒），4 表示约 4 秒。
    /// </summary>
    [JsonPropertyName("autoFocusFrames")]
    public int AutoFocusFrames { get; set; } = 4;
}
