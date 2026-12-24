namespace AIIsland.Agent.Ai;

/// <summary>模型对图片输入的支持情况。</summary>
public enum VisionSupport
{
    /// <summary>不是已知的 DeepSeek 官方模型，无法确定，按用户配置的原模型发送。</summary>
    Unknown,
    Supported,
    NotSupported
}

/// <summary>本轮实际使用的模型；<see cref="SwitchedFromPrimary"/> 表示因图片输入从主模型切换到了视觉模型。</summary>
public sealed record VisionRoute(string Model, bool SwitchedFromPrimary, string Error);

/// <summary>
/// 图片输入时的模型能力判断与自动路由。
/// DeepSeek 官方当前只有 deepseek-flash（及其旧 Flash 名称）支持图像理解；
/// deepseek-v4-pro / deepseek-chat / deepseek-reasoner 是纯文本模型，收到图片时无法识别内容。
/// 其他厂商或未知模型保持用户配置不变，由用户选择支持视觉的模型。
/// </summary>
public static class VisionModelSupport
{
    public const string DefaultDeepSeekVisionModel = "deepseek-flash";

    private static readonly HashSet<string> DeepSeekVisionModels = new(StringComparer.OrdinalIgnoreCase)
    {
        "deepseek-flash",
        "deepseek-v4-flash",
        "deepseek-v4-flash-vision-exp"
    };

    private static readonly HashSet<string> DeepSeekTextOnlyModels = new(StringComparer.OrdinalIgnoreCase)
    {
        "deepseek-v4-pro",
        "deepseek-chat",
        "deepseek-reasoner"
    };

    /// <summary>判断模型是否支持图片输入；仅对已知的 DeepSeek 官方模型给出确定结论。</summary>
    public static VisionSupport GetVisionSupport(string endpoint, string model)
    {
        if (!DeepSeekPricing.IsOfficialEndpoint(endpoint))
        {
            return VisionSupport.Unknown;
        }

        var key = (model ?? string.Empty).Trim();
        if (DeepSeekVisionModels.Contains(key))
        {
            return VisionSupport.Supported;
        }

        if (DeepSeekTextOnlyModels.Contains(key))
        {
            return VisionSupport.NotSupported;
        }

        return VisionSupport.Unknown;
    }

    /// <summary>
    /// 决定本轮实际请求的模型：没有图片时始终使用主模型；带图片且主模型是已知不支持图片的
    /// DeepSeek 官方模型时，本轮自动改用视觉模型（默认 deepseek-flash），文字对话仍使用主模型。
    /// </summary>
    public static VisionRoute Resolve(string endpoint, string primaryModel, string visionModel, bool hasImages)
    {
        var primary = (primaryModel ?? string.Empty).Trim();
        if (!hasImages || GetVisionSupport(endpoint, primary) != VisionSupport.NotSupported)
        {
            return new VisionRoute(primary, false, null);
        }

        var fallback = string.IsNullOrWhiteSpace(visionModel)
            ? DefaultDeepSeekVisionModel
            : visionModel.Trim();

        if (GetVisionSupport(endpoint, fallback) == VisionSupport.NotSupported)
        {
            return new VisionRoute(
                primary,
                false,
                $"当前模型 {primary} 不支持图片输入，而设置的视觉模型「{fallback}」也不支持图片。请在「设置 → AI 组件设置」把视觉模型设为 {DefaultDeepSeekVisionModel}。");
        }

        return new VisionRoute(fallback, true, null);
    }
}
