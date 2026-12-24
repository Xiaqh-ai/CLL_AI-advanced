using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace AIIsland.Agent.Ai;

/// <summary>
/// 直接调用 OpenAI 兼容的 /chat/completions 接口。
/// 支持标准 messages 上下文、多模态图片（data URL）与常见错误提示；
/// 不再依赖 AIIsland 的单轮 API，因此插件可以独立保存上下文。
/// </summary>
public sealed class DirectApiClient
{
    /// <summary>
    /// 图片统一按完整大小发送：DeepSeek 文档中 high 等价于 original（保留原图），
    /// OpenAI 兼容接口也以 high 请求高分辨率版本，避免默认值把大图当成缩略图处理。
    /// </summary>
    public const string FullSizeImageDetail = "high";

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private readonly ILogger<DirectApiClient> _logger;

    public DirectApiClient(ILogger<DirectApiClient> logger)
    {
        _logger = logger;
    }

    public async Task<ChatCompletionResult> CompleteAsync(
        ChatApiOptions options,
        IReadOnlyList<ChatMessage> messages,
        CancellationToken cancellationToken)
    {
        var startedAt = Environment.TickCount64;

        if (options is null)
        {
            return Fail("缺少 API 参数。", startedAt);
        }

        if (string.IsNullOrWhiteSpace(options.Endpoint) ||
            !Uri.TryCreate(options.Endpoint.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return Fail("API 接口地址无效，请填写 http(s) 地址，例如 https://api.deepseek.com/chat/completions。", startedAt);
        }

        if (string.IsNullOrWhiteSpace(options.ApiKey))
        {
            return Fail("尚未填写 API Key，请在「设置 → AI 智能助理」的 API 设置中填写。", startedAt);
        }

        if (string.IsNullOrWhiteSpace(options.Model))
        {
            return Fail("尚未填写模型名称。", startedAt);
        }

        if (messages is null || messages.Count == 0)
        {
            return Fail("没有可发送的对话消息。", startedAt);
        }

        var timeoutSeconds = Math.Clamp(options.TimeoutSeconds <= 0 ? 60 : options.TimeoutSeconds, 5, 600);
        var useJsonFormat = options.ResponseFormatJson;
        const int maxAttempts = 2;

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var body = BuildRequestBody(options, messages, useJsonFormat);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            using var request = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + options.ApiKey.Trim());
            request.Headers.TryAddWithoutValidation("Accept", "application/json");

            try
            {
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
                var text = await response.Content.ReadAsStringAsync(timeoutCts.Token);

                if (response.IsSuccessStatusCode)
                {
                    return ParseResponse(text, startedAt);
                }

                var status = (int)response.StatusCode;
                var message = ExtractError(text);

                // 部分兼容接口不支持 response_format：自动退回普通模式重试一次。
                if (useJsonFormat && (status == 400 || status == 422) && attempt == 0)
                {
                    _logger.LogInformation("接口不支持 response_format（HTTP {Status}），改用普通模式重试", status);
                    useJsonFormat = false;
                    continue;
                }

                // 限流 / 服务端临时错误重试一次。
                if (attempt == 0 && (status == 429 || status == 408 || status >= 500))
                {
                    _logger.LogWarning("API 暂时失败（HTTP {Status}），稍后重试一次：{Message}", status, message);
                    await Task.Delay(800, cancellationToken);
                    continue;
                }

                _logger.LogWarning("API 返回 HTTP {Status}：{Message}", status, message);
                return Fail($"API 返回 HTTP {status}：{message}", startedAt);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt == 0)
                {
                    _logger.LogWarning("API 请求超时，重试一次");
                    continue;
                }

                return Fail($"请求超时（{timeoutSeconds} 秒），可在设置中调大超时时间。", startedAt);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (HttpRequestException ex)
            {
                if (attempt == 0)
                {
                    _logger.LogWarning(ex, "调用 API 网络失败，重试一次");
                    await Task.Delay(500, cancellationToken);
                    continue;
                }

                _logger.LogWarning(ex, "调用 API 网络失败");
                return Fail("网络请求失败：" + ex.Message, startedAt);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "调用 API 失败");
                return Fail("API 调用失败：" + ex.Message, startedAt);
            }
        }

        return Fail("API 调用失败。", startedAt);
    }

    /// <summary>
    /// 从服务商实时获取模型列表：把 chat/completions 地址推导为 /models 地址后 GET。
    /// 兼容 OpenAI（data[].id）、Ollama 等常见返回格式；失败时返回中文错误。
    /// </summary>
    public async Task<ChatModelListResult> ListModelsAsync(
        ChatApiOptions options,
        CancellationToken cancellationToken)
    {
        if (options is null || string.IsNullOrWhiteSpace(options.Endpoint))
        {
            return ModelListFail("API 接口地址无效。", null);
        }

        if (string.IsNullOrWhiteSpace(options.ApiKey))
        {
            return ModelListFail("尚未填写 API Key，请先在「设置 → AI 智能助理」的 API 设置中填写。", null);
        }

        var source = ResolveModelsEndpoint(options.Endpoint);
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return ModelListFail("无法从接口地址推导出模型列表地址。", source);
        }

        var timeoutSeconds = Math.Clamp(options.TimeoutSeconds <= 0 ? 60 : options.TimeoutSeconds, 5, 120);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + options.ApiKey.Trim());
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        try
        {
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            var text = await response.Content.ReadAsStringAsync(timeoutCts.Token);

            if (!response.IsSuccessStatusCode)
            {
                return ModelListFail($"模型列表接口返回 HTTP {(int)response.StatusCode}：{ExtractError(text)}", source);
            }

            return ParseModels(text, source);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ModelListFail($"获取模型列表超时（{timeoutSeconds} 秒）。", source);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "获取模型列表网络失败");
            return ModelListFail("网络请求失败：" + ex.Message, source);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "获取模型列表失败");
            return ModelListFail("获取模型列表失败：" + ex.Message, source);
        }
    }

    /// <summary>把 {base}/chat/completions 推导为 {base}/models；没有该后缀时直接追加 /models。</summary>
    public static string ResolveModelsEndpoint(string chatEndpoint)
    {
        if (string.IsNullOrWhiteSpace(chatEndpoint))
        {
            return string.Empty;
        }

        var url = chatEndpoint.Trim().TrimEnd('/');
        if (url.EndsWith("/models", StringComparison.OrdinalIgnoreCase))
        {
            return url;
        }

        if (url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            url = url.Substring(0, url.Length - "/chat/completions".Length).TrimEnd('/');
        }

        return url + "/models";
    }

    private static ChatModelListResult ParseModels(string text, string source)
    {
        var result = new ChatModelListResult { Success = true, Source = source };

        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            var array = FindModelArray(root);

            if (array.ValueKind != JsonValueKind.Array)
            {
                return ModelListFail("模型列表响应格式无法识别（没有 data / models 数组）。", source);
            }

            foreach (var item in array.EnumerateArray())
            {
                var id = item.ValueKind switch
                {
                    JsonValueKind.String => item.GetString(),
                    JsonValueKind.Object when item.TryGetProperty("id", out var idElement) && idElement.ValueKind == JsonValueKind.String => idElement.GetString(),
                    JsonValueKind.Object when item.TryGetProperty("name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String => nameElement.GetString(),
                    JsonValueKind.Object when item.TryGetProperty("model", out var modelElement) && modelElement.ValueKind == JsonValueKind.String => modelElement.GetString(),
                    _ => null
                };

                if (!string.IsNullOrWhiteSpace(id) && !result.Models.Contains(id, StringComparer.Ordinal))
                {
                    result.Models.Add(id.Trim());
                }
            }

            if (result.Models.Count == 0)
            {
                return ModelListFail("接口返回了空的模型列表。", source);
            }

            result.Models.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }
        catch (JsonException ex)
        {
            return ModelListFail("模型列表响应不是合法 JSON：" + ex.Message, source);
        }
    }

    private static JsonElement FindModelArray(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            return root;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            return default;
        }

        foreach (var name in new[] { "data", "models", "result" })
        {
            if (root.TryGetProperty(name, out var value))
            {
                if (value.ValueKind == JsonValueKind.Array)
                {
                    return value;
                }

                if (value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var nested in new[] { "models", "data" })
                    {
                        if (value.TryGetProperty(nested, out var nestedValue) && nestedValue.ValueKind == JsonValueKind.Array)
                        {
                            return nestedValue;
                        }
                    }
                }
            }
        }

        return default;
    }

    private static ChatModelListResult ModelListFail(string error, string source) => new()
    {
        Success = false,
        Error = error,
        Source = source
    };

    /// <summary>构造 OpenAI 兼容的请求体（供测试与调试查看）。</summary>
    public static string BuildRequestBody(ChatApiOptions options, IReadOnlyList<ChatMessage> messages)
    {
        return BuildRequestBody(options, messages, options?.ResponseFormatJson == true);
    }

    public static string BuildRequestBody(ChatApiOptions options, IReadOnlyList<ChatMessage> messages, bool includeJsonFormat)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("model", options.Model.Trim());
            writer.WriteBoolean("stream", false);
            if (includeJsonFormat)
            {
                writer.WritePropertyName("response_format");
                writer.WriteStartObject();
                writer.WriteString("type", "json_object");
                writer.WriteEndObject();
            }

            writer.WritePropertyName("messages");
            writer.WriteStartArray();

            foreach (var message in messages)
            {
                writer.WriteStartObject();
                writer.WriteString("role", string.IsNullOrWhiteSpace(message.Role) ? "user" : message.Role);

                var images = message.Images?
                    .Where(image => image?.Data is { Length: > 0 })
                    .ToList();

                if (images is { Count: > 0 })
                {
                    writer.WritePropertyName("content");
                    writer.WriteStartArray();

                    writer.WriteStartObject();
                    writer.WriteString("type", "text");
                    writer.WriteString("text", message.Content ?? string.Empty);
                    writer.WriteEndObject();

                    foreach (var image in images)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("type", "image_url");
                        writer.WritePropertyName("image_url");
                        writer.WriteStartObject();
                        writer.WriteString(
                            "url",
                            $"data:{NormalizeMediaType(image.MediaType)};base64,{Convert.ToBase64String(image.Data)}");
                        writer.WriteString("detail", FullSizeImageDetail);
                        writer.WriteEndObject();
                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();
                }
                else
                {
                    writer.WriteString("content", message.Content ?? string.Empty);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            if (options.Temperature is not null)
            {
                writer.WriteNumber("temperature", options.Temperature.Value);
            }

            if (options.MaxTokens is > 0)
            {
                writer.WriteNumber("max_tokens", options.MaxTokens.Value);
            }

            var reasoningEffort = ResolveReasoningEffort(options);
            if (reasoningEffort is not null)
            {
                writer.WriteString("reasoning_effort", reasoningEffort);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// 思考强度只在模型支持 reasoning_effort 时才下发，避免某些严格网关把未知字段当成 400。
    /// </summary>
    private static string ResolveReasoningEffort(ChatApiOptions options)
    {
        if (options is null || !options.EnableDeepThinking || string.IsNullOrWhiteSpace(options.ThinkingEffort))
        {
            return null;
        }

        var mapped = options.ThinkingEffort.Trim().ToLowerInvariant() switch
        {
            "low" => "low",
            "medium" => "medium",
            "high" => "high",
            _ => null
        };

        if (mapped is null)
        {
            return null;
        }

        var model = (options.Model ?? string.Empty).ToLowerInvariant();
        var supports = model.Contains("o1") || model.Contains("o3") || model.Contains("o4") ||
                       model.Contains("o5") || model.Contains("gpt-5") || model.Contains("reasoner") ||
                       model.Contains("qwq") || model.Contains("qvq") || model.Contains("gemini") ||
                       model.Contains("glm-4.5") || model.Contains("thinking");

        return supports ? mapped : null;
    }

    private ChatCompletionResult ParseResponse(string text, long startedAt)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;

            if (root.TryGetProperty("error", out var errorElement) && errorElement.ValueKind != JsonValueKind.Null)
            {
                return Fail("API 返回错误：" + ExtractError(text), startedAt);
            }

            if (!root.TryGetProperty("choices", out var choices) ||
                choices.ValueKind != JsonValueKind.Array ||
                choices.GetArrayLength() == 0)
            {
                return Fail("响应中没有 choices，请检查接口地址是否为 /chat/completions。", startedAt);
            }

            var message = choices[0].TryGetProperty("message", out var messageElement)
                ? messageElement
                : default;

            if (message.ValueKind != JsonValueKind.Object)
            {
                return Fail("响应中没有 choices[0].message。", startedAt);
            }

            var content = ReadContent(message, "content");
            var reasoning = ReadContent(message, "reasoning_content");
            var finishReason = choices[0].TryGetProperty("finish_reason", out var finishReasonElement) &&
                               finishReasonElement.ValueKind == JsonValueKind.String
                ? finishReasonElement.GetString() ?? string.Empty
                : string.Empty;
            var usage = ReadUsage(root);

            return new ChatCompletionResult
            {
                Success = true,
                Content = content,
                Reasoning = reasoning,
                FinishReason = finishReason,
                PromptTokens = usage.PromptTokens,
                CompletionTokens = usage.CompletionTokens,
                TotalTokens = usage.TotalTokens,
                PromptCacheHitTokens = usage.CacheHitTokens,
                PromptCacheMissTokens = usage.CacheMissTokens,
                DurationMs = Environment.TickCount64 - startedAt
            };
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "解析 API 响应失败");
            return Fail("API 响应不是合法 JSON：" + ex.Message, startedAt);
        }
    }

    /// <summary>
    /// 解析 OpenAI 兼容响应的 usage 与缓存字段。
    /// DeepSeek 使用 prompt_cache_hit_tokens / prompt_cache_miss_tokens；
    /// OpenAI 等兼容接口可能放在 prompt_tokens_details.cached_tokens。
    /// 字段缺失时保持 0，不把“没有报告缓存”误算成 0% 命中。
    /// </summary>
    private static (long PromptTokens, long CompletionTokens, long TotalTokens, long CacheHitTokens, long CacheMissTokens) ReadUsage(
        JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return (0, 0, 0, 0, 0);
        }

        var prompt = ReadLong(usage, "prompt_tokens");
        var completion = ReadLong(usage, "completion_tokens");
        var total = ReadLong(usage, "total_tokens");

        var hasHit = TryReadLong(usage, "prompt_cache_hit_tokens", out var hit);
        if (!hasHit &&
            usage.TryGetProperty("prompt_tokens_details", out var details) &&
            details.ValueKind == JsonValueKind.Object)
        {
            hasHit = TryReadLong(details, "cached_tokens", out hit);
        }

        if (!hasHit)
        {
            hasHit = TryReadLong(usage, "cache_read_input_tokens", out hit);
        }

        var hasMiss = TryReadLong(usage, "prompt_cache_miss_tokens", out var miss);
        if (!hasMiss && hasHit && prompt >= hit)
        {
            miss = prompt - hit;
        }

        if (!hasHit && hasMiss && prompt >= miss)
        {
            hit = prompt - miss;
        }

        return (prompt, completion, total, hit, miss);
    }

    private static long ReadLong(JsonElement element, string name)
    {
        return TryReadLong(element, name, out var value) ? value : 0;
    }

    private static bool TryReadLong(JsonElement element, string name, out long value)
    {
        value = 0;
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var property))
        {
            return false;
        }

        if (property.ValueKind == JsonValueKind.Number)
        {
            if (property.TryGetInt64(out value))
            {
                return true;
            }

            if (property.TryGetDouble(out var number) && number >= 0 && number <= long.MaxValue)
            {
                value = (long)number;
                return true;
            }

            return false;
        }

        return property.ValueKind == JsonValueKind.String &&
               long.TryParse(property.GetString(), out value);
    }

    private static string ReadContent(JsonElement message, string name)
    {
        if (!message.TryGetProperty(name, out var element))
        {
            return string.Empty;
        }

        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString() ?? string.Empty,
            JsonValueKind.Array => string.Concat(element.EnumerateArray().Select(part =>
                part.ValueKind == JsonValueKind.String
                    ? part.GetString()
                    : part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String
                        ? text.GetString()
                        : string.Empty)),
            JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
            _ => element.ToString()
        };
    }

    private static string ExtractError(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "（空响应）";
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;

            if (root.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.String)
                {
                    return error.GetString() ?? "未知错误";
                }

                if (error.ValueKind == JsonValueKind.Object)
                {
                    foreach (var name in new[] { "message", "msg", "detail", "type" })
                    {
                        if (error.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                        {
                            return value.GetString() ?? "未知错误";
                        }
                    }
                }
            }

            foreach (var name in new[] { "message", "msg", "detail" })
            {
                if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                {
                    return value.GetString() ?? "未知错误";
                }
            }
        }
        catch (JsonException)
        {
            // 非 JSON 错误体，下面截断返回。
        }

        var singleLine = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length <= 300 ? singleLine : singleLine.Substring(0, 300) + "…";
    }

    private static string NormalizeMediaType(string mediaType)
    {
        return string.IsNullOrWhiteSpace(mediaType)
            ? "image/png"
            : mediaType.Trim();
    }

    private static ChatCompletionResult Fail(string error, long startedAt) => new()
    {
        Success = false,
        Error = error,
        DurationMs = Environment.TickCount64 - startedAt
    };
}
