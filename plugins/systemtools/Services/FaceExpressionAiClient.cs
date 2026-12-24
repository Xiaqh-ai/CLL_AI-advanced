using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SystemTools.Shared;

namespace SystemTools.Services;

public sealed class FaceAiSettings
{
    public string Endpoint { get; init; } = string.Empty;
    public string ApiKey { get; init; } = string.Empty;
    public string ApiModel { get; init; } = string.Empty;
    public string VisionModel { get; init; } = string.Empty;
    public int TimeoutSeconds { get; init; } = 60;
}

public sealed record FaceAiResult(bool Success, string Text, string Error, string Model);

/// <summary>
/// 把单张人脸交给 AIIsland 已配置的 OpenAI 兼容视觉模型识别。
/// 只读取 AIIsland 的本机配置（默认 Config\Plugins\AIIsland.Agent\agent-settings.json），
/// 不会修改配置，也不会把 API Key 写入日志或结果文件。
/// </summary>
public sealed class FaceExpressionAiClient
{
    private static readonly HttpClient HttpClient = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static readonly HashSet<string> DeepSeekTextOnlyModels = new(StringComparer.OrdinalIgnoreCase)
    {
        "deepseek-v4-pro",
        "deepseek-chat",
        "deepseek-reasoner"
    };

    private static readonly HashSet<string> DeepSeekVisionModels = new(StringComparer.OrdinalIgnoreCase)
    {
        "deepseek-flash",
        "deepseek-v4-flash",
        "deepseek-v4-flash-vision-exp"
    };

    private readonly ILogger _logger;

    public FaceExpressionAiClient(ILogger logger)
    {
        _logger = logger;
    }

    public static string ResolveSettingsPath(string configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var full = Path.GetFullPath(configuredPath.Trim());
            if (File.Exists(full))
            {
                return full;
            }

            throw new FileNotFoundException($"指定的 AI 配置文件不存在：{full}");
        }

        var pluginFolder = GlobalConstants.Information.PluginFolder;
        if (string.IsNullOrWhiteSpace(pluginFolder))
        {
            throw new InvalidOperationException("无法定位插件目录，不能自动查找 AIIsland 的 AI 配置。");
        }

        var dataDirectory = Path.GetFullPath(Path.Combine(pluginFolder, "..", ".."));
        var candidates = new[]
        {
            Path.Combine(dataDirectory, "Config", "Plugins", "AIIsland.Agent", "agent-settings.json"),
            Path.Combine(dataDirectory, "PluginConfigs", "AIIsland.Agent", "agent-settings.json"),
            Path.Combine(dataDirectory, "Plugins", "AIIsland.Agent", "agent-settings.json")
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            "找不到 AIIsland 的 AI 配置（agent-settings.json）。" +
            "请确认 AIIsland Agent 已安装并配置好 API，或在行动设置中手动指定 aiSettingsPath。");
    }

    public static FaceAiSettings LoadSettings(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        string Read(string name)
        {
            if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString() ?? string.Empty;
            }

            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.String)
                {
                    return property.Value.GetString() ?? string.Empty;
                }
            }

            return string.Empty;
        }

        int timeout = 60;
        if (root.TryGetProperty("ApiTimeoutSeconds", out var timeoutElement) && timeoutElement.TryGetInt32(out var parsedTimeout))
        {
            timeout = Math.Clamp(parsedTimeout, 5, 180);
        }

        return new FaceAiSettings
        {
            Endpoint = Read("ApiEndpoint").Trim(),
            ApiKey = Read("ApiKey").Trim(),
            ApiModel = Read("ApiModel").Trim(),
            VisionModel = Read("VisionModel").Trim(),
            TimeoutSeconds = timeout
        };
    }

    public async Task<FaceAiResult> RecognizeFaceAsync(
        FaceAiSettings settings,
        string imagePath,
        string prompt,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(settings.Endpoint) ||
            !Uri.TryCreate(settings.Endpoint, UriKind.Absolute, out var endpointUri) ||
            !(endpointUri.Scheme == Uri.UriSchemeHttp || endpointUri.Scheme == Uri.UriSchemeHttps))
        {
            return new FaceAiResult(false, string.Empty, "AIIsland 的 API 接口地址无效。", string.Empty);
        }

        if (string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            return new FaceAiResult(false, string.Empty, "AIIsland 的 API Key 为空。", string.Empty);
        }

        if (!File.Exists(imagePath))
        {
            return new FaceAiResult(false, string.Empty, $"找不到人脸图片：{imagePath}", string.Empty);
        }

        var model = ResolveVisionModel(settings);
        if (string.IsNullOrWhiteSpace(model))
        {
            return new FaceAiResult(false, string.Empty, "没有可用的视觉模型。", string.Empty);
        }

        byte[] imageBytes;
        try
        {
            imageBytes = await File.ReadAllBytesAsync(imagePath, cancellationToken);
        }
        catch (Exception ex)
        {
            return new FaceAiResult(false, string.Empty, "读取人脸图片失败：" + ex.Message, model);
        }

        var mimeType = Path.GetExtension(imagePath).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            _ => "image/png"
        };
        var dataUrl = $"data:{mimeType};base64,{Convert.ToBase64String(imageBytes)}";
        var requestBody = new
        {
            model,
            stream = false,
            temperature = 0.2,
            max_tokens = 1024,
            messages = new[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = prompt },
                        new
                        {
                            type = "image_url",
                            image_url = new
                            {
                                url = dataUrl,
                                detail = "high"
                            }
                        }
                    }
                }
            }
        };

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        using var request = new HttpRequestMessage(HttpMethod.Post, endpointUri)
        {
            Content = new StringContent(JsonSerializer.Serialize(requestBody), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);

        try
        {
            using var response = await HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            var body = await response.Content.ReadAsStringAsync(timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                var snippet = body.Length > 600 ? body[..600] : body;
                _logger?.LogWarning("AI 识别请求失败：HTTP {Status}，{Body}", (int)response.StatusCode, snippet);
                return new FaceAiResult(
                    false,
                    string.Empty,
                    $"AI 接口返回 HTTP {(int)response.StatusCode}：{snippet}",
                    model);
            }

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            string content = string.Empty;
            string finishReason = string.Empty;
            if (root.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var choice = choices[0];
                if (choice.TryGetProperty("finish_reason", out var finishElement) && finishElement.ValueKind == JsonValueKind.String)
                {
                    finishReason = finishElement.GetString() ?? string.Empty;
                }

                if (choice.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object)
                {
                    if (message.TryGetProperty("content", out var contentElement) && contentElement.ValueKind == JsonValueKind.String)
                    {
                        content = (contentElement.GetString() ?? string.Empty).Trim();
                    }

                    // 某些思考模型会先返回 reasoning_content；仅在没有正文时用于错误提示。
                    if (string.IsNullOrWhiteSpace(content) &&
                        message.TryGetProperty("reasoning_content", out var reasoningElement) &&
                        reasoningElement.ValueKind == JsonValueKind.String)
                    {
                        var reasoning = (reasoningElement.GetString() ?? string.Empty).Trim();
                        if (!string.IsNullOrWhiteSpace(reasoning))
                        {
                            content = reasoning;
                        }
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(content))
            {
                var error = string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase)
                    ? "AI 回复被 max_tokens 截断，未返回正文。"
                    : "AI 返回了空内容。";
                return new FaceAiResult(false, string.Empty, error, model);
            }

            return new FaceAiResult(true, content, string.Empty, model);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new FaceAiResult(false, string.Empty, $"AI 识别超时（{settings.TimeoutSeconds} 秒）。", model);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "AI 识别请求异常");
            return new FaceAiResult(false, string.Empty, "AI 识别请求异常：" + ex.Message, model);
        }
    }

    private static string ResolveVisionModel(FaceAiSettings settings)
    {
        var primary = settings.ApiModel;
        var vision = string.IsNullOrWhiteSpace(settings.VisionModel) ? string.Empty : settings.VisionModel;
        var isOfficialDeepSeek = Uri.TryCreate(settings.Endpoint, UriKind.Absolute, out var uri) &&
                                 string.Equals(uri.Host, "api.deepseek.com", StringComparison.OrdinalIgnoreCase);

        if (isOfficialDeepSeek && DeepSeekTextOnlyModels.Contains(primary))
        {
            var fallback = string.IsNullOrWhiteSpace(vision) ? "deepseek-flash" : vision;
            return DeepSeekTextOnlyModels.Contains(fallback) ? string.Empty : fallback;
        }

        if (!string.IsNullOrWhiteSpace(vision))
        {
            if (isOfficialDeepSeek && DeepSeekVisionModels.Contains(vision))
            {
                return vision;
            }

            if (!isOfficialDeepSeek || DeepSeekVisionModels.Contains(vision))
            {
                return vision;
            }
        }

        return primary;
    }
}
