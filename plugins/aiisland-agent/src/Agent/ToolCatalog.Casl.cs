using System.Reflection;
using System.Text.Json;
using AIIsland.Agent.Automation;
using AIIsland.Agent.Infrastructure;
using AIIsland.Agent.Services;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Models.Automation;
using ClassIsland.Shared.Models.Automation;

namespace AIIsland.Agent.Agent;

/// <summary>ClassIsland Automation Script Language (CASL) 的工具。</summary>
public sealed partial class ToolCatalog
{
    private static void AddCaslTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "casl_validate",
            "校验一段 CASL（ClassIsland Automation Script Language）脚本的语法，不执行。写自动化前先调用它。",
            "{\"source\":\"let ok = true;\"}",
            false,
            CaslValidateAsync));

        tools.Add(new AgentTool(
            "casl_run",
            "立即解释执行一段 CASL 脚本。可直接调用 ClassIsland 行动（action）与规则（rule），并使用 notify、speak、switch_layout 等内置函数。" +
            "内置 ai_judge(问题, 图片?, 主题?) 会调用已配置的视觉模型并返回 true/false；传了主题时还会触发 AIIsland 的 AI 判断触发器。" +
            "不会创建定时/事件任务；需要定时或事件触发请用 casl_create_task。执行有步数和时间限制。",
            "{\"source\":\"notify(\\\"测试\\\", \\\"CASL 运行成功\\\");\"}",
            true,
            CaslRunAsync));

        tools.Add(new AgentTool(
            "casl_create_task",
            "用 CASL 脚本创建自动化任务。when、cron、trigger_id 必须且只能提供一个：" +
            "when 由 AIIsland Agent 调度器直接运行（once / daily / weekdays / weekly）；" +
            "cron 交给 ClassIsland 自动化（5 段循环）；trigger_id 使用 ClassIsland / ExtraIsland / AIIsland / SystemTools 等已注册触发器（课间、上课、启动、间隔、AI 判断结果等，需先用 list_classisland_triggers 查询）。" +
            "AIIsland 的 AI 判断结果是 aiisland.trigger.aiDecision，trigger_settings 用 { Topic, ExpectYes }；AI 判断结果由 ai_judge 的第三个参数（主题）或 aiisland.automation.aiJudge 行动发布。" +
            "脚本内容随任务保存；条件判断直接写在脚本里（用 rule、action）。",
            "{\"name\":\"课间按科目切布局\",\"source\":\"const isEnglish = await rule(\\\"classisland.lessons.nextSubject\\\", { SubjectId: subject_id(\\\"英语\\\") });\\nif (isEnglish) { await switch_layout(\\\"111\\\"); }\",\"trigger_id\":\"classisland.lessons.onBreakingTime\"}",
            true,
            CaslCreateTaskAsync));

        tools.Add(new AgentTool(
            "casl_list_tasks",
            "列出所有由 CASL 脚本驱动的自动化任务（agent_scheduler 与 classisland_automation），包括状态、触发规则和源码预览。" +
            "可传 include_source=true 返回完整脚本。",
            "{}",
            false,
            CaslListTasksAsync));

        tools.Add(new AgentTool(
            "casl_remove_task",
            "按任务 id 删除一个 CASL 自动化任务（时间任务或 ClassIsland 触发器任务）。只删除本工具创建的 CASL 任务。",
            "{\"id\":\"...\"}",
            true,
            CaslRemoveTaskAsync));
    }

    private static Task<ToolOutcome> CaslValidateAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var source = JsonUtil.GetString(args, "source");
        var result = CaslInterpreter.Validate(source);
        if (!result.Success)
        {
            return Task.FromResult(ToolOutcome.Fail("CASL 语法校验失败：" + result.Error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            statements = result.Statements,
            hint = "语法正确；真正执行前建议先 casl_run 试运行，或直接 casl_create_task。"
        })));
    }

    private static async Task<ToolOutcome> CaslRunAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!CaslFeatureState.IsEnabled)
        {
            return ToolOutcome.Fail(CaslFeatureState.DisabledMessage);
        }

        var source = JsonUtil.GetString(args, "source");
        if (string.IsNullOrWhiteSpace(source))
        {
            return ToolOutcome.Fail("缺少参数 source（CASL 脚本内容）");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(120));
        var result = await CaslInterpreter.RunAsync(source, timeoutCts.Token);

        if (!result.Success)
        {
            return ToolOutcome.Fail(FormatCaslFailure(result));
        }

        return ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            steps = result.Steps,
            action_calls = result.ActionCalls,
            rule_calls = result.RuleCalls,
            duration_ms = result.DurationMs,
            logs = result.Logs,
            note = "脚本已执行完成。"
        }));
    }

    private static Task<ToolOutcome> CaslCreateTaskAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            if (!CaslFeatureState.IsEnabled)
            {
                return Task.FromResult(ToolOutcome.Fail(CaslFeatureState.DisabledMessage));
            }

            var name = JsonUtil.GetString(args, "name")?.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 name（自动化任务名称）"));
            }

            if (name.Length > 80)
            {
                return Task.FromResult(ToolOutcome.Fail("自动化任务名称过长（最多 80 个字符）"));
            }

            var source = JsonUtil.GetString(args, "source");
            if (string.IsNullOrWhiteSpace(source))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 source（CASL 脚本内容）"));
            }

            var validation = CaslInterpreter.Validate(source);
            if (!validation.Success)
            {
                return Task.FromResult(ToolOutcome.Fail("CASL 语法校验失败：" + validation.Error));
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
                    "when、cron、trigger_id 只能提供一个。"));
            }

            if (ruleCount == 0)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "缺少触发规则：请提供 when、cron 或 trigger_id 之一。"));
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

            var automation = ClassIslandBridge.Automation;
            var settings = ClassIslandBridge.Settings;
            var scheduleStore = ResolveScheduleStore();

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

                if (scheduleStore is null)
                {
                    return Task.FromResult(ToolOutcome.Fail("AIIsland Agent 定时任务服务尚未就绪"));
                }

                if (CaslNameExists(scheduleStore, automation, name))
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        $"已存在同名任务「{name}」，请换个名称，或先删除旧任务。"));
                }

                var job = new ScheduleJob
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Name = name,
                    When = spec.Format(),
                    Instruction = string.Empty,
                    CaslSource = source,
                    Enabled = true,
                    CreatedAt = now
                };
                scheduleStore.Add(job);

                return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
                {
                    ok = true,
                    task_id = job.Id,
                    name,
                    engine = "agent_scheduler",
                    when = job.When,
                    describe = spec.Describe(),
                    next = FormatScheduleTime(next),
                    source_chars = source.Length,
                    note = "已加入 AIIsland Agent 调度器；到点直接解释执行 CASL 脚本，不再请求 AI。一次性任务触发一次后自动停用。"
                })));
            }

            if (automation is null || settings is null)
            {
                return Task.FromResult(ToolOutcome.Fail("ClassIsland 自动化服务尚未就绪"));
            }

            if (!settings.IsAutomationEnabled)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "ClassIsland 的自动化总开关未开启，创建后任务不会触发。请先开启 ClassIsland 的自动化总开关，或改用 when。"));
            }

            if (!TryBuildCaslTrigger(
                    cron,
                    triggerId,
                    hasTriggerSettings,
                    triggerSettingsElement,
                    out var triggerInfo,
                    out var triggerSettingsObject,
                    out var triggerError))
            {
                return Task.FromResult(ToolOutcome.Fail(triggerError));
            }

            if (!IActionService.ActionInfos.ContainsKey(CaslRunAction.ActionId))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "当前 ClassIsland 没有注册 CASL 自动化行动，请重启 ClassIsland 后再试。"));
            }

            if (CaslNameExists(scheduleStore, automation, name))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"已存在同名任务「{name}」，请换个名称，或先删除旧任务。"));
            }

            Guid taskId = Guid.Empty;
            var createError = UiThread.Invoke(() =>
            {
                if (automation.Workflows.Any(workflow =>
                        string.Equals(workflow?.ActionSet?.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)))
                {
                    return $"当前自动化配置中已存在同名任务「{name}」，请换个名称，或先删除旧任务。";
                }

                var actionItem = new ActionItem
                {
                    Id = CaslRunAction.ActionId,
                    Settings = new CaslRunActionSettings
                    {
                        Name = name,
                        Source = source
                    },
                    IsRevertEnabled = false
                };
                var actionSet = new ActionSet
                {
                    Name = name,
                    IsEnabled = true,
                    IsRevertEnabled = false
                };
                actionSet.ActionItems.Add(actionItem);

                var workflow = new Workflow
                {
                    IsConditionEnabled = false,
                    ActionSet = actionSet
                };
                workflow.Triggers.Add(new TriggerSettings
                {
                    Id = triggerInfo.Id,
                    Settings = triggerSettingsObject
                });
                automation.Workflows.Add(workflow);
                taskId = actionSet.Guid;
                return (string)null;
            });

            if (createError is not null)
            {
                return Task.FromResult(ToolOutcome.Fail(createError));
            }

            try
            {
                automation.SaveConfig("AI 创建 CASL 自动化任务：" + name);
            }
            catch (Exception ex)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"任务已加入当前自动化配置，但保存失败：{ex.Message}"));
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                task_id = taskId.ToString("D"),
                name,
                engine = "classisland_automation",
                trigger_id = triggerInfo.Id,
                trigger_name = triggerInfo.Name,
                cron = string.IsNullOrWhiteSpace(cron) ? null : cron,
                source_chars = source.Length,
                config = settings.CurrentAutomationConfig,
                note = "已添加到当前 ClassIsland 自动化配置，条件与动作都在 CASL 脚本内执行；不会立即运行。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("创建 CASL 自动化任务失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> CaslListTasksAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var includeSource = JsonUtil.GetBool(args, "include_source");
            var automation = ClassIslandBridge.Automation;
            var scheduleStore = ResolveScheduleStore();
            var tasks = new List<Dictionary<string, object>>();

            if (scheduleStore is not null)
            {
                foreach (var job in scheduleStore.Items.Where(item => item.RunsCaslScript))
                {
                    tasks.Add(new Dictionary<string, object>
                    {
                        ["engine"] = "agent_scheduler",
                        ["id"] = job.Id,
                        ["name"] = job.Name,
                        ["enabled"] = job.Enabled,
                        ["when"] = job.When,
                        ["describe"] = job.Spec?.Describe(),
                        ["next"] = FormatScheduleTime(job.NextOccurrence(DateTime.Now)),
                        ["last_run_at"] = FormatScheduleTime(job.LastRunAt),
                        ["is_mixed"] = false,
                        ["source_chars"] = job.CaslSource.Length,
                        ["source"] = includeSource ? job.CaslSource : CaslSourcePreview(job.CaslSource)
                    });
                }
            }

            if (automation is not null)
            {
                var workflows = UiThread.Invoke(() => automation.Workflows
                    .Where(workflow => workflow?.ActionSet?.ActionItems?.Any(item =>
                        string.Equals(item?.Id, CaslRunAction.ActionId, StringComparison.OrdinalIgnoreCase)) == true)
                    .Select(workflow =>
                    {
                        var action = workflow.ActionSet.ActionItems.First(item =>
                            string.Equals(item?.Id, CaslRunAction.ActionId, StringComparison.OrdinalIgnoreCase));
                        var source = ReadSettingsString(action.Settings, "Source") ?? string.Empty;
                        var triggers = workflow.Triggers.Select(trigger =>
                        {
                            var settingsText = ReadSettingsString(trigger.Settings, "CronExpression");
                            return (object)new Dictionary<string, object>
                            {
                                ["id"] = trigger.Id,
                                ["cron"] = settingsText
                            };
                        }).ToList();
                        var isMixed = workflow.ActionSet.ActionItems.Any(item =>
                            !string.Equals(item?.Id, CaslRunAction.ActionId, StringComparison.OrdinalIgnoreCase));
                        return new Dictionary<string, object>
                        {
                            ["engine"] = "classisland_automation",
                            ["id"] = workflow.ActionSet.Guid.ToString("D"),
                            ["name"] = workflow.ActionSet.Name,
                            ["enabled"] = workflow.ActionSet.IsEnabled,
                            ["is_condition_enabled"] = workflow.IsConditionEnabled,
                            ["is_mixed"] = isMixed,
                            ["triggers"] = triggers,
                            ["source_chars"] = source.Length,
                            ["source"] = includeSource ? source : CaslSourcePreview(source)
                        };
                    })
                    .ToList());
                tasks.AddRange(workflows);
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                casl_enabled = CaslFeatureState.IsEnabled,
                classisland_automation_available = automation is not null,
                agent_scheduler_available = scheduleStore is not null,
                count = tasks.Count,
                tasks
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取 CASL 自动化任务失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> CaslRemoveTaskAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var id = JsonUtil.GetString(args, "id")?.Trim();
            if (string.IsNullOrWhiteSpace(id))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 id（CASL 自动化任务 id）"));
            }

            var scheduleStore = ResolveScheduleStore();
            if (scheduleStore is not null)
            {
                var job = scheduleStore.Items.FirstOrDefault(item =>
                    item.RunsCaslScript &&
                    string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
                if (job is not null)
                {
                    if (!scheduleStore.Remove(job.Id))
                    {
                        return Task.FromResult(ToolOutcome.Fail($"删除 CASL 任务「{job.Name}」失败。"));
                    }

                    return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
                    {
                        ok = true,
                        task_id = job.Id,
                        engine = "agent_scheduler",
                        name = job.Name,
                        note = "已删除 AIIsland Agent 调度器中的 CASL 任务。"
                    })));
                }
            }

            if (!Guid.TryParse(id, out var taskGuid))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "找不到该 CASL 任务。请用 casl_list_tasks 查看任务 id 和 engine。"));
            }

            var automation = ClassIslandBridge.Automation;
            if (automation is null)
            {
                return Task.FromResult(ToolOutcome.Fail("ClassIsland 自动化服务尚未就绪"));
            }

            var removedName = (string)null;
            var error = UiThread.Invoke(() =>
            {
                var workflow = automation.Workflows.FirstOrDefault(item =>
                    item?.ActionSet is not null && item.ActionSet.Guid == taskGuid);
                if (workflow is null)
                {
                    return "找不到该 CASL 自动化任务。";
                }

                var hasCasl = workflow.ActionSet.ActionItems.Any(item =>
                    string.Equals(item?.Id, CaslRunAction.ActionId, StringComparison.OrdinalIgnoreCase));
                if (!hasCasl)
                {
                    return "该任务不是 CASL 自动化任务，已拒绝删除。";
                }

                if (workflow.ActionSet.ActionItems.Any(item =>
                        !string.Equals(item?.Id, CaslRunAction.ActionId, StringComparison.OrdinalIgnoreCase)))
                {
                    return "这个自动化工作流还包含其他非 CASL 行动。为避免误删，请先在 ClassIsland 的自动化设置里手动编辑或删除它。";
                }

                removedName = workflow.ActionSet.Name;
                automation.Workflows.Remove(workflow);
                return (string)null;
            });

            if (error is not null)
            {
                return Task.FromResult(ToolOutcome.Fail(error));
            }

            try
            {
                automation.SaveConfig("AI 删除 CASL 自动化任务：" + removedName);
            }
            catch (Exception ex)
            {
                return Task.FromResult(ToolOutcome.Fail("任务已从当前配置移除，但保存失败：" + ex.Message));
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                task_id = taskGuid.ToString("D"),
                engine = "classisland_automation",
                name = removedName,
                note = "已删除 ClassIsland 自动化工作流。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("删除 CASL 自动化任务失败：" + ex.Message));
        }
    }

    private static bool TryBuildCaslTrigger(
        string cron,
        string triggerId,
        bool hasTriggerSettings,
        JsonElement triggerSettingsElement,
        out TriggerInfo triggerInfo,
        out object triggerSettingsObject,
        out string error)
    {
        triggerInfo = null;
        triggerSettingsObject = null;
        error = null;

        var registered = IAutomationService.RegisteredTriggers;
        if (registered is null || registered.Count == 0)
        {
            error = "还没有读取到 ClassIsland 自动化触发器。";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(cron))
        {
            if (!TryValidateCron(cron, out _, out var cronError))
            {
                error = cronError;
                return false;
            }

            triggerInfo = registered.FirstOrDefault(item =>
                string.Equals(item.Id, CronTriggerId, StringComparison.OrdinalIgnoreCase));
            if (triggerInfo is null)
            {
                error = "当前 ClassIsland 未注册 cron 触发器（classisland.cron）。";
                return false;
            }

            var settingsType = GetTriggerSettingsType(triggerInfo);
            if (settingsType is null)
            {
                error = "cron 触发器的设置类型不可用。";
                return false;
            }

            var settings = Activator.CreateInstance(settingsType);
            var property = settingsType.GetProperty("CronExpression", BindingFlags.Public | BindingFlags.Instance);
            if (settings is null || property is null || !property.CanWrite)
            {
                error = "无法构造 cron 触发器设置。";
                return false;
            }

            property.SetValue(settings, cron);
            triggerSettingsObject = settings;
            return true;
        }

        if (!TryFindTrigger(registered, triggerId, out triggerInfo, out error))
        {
            return false;
        }

        if (string.Equals(triggerInfo.Id, CronTriggerId, StringComparison.OrdinalIgnoreCase))
        {
            error = "cron 触发器请使用 cron 参数。";
            return false;
        }

        var eventSettingsType = GetTriggerSettingsType(triggerInfo);
        if (eventSettingsType is null)
        {
            if (hasTriggerSettings)
            {
                error = $"触发器「{triggerInfo.Id}」不需要 trigger_settings。";
                return false;
            }

            return true;
        }

        if (hasTriggerSettings)
        {
            try
            {
                triggerSettingsObject = JsonSerializer.Deserialize(
                    triggerSettingsElement.GetRawText(),
                    eventSettingsType,
                    TriggerSettingsJsonOptions);
            }
            catch (Exception ex)
            {
                error = $"trigger_settings 无法解析为 {eventSettingsType.Name}：{ex.Message}";
                return false;
            }

            if (triggerSettingsObject is null)
            {
                error = "trigger_settings 解析结果为空。";
                return false;
            }

            return true;
        }

        triggerSettingsObject = Activator.CreateInstance(eventSettingsType);
        if (triggerSettingsObject is null)
        {
            error = $"无法构造触发器「{triggerInfo.Id}」的设置。";
            return false;
        }

        return true;
    }

    private static bool TryFindTrigger(
        IEnumerable<TriggerInfo> registered,
        string triggerId,
        out TriggerInfo triggerInfo,
        out string error)
    {
        triggerInfo = registered.FirstOrDefault(item =>
            string.Equals(item.Id, triggerId, StringComparison.OrdinalIgnoreCase));
        if (triggerInfo is not null)
        {
            error = null;
            return true;
        }

        var available = string.Join("、", registered
            .Select(item => item.Id)
            .Where(id => !string.IsNullOrWhiteSpace(id)));
        error = $"找不到自动化触发器「{triggerId}」。先用 list_classisland_triggers 查询。可用触发器：{available}";
        return false;
    }

    private static bool CaslNameExists(
        ScheduleStore store,
        IAutomationService automation,
        string name)
    {
        if (store?.HasName(name) == true)
        {
            return true;
        }

        if (automation is null)
        {
            return false;
        }

        return UiThread.Invoke(() => automation.Workflows.Any(workflow =>
            string.Equals(workflow?.ActionSet?.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)));
    }

    private static string CaslSourcePreview(string source)
    {
        var text = (source ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        return text.Length <= 240 ? text : text[..240] + "…";
    }

    private static string FormatCaslFailure(CaslRunResult result)
    {
        var text = "CASL 执行失败：" + (result.Error ?? "未知错误");
        if (result.Logs.Count == 0)
        {
            return text;
        }

        var logs = string.Join(" | ", result.Logs.Take(30));
        if (logs.Length > 2000)
        {
            logs = logs[..2000] + "…";
        }

        return text + "；日志：" + logs;
    }
}
