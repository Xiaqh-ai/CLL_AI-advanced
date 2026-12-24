namespace AIIsland.Agent.Ai;

/// <summary>一条对话消息。带 <see cref="Images"/> 时会以多模态 content 数组发送。</summary>
public sealed class ChatMessage
{
    public string Role { get; set; }

    public string Content { get; set; }

    public IReadOnlyList<ChatImage> Images { get; set; }
}

/// <summary>随消息发送的图片。</summary>
public sealed class ChatImage
{
    public string FileName { get; set; }

    public string MediaType { get; set; }

    /// <summary>
    /// 原图文件字节：附件选择时原样读入，不缩放、不裁剪、不重编码；
    /// 发送时以 detail=high 声明按完整大小处理。
    /// </summary>
    public byte[] Data { get; set; }
}

/// <summary>一次 API 请求的参数（来自插件设置）。</summary>
public sealed class ChatApiOptions
{
    public string Endpoint { get; set; }

    public string ApiKey { get; set; }

    public string Model { get; set; }

    public double? Temperature { get; set; }

    public int? MaxTokens { get; set; }

    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>是否开启深度思考（推理）。</summary>
    public bool EnableDeepThinking { get; set; }

    /// <summary>思考强度：Auto / Low / Medium / High。</summary>
    public string ThinkingEffort { get; set; }

    /// <summary>是否要求接口返回 JSON（response_format: json_object）。</summary>
    public bool ResponseFormatJson { get; set; }
}

/// <summary>一次 API 调用的结果。</summary>
public sealed class ChatCompletionResult
{
    public bool Success { get; set; }

    public string Content { get; set; } = string.Empty;

    public string Reasoning { get; set; } = string.Empty;

    /// <summary>choices[0].finish_reason：stop / length / content_filter 等；接口未返回时为空。</summary>
    public string FinishReason { get; set; } = string.Empty;

    public string Error { get; set; }

    public long DurationMs { get; set; }

    /// <summary>本次请求的输入 token 总数（usage.prompt_tokens）。</summary>
    public long PromptTokens { get; set; }

    /// <summary>本次请求的输出 token 总数（usage.completion_tokens）。</summary>
    public long CompletionTokens { get; set; }

    /// <summary>本次请求的计费 token 总数（usage.total_tokens）。</summary>
    public long TotalTokens { get; set; }

    /// <summary>本次请求命中的前缀缓存 token 数（DeepSeek prompt_cache_hit_tokens 等）。</summary>
    public long PromptCacheHitTokens { get; set; }

    /// <summary>本次请求未命中的输入 token 数（DeepSeek prompt_cache_miss_tokens 等）。</summary>
    public long PromptCacheMissTokens { get; set; }
}

/// <summary>从服务商 /models 接口获取的模型列表。</summary>
public sealed class ChatModelListResult
{
    public bool Success { get; set; }

    public List<string> Models { get; set; } = new();

    public string Error { get; set; }

    /// <summary>实际请求的模型列表地址。</summary>
    public string Source { get; set; }
}
