namespace AIIsland.Agent.Infrastructure;

/// <summary>
/// 插件设置。保存在插件配置目录下的 <c>agent-settings.json</c> 中。
/// </summary>
public sealed class AgentSettings
{
    /// <summary>OpenAI 兼容的 chat/completions 接口地址。</summary>
    public string ApiEndpoint { get; set; } = "https://api.deepseek.com/chat/completions";

    /// <summary>接口密钥（仅保存在本机插件配置目录）。</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>主模型名称（文字对话）；图片输入需要视觉模型，见 <see cref="VisionModel"/>。</summary>
    public string ApiModel { get; set; } = "deepseek-flash";

    /// <summary>
    /// 视觉模型：DeepSeek 官方主模型已知不支持图片（如 deepseek-v4-pro）且本轮带图片时自动改用；
    /// 纯文字对话仍使用 <see cref="ApiModel"/>。留空回退为 deepseek-flash。
    /// </summary>
    public string VisionModel { get; set; } = "deepseek-flash";

    /// <summary>
    /// 单次回复的最大 token 数（思考模式下包含思维链 token）。DeepSeek 官方模型思考时实际预算至少 16384，
    /// 若 finish_reason=length 且没有正文，会在重试时自动翻倍，避免模型一直在思考却没有最终回复。
    /// </summary>
    public int MaxTokens { get; set; } = 1024;

    /// <summary>请求超时秒数。</summary>
    public int ApiTimeoutSeconds { get; set; } = 60;

    /// <summary>是否把历史对话作为上下文发给模型。</summary>
    public bool EnableContext { get; set; } = true;

    /// <summary>上下文最多携带多少条历史消息（user/assistant 各算一条，0 表示不携带历史；范围 0–60）。</summary>
    public int ContextMaxTurns { get; set; } = 20;

    /// <summary>一次对话中最多允许 AI 调用多少次工具（上限 30 轮）。</summary>
    public int MaxRounds { get; set; } = 30;

    /// <summary>模型每轮回复里最多允许包含多少个动作。</summary>
    public int MaxActionsPerRound { get; set; } = 5;

    /// <summary>AI 给出最终回答后，是否用 ClassIsland 语音服务播报。</summary>
    public bool SpeakAnswers { get; set; }

    /// <summary>AI 给出最终回答后，是否额外弹出一条 ClassIsland 提醒。</summary>
    public bool ShowNotificationOnAnswer { get; set; }

    /// <summary>CASL 自动化总开关。关闭后所有时间/事件任务暂停执行，已有任务保留。</summary>
    public bool EnableCasl { get; set; } = true;

    /// <summary>采样温度，空值表示不发送该参数。</summary>
    public double? Temperature { get; set; } = 0.2;

    /// <summary>是否开启深度思考（推理）。仅对支持 reasoning_effort 的模型生效。</summary>
    public bool EnableDeepThinking { get; set; }

    /// <summary>思考强度：Auto / Low / Medium / High。</summary>
    public string ThinkingEffort { get; set; } = "Auto";

    /// <summary>回复语气预设：默认 / 简洁 / 活泼 / 严肃 / 温柔 / 幽默 / 自定义。</summary>
    public string Tone { get; set; } = "默认";

    /// <summary>自定义语气说明，Tone 为“自定义”时生效。</summary>
    public string CustomTone { get; set; } = string.Empty;

    /// <summary>上一次输入过的指令，仅用于界面回填。</summary>
    public string LastPrompt { get; set; }
}
