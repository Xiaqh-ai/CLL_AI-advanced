namespace AIIsland.Agent.Agent;

/// <summary>
/// 插件向模型暴露的全部 ClassIsland 能力。
/// 工具的定义按子系统拆到各 partial 文件中，本文件只负责组装与查询。
/// </summary>
public sealed partial class ToolCatalog
{
    private readonly List<AgentTool> _tools;

    public ToolCatalog()
    {
        _tools = BuildTools();
    }

    public IReadOnlyList<AgentTool> Tools => _tools;

    public AgentTool Find(string name)
    {
        return _tools.FirstOrDefault(tool =>
            string.Equals(tool.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>生成给模型看的工具清单。</summary>
    public string DescribeForPrompt()
    {
        return string.Join(
            Environment.NewLine,
            _tools.Select(tool =>
                $"- {tool.Name}（{(tool.IsWriteOperation ? "会改变状态" : "只读")}）：{tool.Description} 参数示例：{tool.ArgumentsExample}"));
    }

    private List<AgentTool> BuildTools()
    {
        var tools = new List<AgentTool>();

        AddCoreTools(tools);
        AddLessonTools(tools);
        AddProfileTools(tools);
        AddActionTools(tools);
        AddTimetableEditTools(tools);
        AddReminderTools(tools);
        AddSettingsTools(tools);
        AddMemoryTools(tools);
        AddFileTools(tools);
        AddScheduleTools(tools);
        AddConfigTools(tools);
        AddProfileAdminTools(tools);
        AddAutomationTools(tools);
        AddBlockTools(tools);
        AddCaslTools(tools);
        AddRuleTools(tools);

        return tools;
    }

    /// <summary>基础信息工具。</summary>
    private static void AddCoreTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "get_current_time",
            "读取 ClassIsland 精确时钟的当前日期、时间和星期。",
            "{}",
            false,
            GetCurrentTimeAsync));

        tools.Add(new AgentTool(
            "get_date_info",
            "读取某一天的日期信息（星期、是否周末、距今天数），用于判断节日与调休。",
            "{\"date\":\"2026-12-24\"}",
            false,
            GetDateInfoAsync));
    }
}
