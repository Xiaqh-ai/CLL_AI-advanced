using System.Text.Encodings.Web;
using System.Text.Json;
using AIIsland.Agent.Infrastructure;

namespace AIIsland.Agent.Ai;

/// <summary>保存在本地的对话轮次（只存文本，不存图片）。</summary>
public sealed class ConversationTurn
{
    public string Role { get; set; }

    public string Content { get; set; }

    public string CreatedAt { get; set; }

    /// <summary>该轮 assistant 回复累计命中的输入缓存 token 数（旧记录缺省为 0）。</summary>
    public long PromptCacheHitTokens { get; set; }

    /// <summary>该轮 assistant 回复累计未命中的输入缓存 token 数（旧记录缺省为 0）。</summary>
    public long PromptCacheMissTokens { get; set; }

    /// <summary>该轮 assistant 回复按 DeepSeek 官方价估算的人民币费用（保留四位小数；旧记录或缺省为 null）。</summary>
    public decimal? CostCny { get; set; }
}

/// <summary>
/// 对话上下文存储：把用户与助手的文本往返持久化到 conversation.json，
/// 每次请求把最近若干轮作为 messages 发给模型，实现跨请求的上下文。
/// </summary>
public sealed class ConversationStore
{
    // 聊天记录与“发给模型的上下文”分开：这里保留更长的本地历史，上下文长度由设置控制。
    private const int MaxTurns = 200;
    private const int MaxTotalChars = 120000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions ProtocolJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly object _gate = new();
    private readonly List<ConversationTurn> _turns = new();
    private readonly string _filePath;

    public ConversationStore(PluginPaths paths)
    {
        _filePath = paths.Combine("conversation.json");
        Current = this;
        Load();
    }

    public static ConversationStore Current { get; private set; }

    /// <summary>每次新增/清空历史时递增，界面用它判断是否需要重新加载历史。</summary>
    public int Version { get; private set; }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _turns.Count;
            }
        }
    }

    public IReadOnlyList<ConversationTurn> Turns
    {
        get
        {
            lock (_gate)
            {
                return _turns.ToList();
            }
        }
    }

    /// <summary>取最近 maxTurns 条消息（保持原顺序）。</summary>
    public IReadOnlyList<ConversationTurn> GetRecent(int maxTurns)
    {
        lock (_gate)
        {
            var count = Math.Clamp(maxTurns, 0, _turns.Count);
            if (count == 0)
            {
                return Array.Empty<ConversationTurn>();
            }

            return _turns.Skip(_turns.Count - count).ToList();
        }
    }

    public void Add(
        string role,
        string content,
        long promptCacheHitTokens = 0,
        long promptCacheMissTokens = 0,
        decimal? costCny = null)
    {
        if (string.IsNullOrWhiteSpace(role) || string.IsNullOrWhiteSpace(content))
        {
            return;
        }

        lock (_gate)
        {
            _turns.Add(new ConversationTurn
            {
                Role = role.Trim(),
                Content = content.Trim(),
                CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                PromptCacheHitTokens = Math.Max(0, promptCacheHitTokens),
                PromptCacheMissTokens = Math.Max(0, promptCacheMissTokens),
                CostCny = costCny
            });
            Version++;
            TrimLocked();
            SaveLocked();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _turns.Clear();
            Version++;
            SaveLocked();
        }
    }

    private void TrimLocked()
    {
        while (_turns.Count > MaxTurns)
        {
            _turns.RemoveAt(0);
        }

        var total = _turns.Sum(turn => turn.Content?.Length ?? 0);
        while (_turns.Count > 2 && total > MaxTotalChars)
        {
            total -= _turns[0].Content?.Length ?? 0;
            _turns.RemoveAt(0);
        }

        // 上下文从用户消息开始更自然，避免开头的孤立 assistant。
        while (_turns.Count > 0 && !string.Equals(_turns[0].Role, "user", StringComparison.OrdinalIgnoreCase))
        {
            _turns.RemoveAt(0);
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<List<ConversationTurn>>(json, JsonOptions);
            if (loaded is null)
            {
                return;
            }

            lock (_gate)
            {
                _turns.Clear();
                var migrated = false;
                foreach (var turn in loaded)
                {
                    if (turn is null ||
                        string.IsNullOrWhiteSpace(turn.Role) ||
                        string.IsNullOrWhiteSpace(turn.Content))
                    {
                        continue;
                    }

                    // 旧版本把 assistant 回复以纯文本存入历史，会让模型模仿成纯文本回复，
                    // 破坏 JSON 协议；加载时统一迁移成 {"reply":"..."} 协议消息。
                    if (string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase))
                    {
                        var normalized = NormalizeAssistantContent(turn.Content);
                        if (!string.Equals(normalized, turn.Content, StringComparison.Ordinal))
                        {
                            turn.Content = normalized;
                            migrated = true;
                        }
                    }

                    _turns.Add(turn);
                }

                TrimLocked();
                if (migrated)
                {
                    SaveLocked();
                }
            }
        }
        catch
        {
            // 文件损坏/不可读时从空上下文开始。
        }
    }

    private void SaveLocked()
    {
        try
        {
            File.WriteAllText(_filePath, JsonSerializer.Serialize(_turns, JsonOptions));
        }
        catch
        {
            // 写盘失败不影响本次对话。
        }
    }

    /// <summary>确保 assistant 历史是协议 JSON（reply/ask/actions 之一）；纯文本包装成 {"reply":"..."}。</summary>
    private static string NormalizeAssistantContent(string content)
    {
        var trimmed = content.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var document = JsonDocument.Parse(trimmed);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object &&
                    (root.TryGetProperty("reply", out _) ||
                     root.TryGetProperty("ask", out _) ||
                     root.TryGetProperty("actions", out _) ||
                     root.TryGetProperty("tool", out _)))
                {
                    return trimmed;
                }
            }
            catch (JsonException)
            {
                // 继续按纯文本处理。
            }
        }

        return JsonSerializer.Serialize(new { reply = trimmed }, ProtocolJsonOptions);
    }
}
