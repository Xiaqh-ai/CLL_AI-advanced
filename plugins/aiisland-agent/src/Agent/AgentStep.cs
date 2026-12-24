using System.Text.Json;

namespace AIIsland.Agent.Agent;

/// <summary>模型请求执行的一个动作。</summary>
public sealed class AgentAction
{
    public AgentAction(string tool, JsonElement args, string argsRaw, string argumentError = null)
    {
        Tool = tool;
        Args = args;
        ArgsRaw = argsRaw;
        ArgumentError = argumentError;
    }

    public string Tool { get; }

    public JsonElement Args { get; }

    public string ArgsRaw { get; }

    /// <summary>参数结构不合法时的中文说明；非空表示这个动作不能执行，但不影响同轮其它动作。</summary>
    public string ArgumentError { get; }
}

/// <summary>解析失败的类别，决定插件是兜底回答、提示重试还是回传格式错误。</summary>
public enum AgentParseFailure
{
    None = 0,

    /// <summary>模型输出为空。</summary>
    Empty,

    /// <summary>输出完全是自然语言，不含 JSON。</summary>
    NoJson,

    /// <summary>含 JSON 但语法错误（括号不配对、尾随逗号等）。</summary>
    Syntax,

    /// <summary>JSON 合法但结构不符合协议（缺字段、actions 非法等）。</summary>
    Structure
}

/// <summary>
/// 模型一轮输出的解析结果。
/// 协议见 prompts/system-prompt.md：每一轮只输出一个 JSON 对象，
/// 可包含 thought / actions / reply / ask。
/// </summary>
public sealed class AgentStep
{
    public string Thought { get; private init; }

    public IReadOnlyList<AgentAction> Actions { get; private init; } = Array.Empty<AgentAction>();

    public string Reply { get; private init; }

    public string Ask { get; private init; }

    /// <summary>本轮是否给出了面向用户的最终文本（reply 或 ask）。</summary>
    public bool HasReply => !string.IsNullOrWhiteSpace(Reply) || !string.IsNullOrWhiteSpace(Ask);

    /// <summary>reply 与 ask 同时出现时按协议以 ask 为准。</summary>
    public string Text => !string.IsNullOrWhiteSpace(Ask) ? Ask : Reply;

    public static AgentStep Create(
        string thought,
        IReadOnlyList<AgentAction> actions,
        string reply,
        string ask) => new()
    {
        Thought = thought,
        Actions = actions ?? Array.Empty<AgentAction>(),
        Reply = reply,
        Ask = ask
    };
}

/// <summary>
/// 解析模型输出。容错处理 Markdown 代码块、JSON 前后的多余文字，
/// 并兼容旧版的单个 {"tool":...,"arguments":...} 写法。
/// 结构校验是整轮原子的：actions 里任何一个动作缺少 tool 或不是对象，整轮都判为协议错误。
/// </summary>
public static class AgentStepParser
{
    public static bool TryParse(string raw, out AgentStep step, out string error, out AgentParseFailure failure)
    {
        step = null;
        error = null;
        failure = AgentParseFailure.None;

        var text = StripCodeFence(raw ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            failure = AgentParseFailure.Empty;
            error = "模型没有返回内容";
            return false;
        }

        var start = text.IndexOf('{');
        if (start < 0)
        {
            failure = AgentParseFailure.NoJson;
            error = "回复中没有 JSON 对象";
            return false;
        }

        var end = FindMatchingBrace(text, start);
        if (end < 0)
        {
            failure = AgentParseFailure.Syntax;
            error = "JSON 对象不完整";
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text.Substring(start, end - start + 1));
        }
        catch (JsonException ex)
        {
            failure = AgentParseFailure.Syntax;
            error = "JSON 解析失败：" + ex.Message;
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                failure = AgentParseFailure.Structure;
                error = "JSON 顶层必须是对象";
                return false;
            }

            // thought / reply / ask 必须是字符串，非字符串按“未提供”处理（协议 §5.3 第 2、6 条）。
            var thought = GetString(root, "thought");
            var reply = GetString(root, "reply");
            var ask = GetString(root, "ask");

            if (!TryReadActions(root, out var actions, out var actionError))
            {
                failure = AgentParseFailure.Structure;
                error = actionError;
                return false;
            }

            if (actions.Count == 0 && string.IsNullOrWhiteSpace(reply) && string.IsNullOrWhiteSpace(ask))
            {
                failure = AgentParseFailure.Structure;
                error = "JSON 中既没有 actions，也没有 reply 或 ask";
                return false;
            }

            step = AgentStep.Create(thought, actions, reply, ask);
            return true;
        }
    }

    /// <summary>
    /// 读取 actions。非对象或缺少 tool 的动作会让整轮解析失败；
    /// args 不是对象只让该动作带参数错误（不阻断其余动作）。
    /// </summary>
    private static bool TryReadActions(JsonElement root, out List<AgentAction> actions, out string error)
    {
        actions = new List<AgentAction>();
        error = null;

        if (root.TryGetProperty("actions", out var actionsElement))
        {
            if (actionsElement.ValueKind != JsonValueKind.Array)
            {
                error = "actions 必须是数组";
                return false;
            }

            var index = 0;
            foreach (var item in actionsElement.EnumerateArray())
            {
                index++;
                if (item.ValueKind != JsonValueKind.Object)
                {
                    error = $"第 {index} 个动作不是 JSON 对象";
                    return false;
                }

                var tool = GetString(item, "tool") ?? GetString(item, "name");
                if (string.IsNullOrWhiteSpace(tool))
                {
                    error = $"第 {index} 个动作缺少 tool";
                    return false;
                }

                actions.Add(BuildAction(tool, item));
            }

            return true;
        }

        // 兼容旧协议：顶层直接给出单个工具调用。
        var legacyTool = GetString(root, "tool") ?? GetString(root, "name");
        if (!string.IsNullOrWhiteSpace(legacyTool) && !root.TryGetProperty("reply", out _))
        {
            actions.Add(BuildAction(legacyTool, root));
        }

        return true;
    }

    private static AgentAction BuildAction(string tool, JsonElement container)
    {
        var args = default(JsonElement);
        var argsRaw = "{}";

        if (!container.TryGetProperty("args", out var argsElement) &&
            !container.TryGetProperty("arguments", out argsElement))
        {
            return new AgentAction(tool.Trim(), args, argsRaw);
        }

        switch (argsElement.ValueKind)
        {
            case JsonValueKind.Object:
                args = argsElement.Clone();
                return new AgentAction(tool.Trim(), args, argsElement.GetRawText());
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return new AgentAction(tool.Trim(), args, argsRaw);
            default:
                argsRaw = argsElement.GetRawText();
                return new AgentAction(tool.Trim(), args, argsRaw, "args 必须是 JSON 对象");
        }
    }

    /// <summary>只接受 JSON 字符串，其它类型视为未提供。</summary>
    private static string GetString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return element.GetString();
    }

    private static string StripCodeFence(string text)
    {
        var fence = text.IndexOf("```", StringComparison.Ordinal);
        if (fence < 0)
        {
            return text;
        }

        var contentStart = text.IndexOf('\n', fence);
        if (contentStart < 0)
        {
            return text;
        }

        var fenceEnd = text.LastIndexOf("```", StringComparison.Ordinal);
        if (fenceEnd <= contentStart)
        {
            return text.Substring(contentStart + 1);
        }

        return text.Substring(contentStart + 1, fenceEnd - contentStart - 1);
    }

    private static int FindMatchingBrace(string text, int start)
    {
        var depth = 0;
        var inString = false;
        var escaped = false;

        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (c == '"')
            {
                inString = true;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }
}
