using System.Text.Json.Serialization;

namespace SystemTools.Settings;

/// <summary>
/// 后台低帧率人脸监控（由 CASL 控制开始/停止）。
/// 本地只负责人脸捕捉；发现新脸时把整帧直接输出到 CASL 指定的 faceOutputFolder。
/// 不调用线上大模型；AI 判断由 CASL 的 ai_judge 等语句读取该文件夹完成。
/// </summary>
public class FaceExpressionMonitorSettings
{
    [JsonPropertyName("deviceName")]
    public string DeviceName { get; set; } = string.Empty;

    /// <summary>
    /// 捕获到人脸时整帧输出的文件夹（CASL 提供，例如让 CASL 的 ai_judge 直接读取该目录）。
    /// 每次捕获到新的脸，整帧 PNG 直接写到这个目录下，不再创建 event 子目录。
    /// </summary>
    [JsonPropertyName("faceOutputFolder")]
    public string FaceOutputFolder { get; set; } = string.Empty;

    /// <summary>可选：用静态图片循环模拟摄像头（测试/联调用；留空则用摄像头）。</summary>
    [JsonPropertyName("imagePath")]
    public string ImagePath { get; set; } = string.Empty;

    /// <summary>后台检测帧率，1–5 fps；默认 1。</summary>
    [JsonPropertyName("fps")]
    public int Fps { get; set; } = 1;

    /// <summary>人脸检测置信度阈值（0–1）。</summary>
    [JsonPropertyName("faceConfidence")]
    public double FaceConfidence { get; set; } = 0.5;

    /// <summary>每帧最多处理的人脸数。</summary>
    [JsonPropertyName("maxFaces")]
    public int MaxFaces { get; set; } = 12;
}
