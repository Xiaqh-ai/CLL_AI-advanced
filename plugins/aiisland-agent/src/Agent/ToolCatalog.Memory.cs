using System.Text.Json;
using System.Text;
using AIIsland.Agent.Infrastructure;
using AIIsland.Agent.Services;

namespace AIIsland.Agent.Agent;

/// <summary>长期记忆相关工具的实现。</summary>
public sealed partial class ToolCatalog
{
    private static void AddMemoryTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "memory_save",
            "把值得长期记住的信息写入记忆，之后每次对话都能看到。kind 可选 fact（事实）/ preference（偏好）/ event（事件）/ request（请求），默认 fact；相同内容不会重复保存。",
            "{\"text\":\"用户喜欢在数学课前提早五分钟提醒\",\"kind\":\"preference\"}",
            true,
            SaveMemoryAsync));

        tools.Add(new AgentTool(
            "memory_list",
            "读取或搜索已保存的长期记忆，可按关键词过滤（匹配内容或类型）。",
            "{\"query\":\"提醒\"}",
            false,
            ListMemoryAsync));

        tools.Add(new AgentTool(
            "memory_delete",
            "删除一条长期记忆。优先按 id 精确删除，也可以按内容精确或包含匹配；匹配到多条时需要改用 id。",
            "{\"id\":\"a1b2c3d4\"}",
            true,
            DeleteMemoryAsync));

        tools.Add(new AgentTool(
            "memory_export_json",
            "把全部长期记忆导出为可迁移 JSON 文件（含 format、version、items），保存后返回文件路径。" +
            "适合备份或迁移到另一台装有 AIIsland Agent 的机器；不包含对话历史、API Key 或课表。" +
            "用户没有指定位置时不要传 path，默认保存到「文档\\AIIsland Agent」。",
            "{\"path\":\"D:\\\\备份\\\\班级记忆.json\"}",
            true,
            ExportMemoryJsonAsync));

        tools.Add(new AgentTool(
            "memory_import_json",
            "导入一段 AIIsland Agent 可迁移记忆 JSON（内容来自 memory_export_json 或设置页导出），" +
            "与现有记忆合并：重复项跳过，不删除现有记忆；也兼容旧版 memory.json 数组。",
            "{\"json\":\"{\\\"format\\\":\\\"aiisland-agent-memory\\\",\\\"version\\\":1,\\\"items\\\":[{\\\"kind\\\":\\\"fact\\\",\\\"text\\\":\\\"班级在 302 教室\\\"}]}\"}",
            true,
            ImportMemoryJsonAsync));
    }

    private static Task<ToolOutcome> SaveMemoryAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var store = MemoryStore.Current;
        if (store is null)
        {
            return Task.FromResult(ToolOutcome.Fail("记忆服务尚未就绪"));
        }

        var text = JsonUtil.GetString(args, "text");
        if (string.IsNullOrWhiteSpace(text))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 text（要记住的内容）"));
        }

        var rawKind = JsonUtil.GetString(args, "kind");
        var kind = MemoryStore.NormalizeKind(rawKind);
        if (kind is null)
        {
            return Task.FromResult(ToolOutcome.Fail(
                $"kind 只能是 {string.Join(" / ", MemoryStore.Kinds)}，收到的是「{rawKind}」。"));
        }

        try
        {
            var item = store.Add(kind, text);
            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                id = item.Id,
                kind = item.Kind,
                text = item.Text
            })));
        }
        catch (ArgumentException ex)
        {
            return Task.FromResult(ToolOutcome.Fail(ex.Message));
        }
    }

    private static Task<ToolOutcome> ListMemoryAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var store = MemoryStore.Current;
        if (store is null)
        {
            return Task.FromResult(ToolOutcome.Fail("记忆服务尚未就绪"));
        }

        var query = JsonUtil.GetString(args, "query");
        var items = store.Search(query)
            .OrderByDescending(item => item.CreatedAt)
            .Select(item => new
            {
                id = item.Id,
                kind = item.Kind,
                text = item.Text,
                createdAt = item.CreatedAt.ToString("yyyy-MM-dd HH:mm")
            })
            .ToList();

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new { count = items.Count, items })));
    }

    private static Task<ToolOutcome> DeleteMemoryAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var store = MemoryStore.Current;
        if (store is null)
        {
            return Task.FromResult(ToolOutcome.Fail("记忆服务尚未就绪"));
        }

        var id = JsonUtil.GetString(args, "id");
        var text = JsonUtil.GetString(args, "text");
        var key = !string.IsNullOrWhiteSpace(id) ? id.Trim() : text?.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 id 或 text（要删除的记忆）"));
        }

        if (store.Remove(key))
        {
            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new { ok = true, deleted = key })));
        }

        var candidates = store.FindCandidates(key);
        if (candidates.Count > 1)
        {
            var listed = string.Join("、", candidates
                .Take(5)
                .Select(item => $"{item.Id}（{item.Text}）"));
            return Task.FromResult(ToolOutcome.Fail(
                $"「{key}」匹配到 {candidates.Count} 条记忆，请改用 id 精确删除：{listed}"));
        }

        return Task.FromResult(ToolOutcome.Fail("没有找到这条记忆"));
    }

    private static Task<ToolOutcome> ExportMemoryJsonAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var store = MemoryStore.Current;
        if (store is null)
        {
            return Task.FromResult(ToolOutcome.Fail("记忆服务尚未就绪"));
        }

        try
        {
            var json = store.ExportPortableJson();
            var rawPath = JsonUtil.GetString(args, "path")?.Trim();
            string path;
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (string.IsNullOrWhiteSpace(documents))
                {
                    documents = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");
                }

                var folder = Path.Combine(documents, "AIIsland Agent");
                Directory.CreateDirectory(folder);
                path = UniqueExportPath(folder);
            }
            else
            {
                if (!Path.IsPathFullyQualified(rawPath))
                {
                    return Task.FromResult(ToolOutcome.Fail("path 必须是完整的绝对路径，例如 D:\\备份\\班级记忆.json"));
                }

                if (!string.Equals(Path.GetExtension(rawPath), ".json", StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(ToolOutcome.Fail("记忆导出文件必须使用 .json 扩展名。"));
                }

                path = rawPath;
                var folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    Directory.CreateDirectory(folder);
                }
            }

            File.WriteAllText(path, json, new UTF8Encoding(false));

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                path = Path.GetFullPath(path),
                count = store.Items.Count,
                format = MemoryStore.PortableFormat,
                version = MemoryStore.PortableVersion,
                note = "导出的 JSON 可在另一台机器的 AIIsland Agent 设置页通过「导入记忆（JSON）」合并导入。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("导出记忆失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> ImportMemoryJsonAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var store = MemoryStore.Current;
        if (store is null)
        {
            return Task.FromResult(ToolOutcome.Fail("记忆服务尚未就绪"));
        }

        var json = JsonUtil.GetString(args, "json");
        if (string.IsNullOrWhiteSpace(json))
        {
            return Task.FromResult(ToolOutcome.Fail(
                "缺少参数 json（可迁移记忆 JSON 的内容）。文件导入请让用户在 AI 智能助理设置页点「导入记忆（JSON）」。"));
        }

        if (json.Length > 2_000_000)
        {
            return Task.FromResult(ToolOutcome.Fail("记忆 JSON 过大（最多 2MB）。"));
        }

        var result = store.ImportPortableJson(json);
        if (!result.Success)
        {
            return Task.FromResult(ToolOutcome.Fail(result.Error ?? "导入记忆失败。"));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            added = result.Added,
            duplicate = result.Duplicate,
            invalid = result.Invalid,
            skipped_full = result.SkippedFull,
            count = result.Count,
            note = "已合并导入，不会删除原有记忆。"
        })));
    }

    private static string UniqueExportPath(string folder)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var path = Path.Combine(folder, $"aiisland-memory-{stamp}.json");
        var suffix = 1;
        while (File.Exists(path))
        {
            path = Path.Combine(folder, $"aiisland-memory-{stamp}-{suffix++}.json");
        }

        return path;
    }
}
