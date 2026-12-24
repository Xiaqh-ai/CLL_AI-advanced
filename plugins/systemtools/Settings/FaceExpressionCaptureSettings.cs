using System.Text.Json.Serialization;

namespace SystemTools.Settings;

public class FaceExpressionCaptureSettings
{
    [JsonPropertyName("deviceName")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("saveFolder")]
    public string SaveFolder { get; set; } = string.Empty;

    /// <summary>可选：直接分析一张本地图片（留空时调用摄像头）。</summary>
    [JsonPropertyName("imagePath")]
    public string ImagePath { get; set; } = string.Empty;

    /// <summary>摄像头自动对焦等待：每秒采样一帧，共采样多少帧。</summary>
    [JsonPropertyName("autoFocusFrames")]
    public int AutoFocusFrames { get; set; } = 4;

    /// <summary>人脸检测置信度阈值（0–1）。</summary>
    [JsonPropertyName("faceConfidence")]
    public double FaceConfidence { get; set; } = 0.5;

    /// <summary>一次最多分析多少张人脸。</summary>
    [JsonPropertyName("maxFaces")]
    public int MaxFaces { get; set; } = 12;

    /// <summary>是否把每一张单独裁剪的人脸发送给 AI 识别。</summary>
    [JsonPropertyName("enableAiRecognition")]
    public bool EnableAiRecognition { get; set; } = true;

    /// <summary>发给 AI 的问题（每张人脸单独发送一次）。</summary>
    [JsonPropertyName("aiPrompt")]
    public string AiPrompt { get; set; } =
        "请用中文简洁识别这张人脸的表情（如高兴、愤怒、悲伤、惊讶、厌恶、中性），并简要说明判断依据（不超过 150 字）；只描述图片中能确定的信息。";

    /// <summary>
    /// AI 配置文件路径；留空时自动读取同机 AIIsland Agent 的
    /// Config\Plugins\AIIsland.Agent\agent-settings.json。
    /// </summary>
    [JsonPropertyName("aiSettingsPath")]
    public string AiSettingsPath { get; set; } = string.Empty;
}
