using AIIsland.Agent.Agent;
using AIIsland.Agent.Ai;
using AIIsland.Agent.Automation;
using AIIsland.Agent.Infrastructure;
using AIIsland.Agent.Services;
using AIIsland.Agent.Views;
using ClassIsland.Core.Abstractions;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Extensions.Registry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AIIsland.Agent;

/// <summary>插件入口。</summary>
[PluginEntrance]
public class Plugin : PluginBase
{
    public static Plugin Instance { get; private set; }

    public AgentSettingsStore SettingsStore { get; private set; }

    public PluginPaths Paths { get; private set; }

    public override void Initialize(HostBuilderContext context, IServiceCollection services)
    {
        Instance = this;

        var configFolder = string.IsNullOrWhiteSpace(PluginConfigFolder)
            ? Path.Combine(AppContext.BaseDirectory, "AIIsland.Agent")
            : PluginConfigFolder;

        Paths = new PluginPaths(configFolder);
        SettingsStore = new AgentSettingsStore(configFolder);

        services.AddSingleton(Paths);
        services.AddSingleton(SettingsStore);
        services.AddSingleton<SystemPromptProvider>();
        services.AddSingleton<DirectApiClient>();

        // 对话上下文：跨请求保留 user/assistant 历史，持久化在 conversation.json。
        var conversationStore = new ConversationStore(Paths);
        services.AddSingleton(conversationStore);

        // 长期记忆：用户说过的话、班级约定，持久化在 memory.json。
        var memoryStore = new MemoryStore(Paths);
        services.AddSingleton(memoryStore);
        AgentContextSources.MemorySection = () => memoryStore.BuildPromptSection();

        // 定时任务：到点后自动跑一段指令，结果用原生提醒展示。
        var scheduleStore = new ScheduleStore(Paths);
        services.AddSingleton(scheduleStore);
        services.AddHostedService<SchedulerService>();
        AgentContextSources.ScheduleSummary = () => SummarizeSchedules(scheduleStore);

        // 桌面快捷方式入口：classisland://plugins/aiagent/compact → 独立精简聊天窗口。
        services.AddHostedService<CompactChatActivationService>();

        // 智能助理核心：负责协议解析与工具调用循环。
        services.AddSingleton<ToolCatalog>();
        services.AddSingleton<AgentService>();

        // 让 AI 的提醒走 ClassIsland 原生提醒系统（遮罩 / 浮层 / 语音 / 音效）。
        services.AddNotificationProvider<AgentNotificationProvider>();

        // 设置窗口中的两个菜单项：聊天页面、组件设置页面。
        services.AddSettingsPage<AgentChatPage>();
        services.AddSettingsPage<AgentSettingsPage>();

        // 作为 ClassIsland 自动化行动注册：事件触发器可以直接运行 CASL 脚本。
        services.AddAction<CaslRunAction>();

        // AI 判断：可为 CASL 提供布尔判断，也可作为真正的 ClassIsland 触发器与其他行动联动。
        services.AddSingleton<AiJudgeService>();
        services.AddTrigger<AiDecisionTrigger, AiDecisionTriggerSettingsControl>();
        services.AddAction<AiJudgeAction, AiJudgeActionSettingsControl>();
    }

    private static string SummarizeSchedules(ScheduleStore store)
    {
        try
        {
            var enabled = store.Items
                .Where(job => job.Enabled)
                .OrderBy(job => job.When, StringComparer.Ordinal)
                .Select(job => $"{job.Name}（{job.Spec?.Describe() ?? job.When}）")
                .ToList();

            return enabled.Count == 0 ? "（暂无定时任务）" : string.Join("；", enabled);
        }
        catch
        {
            return "（无法读取定时任务）";
        }
    }
}
