using System.Text;
using System.Text.Encodings.Web;
using System.Globalization;
using System.Text.Json;
using AIIsland.Agent.Infrastructure;

namespace AIIsland.Agent.Services;

/// <summary>一条长期记忆。</summary>
public sealed class MemoryItem
{
    /// <summary>记忆 ID，用于精确删除。</summary>
    public string Id { get; set; }

    /// <summary>记忆类型：fact / preference / event / request。</summary>
    public string Kind { get; set; } = MemoryStore.DefaultKind;

    /// <summary>记忆内容。</summary>
    public string Text { get; set; }

    /// <summary>创建时间（本地时间）。</summary>
    public DateTime CreatedAt { get; set; }
}

/// <summary>导入可迁移记忆 JSON 的结果。</summary>
public sealed class MemoryImportResult
{
    public bool Success { get; set; }

    public string Error { get; set; }

    /// <summary>实际新增的记忆条数。</summary>
    public int Added { get; set; }

    /// <summary>与现有记忆或文件中前面条目重复而跳过的条数。</summary>
    public int Duplicate { get; set; }

    /// <summary>格式无效而跳过的条数。</summary>
    public int Invalid { get; set; }

    /// <summary>因达到记忆条数上限而未能导入的条数。</summary>
    public int SkippedFull { get; set; }

    /// <summary>导入后的记忆总条数。</summary>
    public int Count { get; set; }
}

/// <summary>
/// 长期记忆存储。保存在插件配置目录下的 <c>memory.json</c> 中，
/// 让 AI 在每次对话时都能回顾用户偏好、事实、事件与请求。
/// </summary>
public sealed class MemoryStore
{
    /// <summary>记忆条数上限，超出后丢弃最旧的记忆。</summary>
    public const int MaxItems = 200;

    /// <summary>默认的记忆类型：事实。</summary>
    public const string DefaultKind = "fact";

    /// <summary>工具与提示词中使用的记忆类型。</summary>
    public static readonly IReadOnlyList<string> Kinds = new[] { "fact", "preference", "event", "request" };

    /// <summary>可迁移记忆 JSON 的格式标识。</summary>
    public const string PortableFormat = "aiisland-agent-memory";

    /// <summary>可迁移记忆 JSON 的格式版本。</summary>
    public const int PortableVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions PortableJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly object _gate = new();
    private readonly string _filePath;
    private readonly List<MemoryItem> _items = new();

    public MemoryStore(PluginPaths paths)
    {
        if (paths is null)
        {
            throw new ArgumentNullException(nameof(paths));
        }

        _filePath = paths.Combine("memory.json");
        Load();
        Current = this;
    }

    /// <summary>最近构造的存储实例，供静态工具函数使用。</summary>
    public static MemoryStore Current { get; private set; }

    /// <summary>当前记忆快照（按创建时间从旧到新）。</summary>
    public IReadOnlyList<MemoryItem> Items
    {
        get
        {
            lock (_gate)
            {
                return _items.ToList();
            }
        }
    }

    /// <summary>
    /// 添加一条记忆。相同类型且内容完全相同的记忆不会重复添加，直接返回已有项。
    /// 内容为空时抛出 <see cref="ArgumentException"/>，由工具层转成失败结果。
    /// </summary>
    public MemoryItem Add(string kind, string text)
    {
        var normalizedText = (text ?? string.Empty).Trim();
        if (normalizedText.Length == 0)
        {
            throw new ArgumentException("记忆内容不能为空。", nameof(text));
        }

        var normalizedKind = NormalizeKind(kind) ?? DefaultKind;

        lock (_gate)
        {
            var existing = _items.FirstOrDefault(item =>
                string.Equals(item.Kind, normalizedKind, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.Text, normalizedText, StringComparison.Ordinal));
            if (existing is not null)
            {
                return existing;
            }

            var id = NewId();
            while (_items.Any(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase)))
            {
                id = NewId();
            }

            var item = new MemoryItem
            {
                Id = id,
                Kind = normalizedKind,
                Text = normalizedText,
                CreatedAt = DateTime.Now
            };

            _items.Add(item);
            TrimLocked();
            SaveLocked();
            return item;
        }
    }

    /// <summary>
    /// 删除一条记忆。先按 ID 精确匹配，再按内容精确匹配，最后按内容包含匹配；
    /// 只有唯一命中时才删除，返回是否删除成功。
    /// </summary>
    public bool Remove(string idOrText)
    {
        lock (_gate)
        {
            var candidates = FindCandidatesLocked(idOrText);
            if (candidates.Count != 1)
            {
                return false;
            }

            _items.Remove(candidates[0]);
            SaveLocked();
            return true;
        }
    }

    /// <summary>
    /// 查找删除时可能命中的记忆，用于匹配到多条时给用户提示。
    /// 匹配顺序与 <see cref="Remove"/> 一致（ID 精确 → 内容精确 → 内容包含）。
    /// </summary>
    public IReadOnlyList<MemoryItem> FindCandidates(string idOrText)
    {
        lock (_gate)
        {
            return FindCandidatesLocked(idOrText);
        }
    }

    /// <summary>按内容或类型搜索记忆（不区分大小写）；查询为空时返回全部记忆。</summary>
    public IReadOnlyList<MemoryItem> Search(string query)
    {
        var key = (query ?? string.Empty).Trim();

        lock (_gate)
        {
            if (key.Length == 0)
            {
                return _items.ToList();
            }

            return _items
                .Where(item => item.Text.Contains(key, StringComparison.OrdinalIgnoreCase) ||
                               item.Kind.Contains(key, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }

    /// <summary>
    /// 把全部记忆导出为可迁移 JSON。格式包含 format / version / exportedAt / count / items，
    /// 只包含可跨设备理解的数据，不包含本机文件路径或内部 ID。
    /// </summary>
    public string ExportPortableJson()
    {
        List<MemoryItem> snapshot;
        lock (_gate)
        {
            snapshot = _items
                .OrderBy(item => item.CreatedAt)
                .ToList();
        }

        var package = new
        {
            format = PortableFormat,
            version = PortableVersion,
            exportedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
            count = snapshot.Count,
            items = snapshot.Select(item => new
            {
                kind = item.Kind,
                text = item.Text,
                createdAt = ToPortableTime(item.CreatedAt)
            }).ToList()
        };

        return JsonSerializer.Serialize(package, PortableJsonOptions);
    }

    /// <summary>
    /// 从可迁移 JSON 导入记忆，与现有记忆合并；重复项和格式错误的条目会跳过，
    /// 不会删除或覆盖现有记忆。也兼容直接导入旧版 <c>memory.json</c> 的数组格式。
    /// </summary>
    public MemoryImportResult ImportPortableJson(string json)
    {
        var result = new MemoryImportResult();

        if (string.IsNullOrWhiteSpace(json))
        {
            result.Error = "要导入的记忆 JSON 为空。";
            return result;
        }

        List<PortableMemoryEntry> entries;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            JsonElement items;
            if (root.ValueKind == JsonValueKind.Array)
            {
                // 兼容旧版 memory.json：直接是 MemoryItem 数组。
                items = root;
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                var format = root.TryGetProperty("format", out var formatElement) &&
                             formatElement.ValueKind == JsonValueKind.String
                    ? formatElement.GetString()
                    : null;
                if (!string.Equals(format, PortableFormat, StringComparison.Ordinal))
                {
                    result.Error = "这不是 AIIsland Agent 的记忆导出文件（format 字段不匹配）。";
                    return result;
                }

                if (root.TryGetProperty("version", out var versionElement))
                {
                    if (!versionElement.TryGetInt32(out var version) || version <= 0)
                    {
                        result.Error = "记忆导出文件的 version 字段无效。";
                        return result;
                    }

                    if (version > PortableVersion)
                    {
                        result.Error =
                            $"记忆导出文件的格式版本是 {version}，当前插件只支持版本 {PortableVersion}，请先更新插件。";
                        return result;
                    }
                }

                if (!root.TryGetProperty("items", out items) || items.ValueKind != JsonValueKind.Array)
                {
                    result.Error = "记忆导出文件缺少 items 数组。";
                    return result;
                }
            }
            else
            {
                result.Error = "记忆 JSON 必须是对象或数组。";
                return result;
            }

            if (items.GetArrayLength() > MaxItems * 10)
            {
                result.Error = $"记忆条目过多（最多允许 {MaxItems * 10} 条）。";
                return result;
            }

            entries = ParsePortableEntries(items, result);
        }
        catch (JsonException ex)
        {
            result.Error = "记忆 JSON 解析失败：" + ex.Message;
            return result;
        }
        catch (Exception ex)
        {
            result.Error = "读取记忆 JSON 失败：" + ex.Message;
            return result;
        }

        lock (_gate)
        {
            var existingKeys = new HashSet<string>(
                _items.Select(item => DedupeKey(item.Kind, item.Text)),
                StringComparer.Ordinal);
            var added = 0;

            foreach (var entry in entries)
            {
                if (!existingKeys.Add(DedupeKey(entry.Kind, entry.Text)))
                {
                    result.Duplicate++;
                    continue;
                }

                if (_items.Count + added >= MaxItems)
                {
                    result.SkippedFull++;
                    continue;
                }

                var id = NewId();
                while (_items.Any(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase)))
                {
                    id = NewId();
                }

                _items.Add(new MemoryItem
                {
                    Id = id,
                    Kind = entry.Kind,
                    Text = entry.Text,
                    CreatedAt = entry.CreatedAt
                });
                added++;
            }

            if (added > 0)
            {
                _items.Sort((left, right) => left.CreatedAt.CompareTo(right.CreatedAt));
                SaveLocked();
            }

            result.Success = true;
            result.Added = added;
            result.Count = _items.Count;
        }

        return result;
    }

    private static List<PortableMemoryEntry> ParsePortableEntries(
        JsonElement items, MemoryImportResult result)
    {
        var entries = new List<PortableMemoryEntry>();
        foreach (var element in items.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                result.Invalid++;
                continue;
            }

            var text = element.TryGetProperty("text", out var textElement) &&
                       textElement.ValueKind == JsonValueKind.String
                ? textElement.GetString()?.Trim()
                : null;
            if (string.IsNullOrWhiteSpace(text))
            {
                result.Invalid++;
                continue;
            }

            var rawKind = element.TryGetProperty("kind", out var kindElement) &&
                          kindElement.ValueKind == JsonValueKind.String
                ? kindElement.GetString()
                : null;
            var kind = NormalizeKind(rawKind);
            if (kind is null)
            {
                result.Invalid++;
                continue;
            }

            var createdAt = DateTime.Now;
            if (element.TryGetProperty("createdAt", out var createdElement) &&
                createdElement.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(
                    createdElement.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var parsed))
            {
                createdAt = parsed.LocalDateTime;
            }

            entries.Add(new PortableMemoryEntry(kind, text, createdAt));
        }

        return entries;
    }

    private static string DedupeKey(string kind, string text)
    {
        return (kind ?? DefaultKind) + "\u001f" + (text ?? string.Empty);
    }

    private static string ToPortableTime(DateTime value)
    {
        // 旧版 memory.json 里的时间可能是 Unspecified，按本机本地时间解释后带偏移量导出。
        return new DateTimeOffset(value).ToString("O", CultureInfo.InvariantCulture);
    }

    private sealed record PortableMemoryEntry(string Kind, string Text, DateTime CreatedAt);

    /// <summary>
    /// 生成给实时上下文消息用的记忆段落：按创建时间倒序，每条形如「- [fact] 内容（2026-12-14）」。
    /// 没有记忆时返回「（暂无）」；超过 <paramref name="maxChars"/> 时截断并说明还有多少条未列出。
    /// </summary>
    public string BuildPromptSection(int maxChars = 1200)
    {
        if (maxChars < 32)
        {
            maxChars = 32;
        }

        List<MemoryItem> snapshot;
        lock (_gate)
        {
            snapshot = _items
                .OrderByDescending(item => item.CreatedAt)
                .ToList();
        }

        if (snapshot.Count == 0)
        {
            return "（暂无）";
        }

        // 为“还有 N 条记忆未列出”预留的大致长度。
        const int omittedHintReserve = 24;

        var lines = new List<string>();
        var used = 0;

        foreach (var item in snapshot)
        {
            var prefix = $"- [{item.Kind}] ";
            var suffix = $"（{item.CreatedAt:yyyy-MM-dd}）";
            var line = prefix + item.Text + suffix;
            var isFirst = lines.Count == 0;
            var omittedAfter = snapshot.Count - lines.Count - 1;
            var reserve = omittedAfter > 0 ? omittedHintReserve : 0;
            var needed = line.Length + (isFirst ? 0 : 1);

            if (isFirst)
            {
                // 第一条就超长时截断内容，至少让提示词能看到一部分记忆。
                if (needed + reserve > maxChars)
                {
                    var available = maxChars - prefix.Length - suffix.Length - 1;
                    if (available > 0 && item.Text.Length > available)
                    {
                        line = prefix + item.Text.Substring(0, available) + "…" + suffix;
                    }
                    else if (line.Length > maxChars)
                    {
                        line = line.Substring(0, Math.Max(1, maxChars - 1)) + "…";
                    }

                    lines.Add(line);
                    break;
                }
            }
            else if (used + needed + reserve > maxChars)
            {
                break;
            }

            lines.Add(line);
            used += needed;
        }

        var omitted = snapshot.Count - lines.Count;
        if (omitted > 0)
        {
            lines.Add($"……（还有 {omitted} 条记忆未列出）");
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// 把输入规范化为 fact / preference / event / request 之一。
    /// 空值返回 <see cref="DefaultKind"/>；无法识别的类型返回 null。
    /// </summary>
    public static string NormalizeKind(string kind)
    {
        var value = (kind ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return DefaultKind;
        }

        return value.ToLowerInvariant() switch
        {
            "fact" or "事实" or "信息" or "知识" => "fact",
            "preference" or "偏好" or "喜好" or "习惯" or "口味" => "preference",
            "event" or "事件" or "经历" or "记事" => "event",
            "request" or "请求" or "要求" or "待办" or "任务" or "指令" => "request",
            _ => null
        };
    }

    private List<MemoryItem> FindCandidatesLocked(string idOrText)
    {
        var key = (idOrText ?? string.Empty).Trim();
        if (key.Length == 0)
        {
            return new List<MemoryItem>();
        }

        var byId = _items
            .Where(item => string.Equals(item.Id, key, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (byId.Count > 0)
        {
            return byId;
        }

        var byExactText = _items
            .Where(item => string.Equals(item.Text, key, StringComparison.Ordinal))
            .ToList();
        if (byExactText.Count > 0)
        {
            return byExactText;
        }

        return _items
            .Where(item => item.Text.Contains(key, StringComparison.OrdinalIgnoreCase))
            .ToList();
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
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            var items = JsonSerializer.Deserialize<List<MemoryItem>>(json, JsonOptions);
            if (items is null)
            {
                return;
            }

            var loaded = new List<MemoryItem>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.Text))
                {
                    continue;
                }

                var text = item.Text.Trim();
                var kind = NormalizeKind(item.Kind) ?? DefaultKind;
                if (loaded.Any(existing =>
                        string.Equals(existing.Kind, kind, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(existing.Text, text, StringComparison.Ordinal)))
                {
                    continue;
                }

                var id = string.IsNullOrWhiteSpace(item.Id) ? NewId() : item.Id.Trim();
                while (!ids.Add(id))
                {
                    id = NewId();
                }

                loaded.Add(new MemoryItem
                {
                    Id = id,
                    Kind = kind,
                    Text = text,
                    CreatedAt = item.CreatedAt == default ? DateTime.Now : item.CreatedAt
                });
            }

            loaded.Sort((left, right) => left.CreatedAt.CompareTo(right.CreatedAt));
            if (loaded.Count > MaxItems)
            {
                loaded.RemoveRange(0, loaded.Count - MaxItems);
            }

            lock (_gate)
            {
                _items.Clear();
                _items.AddRange(loaded);
            }
        }
        catch
        {
            // 文件损坏或无法读取时静默回退为空列表，不影响插件其余功能。
            lock (_gate)
            {
                _items.Clear();
            }
        }
    }

    private void TrimLocked()
    {
        if (_items.Count <= MaxItems)
        {
            return;
        }

        _items.Sort((left, right) => left.CreatedAt.CompareTo(right.CreatedAt));
        _items.RemoveRange(0, _items.Count - MaxItems);
    }

    private void SaveLocked()
    {
        try
        {
            var json = JsonSerializer.Serialize(_items, JsonOptions);
            File.WriteAllText(_filePath, json, new UTF8Encoding(false));
        }
        catch
        {
            // 保存失败不打断对话，记忆在本次运行内仍然有效。
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 8);
}
