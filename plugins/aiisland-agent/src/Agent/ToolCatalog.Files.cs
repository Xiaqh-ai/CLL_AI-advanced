using System.Text;
using System.Text.Json;
using System.Reflection;
using AIIsland.Agent.Infrastructure;

namespace AIIsland.Agent.Agent;

/// <summary>
/// 通用文件与日志工具：让模型记录日志、读写文本、查看目录、复制/移动/删除文件。
/// 相对路径默认基于 AIIsland Agent 插件配置目录下的 workspace（可查看实际路径）；
/// 绝对路径按用户明确给出的路径处理。
/// 覆盖已有文件、删除、移动等破坏性操作需要 confirm:true，且受保护的系统目录会被拒绝。
/// </summary>
public sealed partial class ToolCatalog
{
    private const int MaxReadFileBytes = 5 * 1024 * 1024;
    private const int MaxReadLines = 1000;
    private const int MaxReadChars = 24000;
    private const int MaxWriteChars = 500000;
    private const int MaxListEntries = 1000;
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly string[] LogLevels = { "INFO", "WARNING", "ERROR", "SUCCESS" };

    private static void AddFileTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "write_log",
            "向日志文件追加一条带本地时间戳的记录，用于记录事件、AI 判断结果、课堂提醒、排障过程等。默认写入工作区的 logs\\agent-YYYYMMDD.log（工作区默认在 AIIsland Agent 插件配置目录下，可先调 file_list 不传 path 查看实际路径）；可用 file 指定日志文件名或路径（相对=相对工作区；绝对=按该路径）。level 可选 INFO/WARNING/ERROR/SUCCESS，默认 INFO。只会追加，不会覆盖已有日志。",
            "{\"message\":\"检测到值日生未到位\",\"level\":\"WARNING\"}",
            true,
            WriteLogAsync));

        tools.Add(new AgentTool(
            "file_read",
            "读取文本文件（UTF-8；自动识别 UTF-16/UTF-8 BOM）。path 可为绝对路径，或相对工作区（AIIsland Agent 插件配置目录下的 workspace）的路径。可选 offset：起始行（1 开始，默认 1）；limit：最多返回多少行（默认 200，最大 1000）。单文件超过 5MB 拒绝，返回内容最多约 24000 字符。用于查看日志、配置、文本资料等。",
            "{\"path\":\"logs\\\\agent-20261225.log\",\"offset\":1,\"limit\":100}",
            false,
            FileReadAsync));

        tools.Add(new AgentTool(
            "file_write",
            "创建或写入文本文件（UTF-8 无 BOM）。path 可为绝对路径或相对工作区的路径；mode=overwrite（默认，覆盖）或 append（追加）。自动创建父目录。**覆盖已存在的文件必须传 confirm:true**（先向用户确认）；新建文件或追加不需要。最多写入 500000 字符；不适合二进制文件（复制/移动二进制请用 file_copy / file_move）。",
            "{\"path\":\"notes\\\\today.md\",\"content\":\"# 今日记录\\n...\",\"mode\":\"overwrite\"}",
            true,
            FileWriteAsync));

        tools.Add(new AgentTool(
            "file_list",
            "列出目录内容（文件/文件夹、大小、修改时间）。path 省略时列出工作区（AIIsland Agent 插件配置目录下的 workspace，返回的 path 即实际路径）；亦支持绝对路径。pattern 默认 *，如 *.log；recursive 默认 false；limit 默认 200（最大 1000）。只读。",
            "{\"path\":\"logs\",\"pattern\":\"*.log\",\"limit\":50}",
            false,
            FileListAsync));

        tools.Add(new AgentTool(
            "file_delete",
            "删除一个普通文件（不删除文件夹）。**必须传 confirm:true**（先用 file_read/file_list 确认目标，并向用户确认后果）；Windows、Program Files、System32 等受保护目录拒绝。删除不可恢复，请谨慎。",
            "{\"path\":\"notes\\\\old.md\",\"confirm\":true}",
            true,
            FileDeleteAsync));

        tools.Add(new AgentTool(
            "file_move",
            "移动或重命名文件/文件夹（source → destination）。支持绝对路径或工作区相对路径；会自动创建目标父目录。**必须传 confirm:true**；目标已存在时（仅文件）还需 overwrite:true。不支持把文件夹移动到它自己的子目录；复制请用 file_copy。",
            "{\"source\":\"notes\\\\a.md\",\"destination\":\"archive\\\\a.md\",\"confirm\":true}",
            true,
            FileMoveAsync));

        tools.Add(new AgentTool(
            "file_copy",
            "复制文件或文件夹（source → destination）；支持绝对路径或工作区相对路径，自动创建目标父目录。目标文件已存在时必须传 overwrite:true 且 confirm:true；目标文件夹已存在时拒绝（不合并）。不传 overwrite 时遇到已存在目标会失败。",
            "{\"source\":\"logs\\\\a.log\",\"destination\":\"backup\\\\a.log\"}",
            true,
            FileCopyAsync));
    }

    private static string GetWorkspaceRoot()
    {
        var custom = Environment.GetEnvironmentVariable("AIISLAND_AGENT_WORKSPACE");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            try
            {
                return Path.GetFullPath(Environment.ExpandEnvironmentVariables(custom.Trim()));
            }
            catch
            {
                // Fall through to the default workspace if the override is invalid.
            }
        }

        try
        {
            // Resolve the plugin's config folder without a compile-time dependency on Plugin.cs
            // (keeps the tool handlers testable in isolation).
            var pluginType = Type.GetType("AIIsland.Agent.Plugin, AIIsland.Agent");
            var instance = pluginType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var paths = pluginType?.GetProperty("Paths", BindingFlags.Public | BindingFlags.Instance)?.GetValue(instance);
            var configFolder = paths?.GetType().GetProperty("ConfigFolder")?.GetValue(paths) as string;
            if (!string.IsNullOrWhiteSpace(configFolder))
            {
                return Path.Combine(configFolder, "workspace");
            }
        }
        catch
        {
            // Fall through to LocalAppData / user profile.
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
        {
            return Path.Combine(local, "AIIsland Agent", "workspace");
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AIIsland Agent", "workspace");
    }

    private static bool TryResolvePath(string raw, out string fullPath, out string error)
    {
        fullPath = string.Empty;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "缺少参数 path（文件或目录路径）";
            return false;
        }

        try
        {
            var text = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (text == "~")
            {
                text = profile;
            }
            else if (text.StartsWith("~/", StringComparison.Ordinal) || text.StartsWith("~\\", StringComparison.Ordinal))
            {
                text = Path.Combine(profile, text.Substring(2));
            }

            fullPath = Path.IsPathFullyQualified(text)
                ? Path.GetFullPath(text)
                : Path.GetFullPath(Path.Combine(GetWorkspaceRoot(), text));
            return true;
        }
        catch (Exception ex)
        {
            error = $"路径无效：{ex.Message}";
            return false;
        }
    }

    private static bool IsProtectedPath(string fullPath)
    {
        try
        {
            var trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var root = (Path.GetPathRoot(fullPath) ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (trimmed.Length == 0 || string.Equals(trimmed, root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var protectedRoots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.System)
            };
            foreach (var candidate in protectedRoots)
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                var p = candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(trimmed, p, StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith(p + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
            return true;
        }

        return false;
    }

    private static int GetIntArg(JsonElement args, string name, int fallback)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out var parsed)) return parsed;
        return fallback;
    }

    private static bool HasArg(JsonElement args, string name)
    {
        return args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out _);
    }

    private static Task<ToolOutcome> WriteLogAsync(JsonElement args, CancellationToken cancellationToken)
    {
        return Task.FromResult(WriteLogCore(args));
    }

    private static ToolOutcome WriteLogCore(JsonElement args)
    {
        var message = JsonUtil.GetString(args, "message");
        if (string.IsNullOrWhiteSpace(message))
        {
            return ToolOutcome.Fail("失败：缺少参数 message（要写入日志的内容）");
        }
        if (message.Length > 20000)
        {
            return ToolOutcome.Fail("失败：message 过长（最多 20000 字符）");
        }

        var level = (JsonUtil.GetString(args, "level", "INFO") ?? "INFO").Trim().ToUpperInvariant();
        if (!LogLevels.Contains(level))
        {
            level = "INFO";
        }

        var fileArg = JsonUtil.GetString(args, "file");
        string fullPath;
        if (string.IsNullOrWhiteSpace(fileArg))
        {
            fullPath = Path.Combine(GetWorkspaceRoot(), "logs", $"agent-{DateTime.Now:yyyyMMdd}.log");
        }
        else if (!TryResolvePath(fileArg, out fullPath, out var error))
        {
            return ToolOutcome.Fail("失败：" + error);
        }

        if (IsProtectedPath(fullPath))
        {
            return ToolOutcome.Fail("失败：拒绝写入受保护的系统目录或磁盘根目录");
        }
        if (Directory.Exists(fullPath))
        {
            return ToolOutcome.Fail("失败：目标路径是一个目录，不能当日志文件写入：" + fullPath);
        }

        try
        {
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            var normalized = message.Replace("\r\n", "\n").Replace('\r', '\n');
            var line = $"[{stamp}] [{level}] {normalized}{Environment.NewLine}";
            File.AppendAllText(fullPath, line, Utf8NoBom);
            return ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                path = fullPath,
                timestamp = stamp,
                level,
                bytes = Utf8NoBom.GetByteCount(line),
                message = "日志已追加"
            }));
        }
        catch (Exception ex)
        {
            return ToolOutcome.Fail("失败：写日志出错：" + ex.Message);
        }
    }

    private static Task<ToolOutcome> FileReadAsync(JsonElement args, CancellationToken cancellationToken)
    {
        return Task.FromResult(FileReadCore(args));
    }

    private static ToolOutcome FileReadCore(JsonElement args)
    {
        if (!TryResolvePath(JsonUtil.GetString(args, "path"), out var fullPath, out var error))
        {
            return ToolOutcome.Fail("失败：" + error);
        }
        if (!File.Exists(fullPath))
        {
            return ToolOutcome.Fail(Directory.Exists(fullPath)
                ? "失败：目标是目录，请用 file_list 查看目录，而不是 file_read"
                : "失败：文件不存在：" + fullPath);
        }

        try
        {
            var info = new FileInfo(fullPath);
            if (info.Length > MaxReadFileBytes)
            {
                return ToolOutcome.Fail($"失败：文件过大（{info.Length} 字节，最多 {MaxReadFileBytes} 字节）；请用其他方式分段读取");
            }

            string text;
            using (var reader = new StreamReader(fullPath, Encoding.UTF8, true))
            {
                text = reader.ReadToEnd();
            }

            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            var lines = normalized.Split('\n');
            if (lines.Length > 0 && lines[^1].Length == 0 && normalized.EndsWith("\n", StringComparison.Ordinal))
            {
                lines = lines[..^1];
            }

            var offset = Math.Max(1, GetIntArg(args, "offset", 1));
            var limit = Math.Clamp(GetIntArg(args, "limit", 200), 1, MaxReadLines);
            var builder = new StringBuilder();
            var returned = 0;
            var truncated = false;
            for (var i = offset - 1; i < lines.Length && returned < limit; i++)
            {
                var numbered = (i + 1) + ": " + lines[i];
                var addition = (builder.Length > 0 ? "\n" : string.Empty) + numbered;
                if (builder.Length + addition.Length > MaxReadChars)
                {
                    truncated = true;
                    break;
                }
                builder.Append(addition);
                returned++;
            }
            if (offset - 1 + returned < lines.Length) truncated = true;

            return ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                path = fullPath,
                total_lines = lines.Length,
                offset,
                returned_lines = returned,
                truncated,
                content = builder.ToString()
            }));
        }
        catch (Exception ex)
        {
            return ToolOutcome.Fail("失败：读取文件出错：" + ex.Message);
        }
    }

    private static Task<ToolOutcome> FileWriteAsync(JsonElement args, CancellationToken cancellationToken)
    {
        return Task.FromResult(FileWriteCore(args));
    }

    private static ToolOutcome FileWriteCore(JsonElement args)
    {
        if (!TryResolvePath(JsonUtil.GetString(args, "path"), out var fullPath, out var error))
        {
            return ToolOutcome.Fail("失败：" + error);
        }
        if (!HasArg(args, "content"))
        {
            return ToolOutcome.Fail("失败：缺少参数 content（要写入的文本；空文件请传 \"\"）");
        }
        var content = JsonUtil.GetString(args, "content", "") ?? string.Empty;
        if (content.Length > MaxWriteChars)
        {
            return ToolOutcome.Fail($"失败：content 过长（{content.Length} 字符，最多 {MaxWriteChars}）");
        }
        if (IsProtectedPath(fullPath))
        {
            return ToolOutcome.Fail("失败：拒绝写入受保护的系统目录或磁盘根目录");
        }
        if (Directory.Exists(fullPath))
        {
            return ToolOutcome.Fail("失败：目标路径是一个目录，不能当文件写入：" + fullPath);
        }

        var mode = (JsonUtil.GetString(args, "mode", "overwrite") ?? "overwrite").Trim().ToLowerInvariant();
        if (mode != "overwrite" && mode != "append")
        {
            return ToolOutcome.Fail("失败：mode 只能是 overwrite 或 append");
        }
        var confirm = JsonUtil.GetBool(args, "confirm");
        var existed = File.Exists(fullPath);
        if (mode == "overwrite" && existed && !confirm)
        {
            return ToolOutcome.Fail("失败：目标文件已存在；覆盖会丢失原内容，必须先向用户确认并传 confirm:true（或用 mode=append）");
        }

        try
        {
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            if (mode == "append")
            {
                File.AppendAllText(fullPath, content, Utf8NoBom);
            }
            else
            {
                var tempPath = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllText(tempPath, content, Utf8NoBom);
                    File.Move(tempPath, fullPath, true);
                }
                finally
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
            }
            return ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                path = fullPath,
                mode,
                bytes = Utf8NoBom.GetByteCount(content),
                existed,
                message = mode == "append" ? "已追加写入" : "已写入"
            }));
        }
        catch (Exception ex)
        {
            return ToolOutcome.Fail("失败：写入文件出错：" + ex.Message);
        }
    }

    private static Task<ToolOutcome> FileListAsync(JsonElement args, CancellationToken cancellationToken)
    {
        return Task.FromResult(FileListCore(args));
    }

    private static ToolOutcome FileListCore(JsonElement args)
    {
        var raw = JsonUtil.GetString(args, "path");
        string fullPath;
        if (string.IsNullOrWhiteSpace(raw))
        {
            fullPath = GetWorkspaceRoot();
            try
            {
                Directory.CreateDirectory(fullPath);
            }
            catch (Exception ex)
            {
                return ToolOutcome.Fail("失败：无法创建/访问默认工作区：" + ex.Message);
            }
        }
        else if (!TryResolvePath(raw, out fullPath, out var error))
        {
            return ToolOutcome.Fail("失败：" + error);
        }
        if (!Directory.Exists(fullPath))
        {
            return ToolOutcome.Fail(File.Exists(fullPath)
                ? "失败：目标是文件，请用 file_read 读取文件"
                : "失败：目录不存在：" + fullPath);
        }

        var pattern = (JsonUtil.GetString(args, "pattern", "*") ?? "*").Trim();
        if (string.IsNullOrWhiteSpace(pattern)) pattern = "*";
        var recursive = JsonUtil.GetBool(args, "recursive");
        var limit = Math.Clamp(GetIntArg(args, "limit", 200), 1, MaxListEntries);

        try
        {
            var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            var entries = new List<(string Rel, string Type, long? Size, DateTime Modified)>();
            foreach (var item in Directory.EnumerateFileSystemEntries(fullPath, pattern, option))
            {
                try
                {
                    var isDir = Directory.Exists(item);
                    var modified = isDir ? Directory.GetLastWriteTime(item) : File.GetLastWriteTime(item);
                    entries.Add((Path.GetRelativePath(fullPath, item), isDir ? "dir" : "file",
                        isDir ? null : new FileInfo(item).Length, modified));
                }
                catch
                {
                    // Skip entries that disappear or cannot be read during enumeration.
                }
            }
            var truncated = entries.Count > limit;
            var ordered = entries.OrderBy(e => e.Type == "dir" ? 0 : 1).ThenBy(e => e.Rel, StringComparer.OrdinalIgnoreCase).Take(limit).Select(e => new
            {
                name = e.Rel,
                type = e.Type,
                size = e.Size,
                modified = e.Modified.ToString("yyyy-MM-dd HH:mm:ss")
            }).ToList();

            return ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                path = fullPath,
                count = ordered.Count,
                truncated,
                entries = ordered
            }));
        }
        catch (Exception ex)
        {
            return ToolOutcome.Fail("失败：列出目录出错：" + ex.Message);
        }
    }

    private static Task<ToolOutcome> FileDeleteAsync(JsonElement args, CancellationToken cancellationToken)
    {
        return Task.FromResult(FileDeleteCore(args));
    }

    private static ToolOutcome FileDeleteCore(JsonElement args)
    {
        if (!JsonUtil.GetBool(args, "confirm"))
        {
            return ToolOutcome.Fail("失败：删除文件必须传 confirm:true；请先确认目标与后果，再重试");
        }
        if (!TryResolvePath(JsonUtil.GetString(args, "path"), out var fullPath, out var error))
        {
            return ToolOutcome.Fail("失败：" + error);
        }
        if (IsProtectedPath(fullPath))
        {
            return ToolOutcome.Fail("失败：拒绝删除受保护的系统目录或磁盘根目录中的文件");
        }
        if (Directory.Exists(fullPath))
        {
            return ToolOutcome.Fail("失败：file_delete 只删除普通文件，不删除文件夹：" + fullPath);
        }
        if (!File.Exists(fullPath))
        {
            return ToolOutcome.Fail("失败：文件不存在：" + fullPath);
        }

        try
        {
            File.Delete(fullPath);
            return ToolOutcome.Ok(JsonUtil.Serialize(new { ok = true, deleted = fullPath, exists_after = File.Exists(fullPath) }));
        }
        catch (Exception ex)
        {
            return ToolOutcome.Fail("失败：删除文件出错：" + ex.Message);
        }
    }

    private static Task<ToolOutcome> FileMoveAsync(JsonElement args, CancellationToken cancellationToken)
    {
        return Task.FromResult(FileMoveCore(args));
    }

    private static ToolOutcome FileMoveCore(JsonElement args)
    {
        if (!JsonUtil.GetBool(args, "confirm"))
        {
            return ToolOutcome.Fail("失败：移动/重命名文件必须传 confirm:true；请先确认源路径、目标路径与后果");
        }
        if (!TryResolvePath(JsonUtil.GetString(args, "source"), out var source, out var error))
        {
            return ToolOutcome.Fail("失败：source " + error);
        }
        if (!TryResolvePath(JsonUtil.GetString(args, "destination"), out var destination, out error))
        {
            return ToolOutcome.Fail("失败：destination " + error);
        }
        if (IsProtectedPath(source) || IsProtectedPath(destination))
        {
            return ToolOutcome.Fail("失败：拒绝移动受保护的系统目录或磁盘根目录中的内容");
        }
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
        {
            return ToolOutcome.Fail("失败：source 和 destination 相同");
        }

        try
        {
            if (Directory.Exists(source))
            {
                if (Directory.Exists(destination)) return ToolOutcome.Fail("失败：目标目录已存在，拒绝合并/覆盖：" + destination);
                if (destination.StartsWith(source.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    return ToolOutcome.Fail("失败：不能把文件夹移动到它自己的子目录");
                }
                var dir = Path.GetDirectoryName(destination);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                Directory.Move(source, destination);
                return ToolOutcome.Ok(JsonUtil.Serialize(new { ok = true, source, destination, kind = "dir" }));
            }

            if (!File.Exists(source))
            {
                return ToolOutcome.Fail("失败：源文件/目录不存在：" + source);
            }
            var overwrite = JsonUtil.GetBool(args, "overwrite");
            var destExisted = File.Exists(destination);
            if (destExisted && !overwrite)
            {
                return ToolOutcome.Fail("失败：目标已存在；如需覆盖请传 overwrite:true（覆盖也需 confirm:true）");
            }
            if (Directory.Exists(destination))
            {
                return ToolOutcome.Fail("失败：目标路径是一个目录：" + destination);
            }
            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
            File.Move(source, destination, overwrite);
            return ToolOutcome.Ok(JsonUtil.Serialize(new { ok = true, source, destination, kind = "file", overwritten = destExisted && overwrite }));
        }
        catch (Exception ex)
        {
            return ToolOutcome.Fail("失败：移动文件出错：" + ex.Message);
        }
    }

    private static Task<ToolOutcome> FileCopyAsync(JsonElement args, CancellationToken cancellationToken)
    {
        return Task.FromResult(FileCopyCore(args));
    }

    private static ToolOutcome FileCopyCore(JsonElement args)
    {
        if (!TryResolvePath(JsonUtil.GetString(args, "source"), out var source, out var error))
        {
            return ToolOutcome.Fail("失败：source " + error);
        }
        if (!TryResolvePath(JsonUtil.GetString(args, "destination"), out var destination, out error))
        {
            return ToolOutcome.Fail("失败：destination " + error);
        }
        if (IsProtectedPath(source) || IsProtectedPath(destination))
        {
            return ToolOutcome.Fail("失败：拒绝复制受保护的系统目录或磁盘根目录中的内容");
        }
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
        {
            return ToolOutcome.Fail("失败：source 和 destination 相同");
        }

        try
        {
            if (Directory.Exists(source))
            {
                if (Directory.Exists(destination)) return ToolOutcome.Fail("失败：目标目录已存在，拒绝合并/覆盖：" + destination);
                if (destination.StartsWith(source.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    return ToolOutcome.Fail("失败：不能把文件夹复制到它自己的子目录");
                }
                var parentDir = Path.GetDirectoryName(destination);
                if (!string.IsNullOrWhiteSpace(parentDir)) Directory.CreateDirectory(parentDir);
                CopyDirectoryRecursive(source, destination);
                return ToolOutcome.Ok(JsonUtil.Serialize(new { ok = true, source, destination, kind = "dir" }));
            }

            if (!File.Exists(source))
            {
                return ToolOutcome.Fail("失败：源文件/目录不存在：" + source);
            }
            var overwrite = JsonUtil.GetBool(args, "overwrite");
            var exists = File.Exists(destination);
            if (exists && !overwrite)
            {
                return ToolOutcome.Fail("失败：目标文件已存在；如需覆盖请传 overwrite:true 且 confirm:true");
            }
            if (exists && overwrite && !JsonUtil.GetBool(args, "confirm"))
            {
                return ToolOutcome.Fail("失败：覆盖已有文件会丢失目标原内容，必须传 confirm:true（先向用户确认）");
            }
            if (Directory.Exists(destination))
            {
                return ToolOutcome.Fail("失败：目标路径是一个目录：" + destination);
            }
            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
            File.Copy(source, destination, overwrite);
            return ToolOutcome.Ok(JsonUtil.Serialize(new { ok = true, source, destination, kind = "file", overwritten = exists }));
        }
        catch (Exception ex)
        {
            return ToolOutcome.Fail("失败：复制文件出错：" + ex.Message);
        }
    }

    private static void CopyDirectoryRecursive(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), false);
        }
        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
            CopyDirectoryRecursive(dir, Path.Combine(destination, Path.GetFileName(dir)));
        }
    }
}
