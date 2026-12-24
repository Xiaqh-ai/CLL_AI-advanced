using AIIsland.Agent.Services;
using ClassIsland.Core.Abstractions.Automation;
using ClassIsland.Core.Attributes;

namespace AIIsland.Agent.Automation;

/// <summary>CASL 自动化任务（时间/事件触发器）在 ClassIsland 行动系统中的执行入口。</summary>
[ActionInfo(
    ActionId,
    "运行 AIIsland CASL 自动化",
    "\uE8BD",
    false,
    "")]
public sealed class CaslRunAction : ActionBase<CaslRunActionSettings>
{
    public const string ActionId = "aiisland.automation.casl";

    protected override async Task OnInvoke()
    {
        await base.OnInvoke();

        var source = Settings?.Source;
        if (string.IsNullOrWhiteSpace(source))
        {
            return;
        }

        // 全局禁用 CASL 时，事件/定时器触发的工作流行动静默跳过；任务与开关状态保留。
        if (!CaslFeatureState.IsEnabled)
        {
            return;
        }

        var title = string.IsNullOrWhiteSpace(Settings?.Name)
            ? ActionSet?.Name ?? "CASL 自动化"
            : Settings.Name;
        var result = await CaslInterpreter.RunAsync(source, InterruptCancellationToken);
        if (result.Success)
        {
            return;
        }

        var error = result.Error ?? "未知错误";
        if (error.Length > 500)
        {
            error = error[..500] + "…";
        }

        AgentNotificationProvider.Instance?.Show(
            "自动化脚本执行失败",
            $"{title}：{error}",
            false);
        throw new InvalidOperationException($"{title} 执行失败：{result.Error}");
    }
}

/// <summary>CASL 自动化任务的行动设置。</summary>
public sealed class CaslRunActionSettings
{
    public string Name { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;
}
