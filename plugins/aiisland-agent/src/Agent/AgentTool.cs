using System.Text.Json;

namespace AIIsland.Agent.Agent;

/// <summary>一个可以被 AI 调用的 ClassIsland 能力。</summary>
public sealed class AgentTool
{
    public AgentTool(
        string name,
        string description,
        string argumentsExample,
        bool isWriteOperation,
        Func<JsonElement, CancellationToken, Task<ToolOutcome>> handler)
    {
        Name = name;
        Description = description;
        ArgumentsExample = argumentsExample;
        IsWriteOperation = isWriteOperation;
        Handler = handler;
    }

    /// <summary>工具名，AI 在 JSON 中使用。</summary>
    public string Name { get; }

    /// <summary>给 AI 看的中文说明。</summary>
    public string Description { get; }

    /// <summary>参数示例 JSON。</summary>
    public string ArgumentsExample { get; }

    /// <summary>是否会改变 ClassIsland 的状态（仅用于提示模型与界面展示，不再限制执行）。</summary>
    public bool IsWriteOperation { get; }

    public Func<JsonElement, CancellationToken, Task<ToolOutcome>> Handler { get; }
}

/// <summary>工具执行结果。</summary>
public sealed class ToolOutcome
{
    private ToolOutcome(bool success, string observation)
    {
        Success = success;
        Observation = observation;
    }

    public bool Success { get; }

    /// <summary>回传给模型的观察结果（JSON 或中文说明）。</summary>
    public string Observation { get; }

    public static ToolOutcome Ok(string observation) => new(true, observation);

    public static ToolOutcome Fail(string message) => new(false, message);
}
