using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using AIIsland.Agent.Infrastructure;
using AIIsland.Agent.Services;
using AIIsland.Agent.Automation;
using ClassIsland.Core.Abstractions.Automation;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Models.Automation;
using ClassIsland.Shared.Models.Automation;

namespace AIIsland.Agent.Agent;

/// <summary>
/// SuperAutoIsland 自动化项目与定时/事件任务工具（Agent 调度器 / ClassIsland cron 与事件触发器）。
/// </summary>
public sealed partial class ToolCatalog
{
    private const string CronTriggerId = "classisland.cron";

    private static readonly JsonSerializerOptions TriggerSettingsJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new JsonStringEnumConverter() }
    };

    private static void AddAutomationTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "sai_list_projects",
            "列出 SuperAutoIsland 里已有的项目（id、名称、类型、是否可调度）。创建或定时运行 SuperAutoIsland 项目前先用它确认项目 id。" +
            "如果返回 SuperAutoIsland 未加载，直接告诉用户需要先安装/启用 SuperAutoIsland，不要编造结果。",
            "{}",
            false,
            ListSaiProjectsAsync));

        tools.Add(new AgentTool(
            "sai_create_javascript_project",
            "在 SuperAutoIsland 里创建由 JavaScript 驱动的行动项目。code 只写函数体，可使用 await callAction(\"行动id\", {...})、" +
            "getRuleState、getData、console/logger；不要自己再包 async IIFE。写之前先用 sai_list_blocks / sai_describe_block 查类别、规则、行动、数据 id 和字段。" +
            "新版 SuperAutoIsland 会创建 JavaScript 行动项目；旧版 0.1.x 没有独立 JS 项目类型，会创建 Blockly 项目并把 JS 存进它的 .js（运行时按 JS 执行，不要在 Blockly 编辑器里再保存覆盖）。" +
            "本工具只保存代码，不验证运行效果。",
            "{\"name\":\"课前提醒\",\"code\":\"await callAction(\\\"classisland.showNotification\\\", { Mask: \\\"提醒\\\", Content: \\\"马上上课\\\" });\"}",
            true,
            CreateSaiProjectAsync));

        tools.Add(new AgentTool(
            "create_sai_automation_task",
            "创建一个由 SuperAutoIsland 项目驱动的定时或事件任务。when、cron、trigger_id 必须且只能提供一个：" +
            "仅当用户明确要求 SAI/Blockly/JS 项目时使用；普通自动化优先用 casl_create_task。" +
            "when 由 AIIsland Agent 调度器直接运行项目，支持 once 2026-12-20 08:00、daily 07:20、weekdays 07:20、weekly mon 16:30；" +
            "一次性任务必须用 when，日常重复也优先用 when，不依赖 ClassIsland 自动化总开关。" +
            "cron 交给 ClassIsland 自动化 cron 触发器，5 段（分 时 日 月 周，本地时间；周字段 0/7=周日、1=周一…6=周六），" +
            "例如每天 07:50 是 `50 7 * * *`，工作日 16:20 是 `20 16 * * 1-5`；适合复杂循环，需要自动化总开关开启。" +
            "trigger_id 创建 ClassIsland 自动化事件任务（如课间休息、上课、放学、间隔触发），trigger_settings 传对应设置对象；" +
            "必须先用 list_classisland_triggers 查 trigger_id 和字段，需要自动化总开关开启。" +
            "项目必须先用 sai_list_projects 查到 id，或先用 sai_create_javascript_project 创建。这些方式都不会立即执行；立即执行用 run_sai_project。",
            "{\"name\":\"课前提醒\",\"project_id\":\"<project-guid>\",\"when\":\"once 2026-12-20 08:00\"}",
            true,
            CreateSaiTaskAsync));

        tools.Add(new AgentTool(
            "list_classisland_triggers",
            "列出 ClassIsland / ExtraIsland 等插件注册的自动化触发器（id、名称、类别、settings 字段）。" +
            "要创建课间休息、上课、放学、启动、间隔触发等事件型 CASL 或 SAI 自动化任务时，先用它查 trigger_id 和 trigger_settings，再传给 casl_create_task 或 create_sai_automation_task。",
            "{}",
            false,
            ListClassislandTriggersAsync));

        tools.Add(new AgentTool(
            "run_sai_project",
            "立即运行一次指定的 SuperAutoIsland 项目（立即触发一次 Blockly / JavaScript 自动化），只执行一次，不创建循环任务。" +
            "用户说「立即触发 / 现在执行一次 / 马上跑 / 一次性」时用它；项目里的提醒、语音和其他行动会照常执行。" +
            "项目必须先用 sai_list_projects 确认 id，或先用 sai_create_javascript_project 创建。",
            "{\"project_id\":\"<project-guid>\"}",
            true,
            RunSaiProjectNowAsync));

        tools.Add(new AgentTool(
            "list_classisland_actions",
            "列出 ClassIsland 与各插件注册的自动化行动（id、名称、是否可恢复），可按关键字过滤。" +
            "这是注册行动全集。CASL 中用 action(id, settings)，SAI JavaScript 中用 callAction(id, settings)；写 SAI JavaScript 前还可用 sai_list_blocks 查 Blockly 类别和完整能力。" +
            "若装有 SystemTools，可用 query=SystemTools 查找音量、亮度、锁屏、截图、窗口等系统控制；字段以 describe_classisland_action 为准。",
            "{\"query\":\"提醒\"}",
            false,
            ListAutomationActionsAsync));

        tools.Add(new AgentTool(
            "describe_classisland_action",
            "查看一个自动化行动的设置字段（字段名、类型、默认值、枚举可选值/取值格式）。字段名是 CASL 的 action(id, settings) 或 SAI 的 callAction(id, settings) 的 settings 键；" +
            "枚举按 enumFormat 传数字或字符串。字段名必须完全一致。",
            "{\"id\":\"classisland.showNotification\"}",
            false,
            DescribeAutomationActionAsync));

        tools.Add(new AgentTool(
            "list_sai_automation_tasks",
            "列出由 SuperAutoIsland 项目驱动的全部定时任务：AIIsland Agent 调度器中的一次性/循环任务（engine=aiisland_agent），" +
            "以及 ClassIsland 自动化任务（engine=classisland_automation，含 cron 和课间/上课/间隔等事件触发器）。" +
            "返回任务 id、名称、规则/触发器、项目、启用状态和下次触发时间（如有）。CASL 任务请用 casl_list_tasks。",
            "{}",
            false,
            ListSaiTasksAsync));

        tools.Add(new AgentTool(
            "remove_sai_automation_task",
            "删除一个由 SuperAutoIsland 项目驱动的定时任务（使用 list_sai_automation_tasks 返回的任务 id）；" +
            "同时支持 AIIsland Agent 调度器任务和 ClassIsland 自动化任务。" +
            "只删除自动化工作流，不删除 SuperAutoIsland 项目本身。",
            "{\"id\":\"<task-guid>\"}",
            true,
            RemoveSaiTaskAsync));
    }

    private static Task<ToolOutcome> ListSaiProjectsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var result = SuperAutoIslandBridge.ListProjects();
        if (!result.Success)
        {
            return Task.FromResult(ToolOutcome.Fail(result.Error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            version = SuperAutoIslandBridge.GetVersion(),
            count = result.Projects.Count,
            projects = result.Projects.Select(project => new
            {
                id = project.Id.ToString("D"),
                name = project.Name,
                type = project.Type,
                runnable = project.Runnable,
                action_id = project.ActionId,
                note = project.Note
            }).ToList()
        })));
    }

    private static Task<ToolOutcome> CreateSaiProjectAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var name = JsonUtil.GetString(args, "name");
        var code = JsonUtil.GetString(args, "code");

        var result = SuperAutoIslandBridge.CreateJavaScriptProject(name, code);
        if (!result.Success)
        {
            return Task.FromResult(ToolOutcome.Fail(result.Error));
        }

        var project = result.Project;
        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            project_id = project.Id.ToString("D"),
            name = project.Name,
            type = project.Type,
            action_id = project.ActionId,
            note = project.Note + " 旧版 SAI 的 Blockly 项目用空工作区承载 JS：不要在 SAI 的 Blockly 编辑器里重新保存，否则 JS 会被生成的空代码覆盖。"
        })));
    }

    private static async Task<ToolOutcome> RunSaiProjectNowAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var projectIdText = JsonUtil.GetString(args, "project_id")?.Trim();
            if (!Guid.TryParse(projectIdText, out var projectId))
            {
                return ToolOutcome.Fail(
                    "缺少或非法的参数 project_id（先用 sai_list_projects 获取项目 id）。");
            }

            var projects = SuperAutoIslandBridge.ListProjects();
            if (!projects.Success)
            {
                return ToolOutcome.Fail(projects.Error);
            }

            var project = projects.Projects.FirstOrDefault(item => item.Id == projectId);
            if (project is null)
            {
                return ToolOutcome.Fail(
                    $"找不到 SuperAutoIsland 项目 {projectId:D}。请先用 sai_list_projects 确认项目 id。");
            }

            var result = await SuperAutoIslandRunner.RunProjectAsync(projectId, project.Name, cancellationToken);
            if (!result.Success)
            {
                return ToolOutcome.Fail("运行 SuperAutoIsland 项目失败：" + result.Error);
            }

            return ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                project_id = project.Id.ToString("D"),
                project_name = project.Name,
                project_type = project.Type,
                action_id = project.ActionId,
                note = "已立即运行一次 SuperAutoIsland 项目；没有创建定时任务。"
            }));
        }
        catch (OperationCanceledException)
        {
            return ToolOutcome.Fail("运行 SuperAutoIsland 项目超时或被取消。");
        }
        catch (Exception ex)
        {
            return ToolOutcome.Fail("运行 SuperAutoIsland 项目失败：" + ex.Message);
        }
    }

    private static Task<ToolOutcome> CreateSaiTaskAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var automation = ClassIslandBridge.Automation;
            var settings = ClassIslandBridge.Settings;

            var name = JsonUtil.GetString(args, "name")?.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 name（自动化任务名称）"));
            }

            if (name.Length > 80)
            {
                return Task.FromResult(ToolOutcome.Fail("自动化任务名称过长（最多 80 个字符）"));
            }

            var when = JsonUtil.GetString(args, "when")?.Trim();
            var cron = JsonUtil.GetString(args, "cron")?.Trim();
            var triggerId = JsonUtil.GetString(args, "trigger_id")?.Trim();
            var ruleCount = (string.IsNullOrWhiteSpace(when) ? 0 : 1) +
                            (string.IsNullOrWhiteSpace(cron) ? 0 : 1) +
                            (string.IsNullOrWhiteSpace(triggerId) ? 0 : 1);
            if (ruleCount > 1)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "when、cron、trigger_id 只能提供一个：一次性或每天/工作日/每周用 when，复杂循环用 cron，" +
                    "课间/上课等事件触发用 trigger_id。"));
            }

            if (ruleCount == 0)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "缺少触发规则：请提供 when（例如 `once 2026-12-20 08:00`、`daily 07:20`）、" +
                    "cron（5 段，例如工作日 16:20 是 `20 16 * * 1-5`），或 trigger_id（先用 list_classisland_triggers 查）。"));
            }

            var hasTriggerSettings = false;
            var triggerSettingsElement = default(JsonElement);
            if (args.ValueKind == JsonValueKind.Object &&
                args.TryGetProperty("trigger_settings", out var rawTriggerSettings) &&
                rawTriggerSettings.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                hasTriggerSettings = true;
                triggerSettingsElement = rawTriggerSettings;
            }
            if (hasTriggerSettings && string.IsNullOrWhiteSpace(triggerId))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "trigger_settings 只能和 trigger_id 一起使用。"));
            }

            var projectIdText = JsonUtil.GetString(args, "project_id")?.Trim();
            if (!Guid.TryParse(projectIdText, out var projectId))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "缺少或非法的参数 project_id（先用 sai_list_projects 获取项目 id，或先创建项目）"));
            }

            var projects = SuperAutoIslandBridge.ListProjects();
            if (!projects.Success)
            {
                return Task.FromResult(ToolOutcome.Fail(projects.Error));
            }

            var project = projects.Projects.FirstOrDefault(item => item.Id == projectId);
            if (project is null)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"找不到 SuperAutoIsland 项目 {projectId:D}。请先用 sai_list_projects 确认项目 id。"));
            }

            if (!project.Runnable || string.IsNullOrWhiteSpace(project.ActionId))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"SuperAutoIsland 项目「{project.Name}」类型为 {project.Type}，不能作为定时任务执行。{project.Note}"));
            }

            if (!ClassIsland.Core.Abstractions.Services.IActionService.ActionInfos.TryGetValue(
                    project.ActionId, out var actionInfo))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"当前 ClassIsland 未注册行动 {project.ActionId}（可能需要重启 ClassIsland，或 SuperAutoIsland 版本不匹配）。"));
            }

            if (!string.IsNullOrWhiteSpace(triggerId))
            {
                if (automation is null || settings is null)
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        "ClassIsland 自动化服务尚未就绪，无法创建事件型任务。"));
                }

                if (!settings.IsAutomationEnabled)
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        "ClassIsland 的自动化总开关未开启，创建后任务不会触发。请先在 ClassIsland 的自动化设置中开启总开关，或改用 when。"));
                }

                var eventTriggerInfo = ClassIsland.Core.Abstractions.Services.IAutomationService.RegisteredTriggers
                    .FirstOrDefault(item => string.Equals(item.Id, triggerId, StringComparison.OrdinalIgnoreCase));
                if (eventTriggerInfo is null)
                {
                    var available = string.Join("、",
                        ClassIsland.Core.Abstractions.Services.IAutomationService.RegisteredTriggers
                            .Select(item => item.Id)
                            .Where(id => !string.IsNullOrWhiteSpace(id)));
                    return Task.FromResult(ToolOutcome.Fail(
                        $"找不到自动化触发器「{triggerId}」。先用 list_classisland_triggers 查询。可用触发器：{available}"));
                }

                if (string.Equals(eventTriggerInfo.Id, CronTriggerId, StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        "cron 触发器请直接用 cron 参数（5 段表达式），不要用 trigger_id。"));
                }

                var triggerSettingsType = GetTriggerSettingsType(eventTriggerInfo);
                object triggerSettingsObject = null;
                if (triggerSettingsType is null)
                {
                    if (hasTriggerSettings)
                    {
                        return Task.FromResult(ToolOutcome.Fail(
                            $"触发器「{eventTriggerInfo.Id}」不需要 trigger_settings，请去掉该参数。"));
                    }
                }
                else
                {
                    if (hasTriggerSettings)
                    {
                        try
                        {
                            triggerSettingsObject = JsonSerializer.Deserialize(
                                triggerSettingsElement.GetRawText(),
                                triggerSettingsType,
                                TriggerSettingsJsonOptions);
                        }
                        catch (Exception ex)
                        {
                            return Task.FromResult(ToolOutcome.Fail(
                                $"trigger_settings 无法解析为 {triggerSettingsType.Name}：{ex.Message}"));
                        }

                        if (triggerSettingsObject is null)
                        {
                            return Task.FromResult(ToolOutcome.Fail("trigger_settings 解析结果为空。"));
                        }
                    }
                    else
                    {
                        triggerSettingsObject = Activator.CreateInstance(triggerSettingsType);
                        if (triggerSettingsObject is null)
                        {
                            return Task.FromResult(ToolOutcome.Fail(
                                $"无法构造触发器「{eventTriggerInfo.Id}」的设置。"));
                        }
                    }
                }

                var triggerStore = ResolveScheduleStore();
                if (triggerStore?.HasName(name) == true)
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        $"已存在同名定时任务「{name}」，请换个名称，或先删除旧任务。"));
                }

                var triggerBindingError = ValidateSaiActionBinding(project);
                if (triggerBindingError is not null)
                {
                    return Task.FromResult(ToolOutcome.Fail(triggerBindingError + " 任务未创建。"));
                }

                TaskCreateOutcome triggerOutcome;
                try
                {
                    triggerOutcome = UiThread.Invoke(() =>
                    {
                        if (automation.Workflows.Any(workflow =>
                                string.Equals(workflow.ActionSet?.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)))
                        {
                            return new TaskCreateOutcome(false, Guid.Empty, null,
                                $"当前自动化配置中已存在同名任务「{name}」，请换个名称，或先删除旧任务。");
                        }

                        var actionItem = new ActionItem
                        {
                            Id = actionInfo.Id,
                            IsRevertEnabled = false
                        };
                        if (ActionBase.GetInstance(actionItem) is null)
                        {
                            return new TaskCreateOutcome(false, Guid.Empty, null,
                                $"无法解析行动 {actionInfo.Id}，任务未创建。");
                        }

                        if (actionItem.Settings is null)
                        {
                            return new TaskCreateOutcome(false, Guid.Empty, null,
                                $"行动 {actionInfo.Id} 没有可用的设置对象，任务未创建。");
                        }

                        var projectGuidProperty = actionItem.Settings.GetType()
                            .GetProperty("ProjectGuid", BindingFlags.Public | BindingFlags.Instance);
                        if (projectGuidProperty is null || !projectGuidProperty.CanWrite)
                        {
                            return new TaskCreateOutcome(false, Guid.Empty, null,
                                $"行动 {actionInfo.Id} 的设置中找不到 ProjectGuid，任务未创建。");
                        }

                        projectGuidProperty.SetValue(actionItem.Settings, project.Id);

                        var workflow = new Workflow
                        {
                            IsConditionEnabled = false,
                            ActionSet = new ActionSet
                            {
                                Name = name,
                                IsEnabled = true,
                                IsRevertEnabled = false
                            }
                        };
                        workflow.ActionSet.ActionItems.Add(actionItem);
                        workflow.Triggers.Add(new TriggerSettings
                        {
                            Id = eventTriggerInfo.Id,
                            Settings = triggerSettingsObject
                        });

                        automation.Workflows.Add(workflow);
                        return new TaskCreateOutcome(true, workflow.ActionSet.Guid, actionItem, null);
                    });
                }
                catch (Exception ex)
                {
                    return Task.FromResult(ToolOutcome.Fail("创建事件型自动化任务失败：" + ex.Message));
                }

                if (!triggerOutcome.Success)
                {
                    return Task.FromResult(ToolOutcome.Fail(triggerOutcome.Error));
                }

                try
                {
                    automation.SaveConfig("AI 创建事件型自动化任务：" + name);
                }
                catch (Exception ex)
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        $"任务已加入当前自动化配置，但保存失败：{ex.Message}"));
                }

                return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
                {
                    ok = true,
                    task_id = triggerOutcome.Id.ToString("D"),
                    name,
                    engine = "classisland_automation",
                    trigger_id = eventTriggerInfo.Id,
                    trigger_name = eventTriggerInfo.Name,
                    project_id = project.Id.ToString("D"),
                    project_name = project.Name,
                    project_type = project.Type,
                    action_id = project.ActionId,
                    config = settings.CurrentAutomationConfig,
                    note = "已添加到当前 ClassIsland 自动化配置，由该触发器触发；不会立即执行；需要自动化总开关保持开启。"
                })));
            }

            if (!string.IsNullOrWhiteSpace(when))
            {
                if (!ScheduleJob.TryParseWhen(when, out var spec, out var whenError))
                {
                    return Task.FromResult(ToolOutcome.Fail(whenError));
                }

                var now = DateTime.Now;
                var next = spec.NextOccurrence(now, null);
                if (!next.HasValue)
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        spec.Kind == ScheduleKind.Once
                            ? "once 指定的时间已经过去，请给一个未来的时间。"
                            : "无法计算下一次触发时间，请检查 when 表达式。"));
                }

                var store = ResolveScheduleStore();
                if (store is null)
                {
                    return Task.FromResult(ToolOutcome.Fail("AIIsland Agent 定时任务服务尚未就绪"));
                }

                if (store.HasName(name))
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        $"已存在同名定时任务「{name}」，请换个名称，或先删除旧任务。"));
                }

                var workflowNameExists = automation is not null &&
                    UiThread.Invoke(() => automation.Workflows.Any(workflow =>
                        string.Equals(workflow.ActionSet?.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)));
                if (workflowNameExists)
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        $"当前 ClassIsland 自动化配置中已存在同名任务「{name}」，请换个名称，或先删除旧任务。"));
                }

                var bindingError = ValidateSaiActionBinding(project);
                if (bindingError is not null)
                {
                    return Task.FromResult(ToolOutcome.Fail(bindingError + " 任务未创建。"));
                }

                var job = new ScheduleJob
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Name = name,
                    When = spec.Format(),
                    Instruction = string.Empty,
                    ProjectId = project.Id.ToString("D"),
                    ProjectName = project.Name,
                    ProjectType = project.Type,
                    Enabled = true,
                    CreatedAt = now
                };
                store.Add(job);

                return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
                {
                    ok = true,
                    task_id = job.Id,
                    name,
                    engine = "aiisland_agent",
                    when = job.When,
                    describe = spec.Describe(),
                    next = FormatScheduleTime(next),
                    project_id = project.Id.ToString("D"),
                    project_name = project.Name,
                    project_type = project.Type,
                    action_id = project.ActionId,
                    note = "已加入 AIIsland Agent 调度器：到点直接运行 SuperAutoIsland 项目，不再请求 AI；" +
                           "一次性任务触发一次后自动停用；不依赖 ClassIsland 自动化总开关，也不会出现在 ClassIsland 自动化面板中。"
                })));
            }

            if (automation is null || settings is null)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "ClassIsland 自动化服务尚未就绪，无法创建 cron 自动化任务；如果需要一次性或简单重复任务，请改用 when。"));
            }

            if (!settings.IsAutomationEnabled)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "ClassIsland 的自动化总开关未开启，创建后 cron 任务不会触发。请先在 ClassIsland 的自动化设置中开启总开关，" +
                    "或改用 when 由 AIIsland Agent 调度器直接运行项目。"));
            }

            if (!TryValidateCron(cron, out var nextRun, out var cronError))
            {
                return Task.FromResult(ToolOutcome.Fail(cronError));
            }

            var existingScheduleWithName = ResolveScheduleStore()?.HasName(name) == true;
            if (existingScheduleWithName)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"已存在同名定时任务「{name}」，请换个名称，或先删除旧任务。"));
            }

            var triggerInfo = ClassIsland.Core.Abstractions.Services.IAutomationService.RegisteredTriggers
                .FirstOrDefault(item => string.Equals(item.Id, CronTriggerId, StringComparison.OrdinalIgnoreCase));
            if (triggerInfo is null)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "当前 ClassIsland 未注册 cron 触发器（classisland.cron），无法创建定时自动化任务。"));
            }

            TaskCreateOutcome outcome;
            try
            {
                outcome = UiThread.Invoke(() =>
                {
                    if (automation.Workflows.Any(workflow =>
                            string.Equals(workflow.ActionSet?.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)))
                    {
                        return new TaskCreateOutcome(false, Guid.Empty, null,
                            $"当前自动化配置中已存在同名任务「{name}」，请换个名称，或先删除旧任务。");
                    }

                    var settingsType = triggerInfo.SettingsControlType?.BaseType?.GetGenericArguments().FirstOrDefault();
                    if (settingsType is null)
                    {
                        return new TaskCreateOutcome(false, Guid.Empty, null,
                            "cron 触发器的设置类型不可用。");
                    }

                    var cronSettings = Activator.CreateInstance(settingsType);
                    var cronProperty = settingsType.GetProperty("CronExpression", BindingFlags.Public | BindingFlags.Instance);
                    if (cronSettings is null || cronProperty is null || !cronProperty.CanWrite)
                    {
                        return new TaskCreateOutcome(false, Guid.Empty, null,
                            "无法构造 cron 触发器设置。");
                    }

                    cronProperty.SetValue(cronSettings, cron);

                    var actionItem = new ActionItem
                    {
                        Id = actionInfo.Id,
                        IsRevertEnabled = false
                    };
                    if (ActionBase.GetInstance(actionItem) is null)
                    {
                        return new TaskCreateOutcome(false, Guid.Empty, null,
                            $"无法解析行动 {actionInfo.Id}，任务未创建。");
                    }

                    if (actionItem.Settings is null)
                    {
                        return new TaskCreateOutcome(false, Guid.Empty, null,
                            $"行动 {actionInfo.Id} 没有可用的设置对象，任务未创建。");
                    }

                    var projectGuidProperty = actionItem.Settings.GetType()
                        .GetProperty("ProjectGuid", BindingFlags.Public | BindingFlags.Instance);
                    if (projectGuidProperty is null || !projectGuidProperty.CanWrite)
                    {
                        return new TaskCreateOutcome(false, Guid.Empty, null,
                            $"行动 {actionInfo.Id} 的设置中找不到 ProjectGuid，任务未创建。");
                    }

                    projectGuidProperty.SetValue(actionItem.Settings, project.Id);

                    var workflow = new Workflow
                    {
                        IsConditionEnabled = false,
                        ActionSet = new ActionSet
                        {
                            Name = name,
                            IsEnabled = true,
                            IsRevertEnabled = false
                        }
                    };
                    workflow.ActionSet.ActionItems.Add(actionItem);
                    workflow.Triggers.Add(new TriggerSettings
                    {
                        Id = CronTriggerId,
                        Settings = cronSettings
                    });

                    automation.Workflows.Add(workflow);
                    return new TaskCreateOutcome(true, workflow.ActionSet.Guid, actionItem, null);
                });
            }
            catch (Exception ex)
            {
                return Task.FromResult(ToolOutcome.Fail("创建自动化任务失败：" + ex.Message));
            }

            if (!outcome.Success)
            {
                return Task.FromResult(ToolOutcome.Fail(outcome.Error));
            }

            try
            {
                automation.SaveConfig("AI 创建自动化任务：" + name);
            }
            catch (Exception ex)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"任务已加入当前自动化配置，但保存失败：{ex.Message}"));
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                task_id = outcome.Id.ToString("D"),
                name,
                engine = "classisland_automation",
                cron,
                next = nextRun,
                project_id = project.Id.ToString("D"),
                project_name = project.Name,
                project_type = project.Type,
                action_id = project.ActionId,
                config = settings.CurrentAutomationConfig,
                note = "已添加到当前 ClassIsland 自动化配置，由 cron 触发器循环运行，不会立即执行；需要自动化总开关保持开启。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("创建自动化任务失败：" + ex.Message));
        }
    }

    private static string ValidateSaiActionBinding(SuperAutoIslandBridge.ProjectInfo project)
    {
        try
        {
            return UiThread.Invoke(() =>
            {
                var actionItem = new ActionItem
                {
                    Id = project.ActionId,
                    IsRevertEnabled = false
                };
                if (ActionBase.GetInstance(actionItem) is null)
                {
                    return $"无法解析行动 {project.ActionId}";
                }

                if (actionItem.Settings is null)
                {
                    return $"行动 {project.ActionId} 没有可用的设置对象";
                }

                var projectGuidProperty = actionItem.Settings.GetType()
                    .GetProperty("ProjectGuid", BindingFlags.Public | BindingFlags.Instance);
                if (projectGuidProperty is null || !projectGuidProperty.CanWrite)
                {
                    return $"行动 {project.ActionId} 的设置中找不到 ProjectGuid";
                }

                return null;
            });
        }
        catch (Exception ex)
        {
            return "无法校验 SuperAutoIsland 项目：" + ex.Message;
        }
    }

    private static Task<ToolOutcome> ListClassislandTriggersAsync(
        JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var infos = ClassIsland.Core.Abstractions.Services.IAutomationService.RegisteredTriggers;
            if (infos is null || infos.Count == 0)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "还没有读取到 ClassIsland 自动化触发器（ClassIsland 可能尚未完成启动）。"));
            }

            var triggers = infos
                .Where(info => info is not null && !string.IsNullOrWhiteSpace(info.Id))
                .OrderBy(info => TriggerCategoryOrder(CategoryForTriggerId(info.Id)))
                .ThenBy(info => info.Id, StringComparer.OrdinalIgnoreCase)
                .Select(info =>
                {
                    var settingsType = GetTriggerSettingsType(info);
                    var fields = new List<Dictionary<string, object>>();
                    if (settingsType is not null)
                    {
                        try
                        {
                            var instance = Activator.CreateInstance(settingsType);
                            fields = DescribeSettingsType(
                                settingsType,
                                instance,
                                0,
                                new HashSet<Type>());
                        }
                        catch
                        {
                            // 触发器设置无法实例化时仍列出触发器本身。
                        }
                    }

                    return (object)new
                    {
                        id = info.Id,
                        name = info.Name,
                        category = CategoryForTriggerId(info.Id),
                        has_settings = settingsType is not null,
                        settings_type = settingsType?.FullName,
                        fields
                    };
                })
                .ToList();

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                count = triggers.Count,
                triggers,
                hint = "创建事件型 CASL 或 SAI 自动化任务时，把 id 作为 trigger_id，把设置对象作为 trigger_settings 传给 casl_create_task 或 create_sai_automation_task。" +
                       "例如 classisland.lessons.onBreakingTime 是课间休息时，extraIsland.trigger.timePassed 是间隔触发（TimeGapSeconds），" +
                       "AIIsland 的 aiisland.trigger.aiDecision 订阅 AI 判断结果（Topic, ExpectYes）；用 ai_judge(\"问题\", 图片路径或目录, \"相同主题\") 发布事件。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取自动化触发器失败：" + ex.Message));
        }
    }

    private static Type GetTriggerSettingsType(TriggerInfo triggerInfo)
    {
        if (triggerInfo?.SettingsControlType?.BaseType is not { } baseType)
        {
            return null;
        }

        var arguments = baseType.GetGenericArguments();
        return arguments.Length > 0 ? arguments[0] : null;
    }

    private static string CategoryForTriggerId(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return "其他";
        }

        if (id.StartsWith("classisland.", StringComparison.OrdinalIgnoreCase))
        {
            return "ClassIsland";
        }

        if (id.StartsWith("aiisland.", StringComparison.OrdinalIgnoreCase))
        {
            return "AIIsland Agent";
        }

        if (id.StartsWith("extraIsland.", StringComparison.OrdinalIgnoreCase))
        {
            return "ExtraIsland";
        }

        if (id.StartsWith("sai.", StringComparison.OrdinalIgnoreCase))
        {
            return "SuperAutoIsland";
        }

        if (id.StartsWith("SystemTools.", StringComparison.OrdinalIgnoreCase))
        {
            return "SystemTools";
        }

        return "其他";
    }

    private static int TriggerCategoryOrder(string category)
    {
        return category switch
        {
            "ClassIsland" => 0,
            "AIIsland Agent" => 1,
            "ExtraIsland" => 2,
            "SuperAutoIsland" => 3,
            "SystemTools" => 4,
            _ => 5
        };
    }

    private static Task<ToolOutcome> ListSaiTasksAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var automation = ClassIslandBridge.Automation;
            var settings = ClassIslandBridge.Settings;
            var store = ResolveScheduleStore();

            var projectInfos = new Dictionary<Guid, SuperAutoIslandBridge.ProjectInfo>();
            var projects = SuperAutoIslandBridge.ListProjects();
            if (projects.Success)
            {
                foreach (var project in projects.Projects)
                {
                    projectInfos[project.Id] = project;
                }
            }

            var tasks = new List<Dictionary<string, object>>();

            if (store is not null)
            {
                foreach (var job in store.Items.Where(job => job.RunsSaiProject))
                {
                    Guid.TryParse(job.ProjectId, out var projectId);
                    projectInfos.TryGetValue(projectId, out var project);
                    tasks.Add(new Dictionary<string, object>
                    {
                        ["engine"] = "aiisland_agent",
                        ["id"] = job.Id,
                        ["name"] = job.Name,
                        ["enabled"] = job.Enabled,
                        ["when"] = job.When,
                        ["describe"] = job.Spec?.Describe(),
                        ["next"] = FormatScheduleTime(job.NextOccurrence(DateTime.Now)),
                        ["last_run_at"] = FormatScheduleTime(job.LastRunAt),
                        ["project_id"] = job.ProjectId,
                        ["project_name"] = project?.Name ?? job.ProjectName,
                        ["project_type"] = project?.Type ?? job.ProjectType,
                        ["action_id"] = project?.ActionId
                    });
                }
            }

            if (automation is not null)
            {
                var workflowTasks = UiThread.Invoke(() =>
                {
                    var list = new List<Dictionary<string, object>>();
                    foreach (var workflow in automation.Workflows)
                    {
                        var actionSet = workflow?.ActionSet;
                        var actions = actionSet?.ActionItems?
                            .Where(item => !string.IsNullOrWhiteSpace(item?.Id) &&
                                           item.Id.StartsWith("sai.", StringComparison.OrdinalIgnoreCase))
                            .ToList();
                        if (actions is null || actions.Count == 0)
                        {
                            continue;
                        }

                        var actionItems = actionSet.ActionItems.Select(item =>
                        {
                            var projectGuid = ReadSettingsString(item.Settings, "ProjectGuid");
                            var fields = new Dictionary<string, object>
                            {
                                ["id"] = item.Id,
                                ["project_id"] = projectGuid
                            };
                            if (Guid.TryParse(projectGuid, out var projectId) &&
                                projectInfos.TryGetValue(projectId, out var projectInfo))
                            {
                                fields["project_name"] = projectInfo.Name;
                            }

                            return (object)fields;
                        }).ToList();

                        var triggers = workflow.Triggers.Select(trigger => (object)new Dictionary<string, object>
                        {
                            ["id"] = trigger.Id,
                            ["cron"] = ReadSettingsString(trigger.Settings, "CronExpression")
                        }).ToList();

                        list.Add(new Dictionary<string, object>
                        {
                            ["engine"] = "classisland_automation",
                            ["id"] = actionSet.Guid.ToString("D"),
                            ["name"] = actionSet.Name,
                            ["enabled"] = actionSet.IsEnabled,
                            ["is_condition_enabled"] = workflow.IsConditionEnabled,
                            ["triggers"] = triggers,
                            ["actions"] = actionItems
                        });
                    }

                    return list;
                });
                tasks.AddRange(workflowTasks);
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                classisland_automation_available = automation is not null,
                automation_enabled = settings?.IsAutomationEnabled,
                config = settings?.CurrentAutomationConfig,
                agent_scheduler_available = store is not null,
                count = tasks.Count,
                tasks
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取自动化任务失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> RemoveSaiTaskAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var idText = JsonUtil.GetString(args, "id")?.Trim();
            if (string.IsNullOrWhiteSpace(idText))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "缺少参数 id（使用 list_sai_automation_tasks 返回的任务 id）"));
            }

            var store = ResolveScheduleStore();
            if (store is not null)
            {
                var job = store.Items.FirstOrDefault(item =>
                    item.RunsSaiProject &&
                    string.Equals(item.Id, idText, StringComparison.OrdinalIgnoreCase));
                if (job is not null)
                {
                    if (!store.Remove(job.Id))
                    {
                        return Task.FromResult(ToolOutcome.Fail(
                            $"删除 AIIsland Agent 定时任务「{job.Name}」失败。"));
                    }

                    return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
                    {
                        ok = true,
                        task_id = job.Id,
                        engine = "aiisland_agent",
                        name = job.Name,
                        note = "已删除 AIIsland Agent 调度器中的定时任务；对应的 SuperAutoIsland 项目仍然保留。"
                    })));
                }
            }

            if (!Guid.TryParse(idText, out var taskId))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "找不到该任务：id 不是 AIIsland Agent 调度器任务，也不是 ClassIsland 自动化的任务 id。" +
                    "请用 list_sai_automation_tasks 查看任务的 engine 和 id。"));
            }

            var automation = ClassIslandBridge.Automation;
            if (automation is null)
            {
                return Task.FromResult(ToolOutcome.Fail("ClassIsland 自动化服务尚未就绪"));
            }

            string removedName = null;
            var result = UiThread.Invoke(() =>
            {
                var workflow = automation.Workflows.FirstOrDefault(item =>
                    item?.ActionSet is not null && item.ActionSet.Guid == taskId);
                if (workflow is null)
                {
                    return "找不到该自动化任务（请确认它在当前自动化配置中）。";
                }

                var hasSaiAction = workflow.ActionSet.ActionItems.Any(item =>
                    !string.IsNullOrWhiteSpace(item?.Id) &&
                    item.Id.StartsWith("sai.", StringComparison.OrdinalIgnoreCase));
                if (!hasSaiAction)
                {
                    return "该自动化任务不引用 SuperAutoIsland 行动，已拒绝删除。";
                }

                removedName = workflow.ActionSet.Name;
                automation.Workflows.Remove(workflow);
                return null;
            });

            if (result is not null)
            {
                return Task.FromResult(ToolOutcome.Fail(result));
            }

            try
            {
                automation.SaveConfig("AI 删除自动化任务：" + removedName);
            }
            catch (Exception ex)
            {
                return Task.FromResult(ToolOutcome.Fail("任务已从当前配置移除，但保存失败：" + ex.Message));
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                task_id = taskId.ToString("D"),
                engine = "classisland_automation",
                name = removedName,
                note = "已删除 ClassIsland 自动化工作流；对应的 SuperAutoIsland 项目仍然保留。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("删除自动化任务失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> ListAutomationActionsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var infos = ClassIsland.Core.Abstractions.Services.IActionService.ActionInfos;
            if (infos is null || infos.Count == 0)
            {
                return Task.FromResult(ToolOutcome.Fail("还没有读取到已注册的自动化行动（ClassIsland 可能尚未完成启动）。"));
            }

            var query = JsonUtil.GetString(args, "query")?.Trim();
            var actions = infos.Values
                .Where(info => !string.Equals(info.Id, CaslRunAction.ActionId, StringComparison.OrdinalIgnoreCase))
                .Where(info => string.IsNullOrWhiteSpace(query) ||
                               info.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                               (info.Name ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(info => info.Id, StringComparer.OrdinalIgnoreCase)
                .Select(info => new
                {
                    id = info.Id,
                    name = info.Name,
                    revertable = info.IsRevertable
                })
                .ToList();

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                count = actions.Count,
                actions,
                hint = "CASL 用 action(id, settings)，SAI JavaScript 用 callAction(id, settings)；用 describe_classisland_action 查 settings 字段。" +
                       " SystemTools.* 是 SystemTools 插件提供的能力（需已安装且对应功能未在 SystemTools 设置中禁用）；调用前先 describe 确认字段名和格式。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取自动化行动失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> DescribeAutomationActionAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var id = JsonUtil.GetString(args, "id")?.Trim();
            if (string.IsNullOrWhiteSpace(id))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 id（自动化行动 id）"));
            }

            var infos = ClassIsland.Core.Abstractions.Services.IActionService.ActionInfos;
            if (!infos.TryGetValue(id, out var info))
            {
                var match = infos.FirstOrDefault(pair =>
                    string.Equals(pair.Key, id, StringComparison.OrdinalIgnoreCase));
                if (match.Value is null)
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        $"找不到自动化行动 {id}。先用 list_classisland_actions 查询可用行动 id。"));
                }

                id = match.Key;
                info = match.Value;
            }

            var item = new ActionItem { Id = id };
            ActionBase action;
            try
            {
                action = UiThread.Invoke(() => ActionBase.GetInstance(item));
            }
            catch (Exception ex)
            {
                return Task.FromResult(ToolOutcome.Fail("解析自动化行动失败：" + ex.Message));
            }

            if (action is null)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"行动 {id} 的提供方未注册或尚未就绪。"));
            }

            var settings = item.Settings;
            var settingsType = settings?.GetType();
            List<Dictionary<string, object>> fields;
            if (settingsType is null)
            {
                fields = new List<Dictionary<string, object>>();
            }
            else
            {
                fields = DescribeSettingsType(settingsType, settings, 0, new HashSet<Type>());
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                id,
                name = info.Name,
                revertable = info.IsRevertable,
                settings_type = settingsType?.FullName,
                fields,
                hint = "字段名用 name；settings JSON 键名必须完全一致（通常 PascalCase）。枚举按 enumFormat 传数字或字符串。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取行动设置失败：" + ex.Message));
        }
    }

    private static List<Dictionary<string, object>> DescribeSettingsType(
        Type type,
        object instance,
        int depth,
        HashSet<Type> path)
    {
        var fields = new List<Dictionary<string, object>>();
        if (type is null || depth > 2 || path.Contains(type) || fields.Count >= 80)
        {
            return fields;
        }

        path.Add(type);
        try
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                         .Where(property =>
                             property.GetIndexParameters().Length == 0 &&
                             property.GetMethod is { IsPublic: true } &&
                             property.SetMethod is { IsPublic: true } &&
                             property.DeclaringType?.Namespace?.StartsWith("CommunityToolkit", StringComparison.Ordinal) != true))
            {
                if (property.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always })
                {
                    continue;
                }

                if (fields.Count >= 80)
                {
                    break;
                }

                var jsonName = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? property.Name;
                var declaredType = property.PropertyType;
                var unwrapped = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
                var field = new Dictionary<string, object>
                {
                    ["name"] = jsonName
                };
                if (Nullable.GetUnderlyingType(declaredType) is not null)
                {
                    field["nullable"] = true;
                }

                if (unwrapped.IsEnum)
                {
                    var enumFormatString = HasStringEnumConverter(property, unwrapped);
                    field["type"] = "enum";
                    field["enumFormat"] = enumFormatString ? "string" : "number";
                    field["values"] = Enum.GetNames(unwrapped).Select(name =>
                    {
                        var raw = Enum.Parse(unwrapped, name);
                        long numeric;
                        try
                        {
                            numeric = Convert.ToInt64(raw, CultureInfo.InvariantCulture);
                        }
                        catch
                        {
                            numeric = 0;
                        }

                        return (object)new Dictionary<string, object>
                        {
                            ["name"] = name,
                            ["value"] = numeric
                        };
                    }).ToList();

                    var enumDefault = TryGetValue(instance, property);
                    if (enumDefault is not null)
                    {
                        try
                        {
                            field["default"] = enumFormatString
                                ? enumDefault.ToString()
                                : Convert.ToInt64(enumDefault, CultureInfo.InvariantCulture);
                        }
                        catch
                        {
                            // 默认值读不出来就不提供。
                        }
                    }
                }
                else if (IsSimpleType(unwrapped))
                {
                    field["type"] = SimpleTypeName(unwrapped);
                    var value = TryGetValue(instance, property);
                    if (value is not null)
                    {
                        field["default"] = value is bool boolValue
                            ? boolValue
                            : value is string stringValue
                                ? stringValue
                                : value is IFormattable formattable
                                    ? formattable.ToString(null, CultureInfo.InvariantCulture)
                                    : value.ToString();
                    }
                }
                else if (unwrapped == typeof(object))
                {
                    field["type"] = "any";
                }
                else if (unwrapped.IsArray || typeof(IEnumerable).IsAssignableFrom(unwrapped))
                {
                    field["type"] = "array";
                    var itemType = unwrapped.IsArray
                        ? unwrapped.GetElementType()
                        : unwrapped.IsGenericType
                            ? unwrapped.GetGenericArguments().FirstOrDefault()
                            : null;
                    if (itemType is not null)
                    {
                        var unwrappedItem = Nullable.GetUnderlyingType(itemType) ?? itemType;
                        field["itemType"] = unwrappedItem.IsEnum ? "enum" : SimpleTypeName(unwrappedItem);
                        if (unwrappedItem.IsEnum)
                        {
                            var itemUsesStrings = HasStringEnumConverter(property, unwrappedItem) ||
                                                  HasStringEnumConverter(unwrappedItem);
                            field["itemEnumFormat"] = itemUsesStrings ? "string" : "number";
                            field["itemEnumValues"] = Enum.GetNames(unwrappedItem)
                                .Select(name => name)
                                .ToList();
                        }
                    }
                }
                else
                {
                    field["type"] = "object";
                    field["typeName"] = unwrapped.FullName;
                    if (depth < 2)
                    {
                        var nestedInstance = TryGetValue(instance, property);
                        field["fields"] = DescribeSettingsType(
                            unwrapped,
                            nestedInstance?.GetType() == unwrapped ? nestedInstance : null,
                            depth + 1,
                            path);
                    }
                }

                fields.Add(field);
            }
        }
        finally
        {
            path.Remove(type);
        }

        return fields;
    }

    private static object TryGetValue(object instance, PropertyInfo property)
    {
        if (instance is null)
        {
            return null;
        }

        try
        {
            return property.GetValue(instance);
        }
        catch
        {
            return null;
        }
    }

    private static bool HasStringEnumConverter(PropertyInfo property, Type enumType)
    {
        if (HasStringEnumConverter(property))
        {
            return true;
        }

        return HasStringEnumConverter(enumType);
    }

    private static bool HasStringEnumConverter(PropertyInfo property)
    {
        var converter = property.GetCustomAttribute<JsonConverterAttribute>()?.ConverterType;
        return converter is not null && typeof(JsonStringEnumConverter).IsAssignableFrom(converter);
    }

    private static bool HasStringEnumConverter(Type type)
    {
        var converter = type.GetCustomAttribute<JsonConverterAttribute>()?.ConverterType;
        return converter is not null && typeof(JsonStringEnumConverter).IsAssignableFrom(converter);
    }

    private static bool IsSimpleType(Type type)
    {
        return type == typeof(string) ||
               type == typeof(bool) ||
               type == typeof(byte) ||
               type == typeof(sbyte) ||
               type == typeof(short) ||
               type == typeof(ushort) ||
               type == typeof(int) ||
               type == typeof(uint) ||
               type == typeof(long) ||
               type == typeof(ulong) ||
               type == typeof(float) ||
               type == typeof(double) ||
               type == typeof(decimal) ||
               type == typeof(Guid) ||
               type == typeof(DateTime) ||
               type == typeof(DateTimeOffset) ||
               type == typeof(TimeSpan) ||
               type == typeof(Uri);
    }

    private static string SimpleTypeName(Type type)
    {
        if (type == typeof(string)) return "string";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) ||
            type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong))
        {
            return "integer";
        }

        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
        {
            return "number";
        }

        if (type == typeof(Guid)) return "guid";
        if (type == typeof(DateTime)) return "datetime";
        if (type == typeof(DateTimeOffset)) return "datetime";
        if (type == typeof(TimeSpan)) return "timespan";
        if (type == typeof(Uri)) return "url";
        return type.Name;
    }

    private static string ReadSettingsString(object settings, string propertyName)
    {
        if (settings is null)
        {
            return null;
        }

        if (settings is JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (element.TryGetProperty(propertyName, out var value) &&
                    value.ValueKind == JsonValueKind.String)
                {
                    return value.GetString();
                }

                foreach (var property in element.EnumerateObject())
                {
                    if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase) &&
                        property.Value.ValueKind == JsonValueKind.String)
                    {
                        return property.Value.GetString();
                    }
                }
            }

            return null;
        }

        try
        {
            return settings.GetType()
                .GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance)
                ?.GetValue(settings)?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static bool TryValidateCron(string cron, out string nextRun, out string error)
    {
        nextRun = null;
        error = null;

        var fields = cron.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5)
        {
            error = "cron 必须是 5 段：分 时 日 月 周（例如 `20 16 * * 1-5` 表示工作日 16:20）。";
            return false;
        }

        try
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(item => string.Equals(item.GetName().Name, "TimeCrontab", StringComparison.OrdinalIgnoreCase));
            if (assembly is null)
            {
                var candidate = Path.Combine(AppContext.BaseDirectory, "TimeCrontab.dll");
                if (File.Exists(candidate))
                {
                    assembly = Assembly.LoadFrom(candidate);
                }
            }

            var crontabType = assembly?.GetType("TimeCrontab.Crontab", throwOnError: false);
            var parse = crontabType?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(method =>
                    method.Name == "Parse" &&
                    method.GetParameters().Length == 2 &&
                    method.GetParameters()[0].ParameterType == typeof(string));
            if (crontabType is null || parse is null)
            {
                error = "当前环境无法加载 cron 解析器（TimeCrontab），为避免创建无法触发的任务，已取消。";
                return false;
            }

            var formatType = parse.GetParameters()[1].ParameterType;
            var formatDefault = Enum.ToObject(formatType, 0);
            var parsed = parse.Invoke(null, new object[] { cron, formatDefault });
            var nextMethod = crontabType.GetMethod("GetNextOccurrence", BindingFlags.Public | BindingFlags.Instance,
                null, new[] { typeof(DateTime) }, null);
            var next = nextMethod?.Invoke(parsed, new object[]
            {
                ClassIslandBridge.ExactTime?.GetCurrentLocalDateTime() ?? DateTime.Now
            });
            if (next is DateTime nextDateTime)
            {
                nextRun = nextDateTime.ToString("yyyy-MM-dd HH:mm:ss");
            }

            return true;
        }
        catch (Exception ex)
        {
            while (ex is TargetInvocationException { InnerException: not null } target)
            {
                ex = target.InnerException;
            }

            error = "cron 解析失败：" + ex.Message;
            return false;
        }
    }

    private sealed record TaskCreateOutcome(
        bool Success,
        Guid Id,
        ActionItem ActionItem,
        string Error);
}
