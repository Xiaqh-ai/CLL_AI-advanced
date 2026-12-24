using System.Text.Json;
using AIIsland.Agent.Infrastructure;
using AIIsland.Agent.Services;

namespace AIIsland.Agent.Agent;

/// <summary>定时任务工具的实现（add_schedule / list_schedules / remove_schedule / set_schedule_enabled）。</summary>
public sealed partial class ToolCatalog
{
    /// <summary>注册定时任务工具。由 <c>BuildTools</c>（ToolCatalog.cs）调用。</summary>
    private static void AddScheduleTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "add_schedule",
            "创建一个定时任务：到点后自动执行一段自然语言指令，结果通过 ClassIsland 原生提醒展示。" +
            "when 支持 once 2026-12-20 08:00、daily 07:20、weekdays 07:20、weekly mon 16:30（24 小时制，星期可写 mon..sun 或 周一..周日）。" +
            "如果用户要求直接运行 SuperAutoIsland / Blockly 项目，不要用本工具，改用 create_sai_automation_task。",
            "{\"name\":\"早读提醒\",\"when\":\"weekdays 07:20\",\"instruction\":\"提醒大家开始早读，并告诉大家今天的日期\",\"speak\":true}",
            true,
            AddScheduleAsync));

        tools.Add(new AgentTool(
            "list_schedules",
            "列出全部定时任务（target=ai_instruction 的是 AI 指令任务，target=sai_project 的是直接运行 SuperAutoIsland 项目的任务）：" +
            "id、名称、when、是否启用、下一次触发时间、最近执行时间、目标项目与指令摘要。",
            "{}",
            false,
            ListSchedulesAsync));

        tools.Add(new AgentTool(
            "remove_schedule",
            "按名称或 id 删除一个定时任务。",
            "{\"name\":\"早读提醒\"}",
            true,
            RemoveScheduleAsync));

        tools.Add(new AgentTool(
            "set_schedule_enabled",
            "启用或停用一个定时任务。",
            "{\"name\":\"早读提醒\",\"enabled\":false}",
            true,
            SetScheduleEnabledAsync));
    }

    private static Task<ToolOutcome> AddScheduleAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var store = ResolveScheduleStore();
            if (store is null)
            {
                return Task.FromResult(ToolOutcome.Fail("定时任务服务尚未就绪"));
            }

            var name = JsonUtil.GetString(args, "name");
            if (string.IsNullOrWhiteSpace(name))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 name（定时任务的名称）"));
            }

            name = name.Trim();

            var when = JsonUtil.GetString(args, "when");
            if (string.IsNullOrWhiteSpace(when))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "缺少参数 when（触发时间），例如 daily 07:20、weekdays 07:20、weekly mon 16:30、once 2026-12-20 08:00"));
            }

            var instruction = JsonUtil.GetString(args, "instruction");
            if (string.IsNullOrWhiteSpace(instruction))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 instruction（到点后要执行的指令）"));
            }

            instruction = instruction.Trim();

            if (!ScheduleJob.TryParseWhen(when, out var spec, out var error))
            {
                return Task.FromResult(ToolOutcome.Fail(error));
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

            if (store.HasName(name))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"已存在同名定时任务「{name}」，请换个名称，或先删除旧任务。"));
            }

            var job = new ScheduleJob
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = name,
                When = spec.Format(),
                Instruction = instruction,
                Speak = JsonUtil.GetBool(args, "speak"),
                Enabled = true,
                CreatedAt = now
            };

            store.Add(job);

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                id = job.Id,
                name = job.Name,
                when = job.When,
                describe = spec.Describe(),
                next = FormatScheduleTime(next),
                speak = job.Speak
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("创建定时任务失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> ListSchedulesAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var store = ResolveScheduleStore();
            if (store is null)
            {
                return Task.FromResult(ToolOutcome.Fail("定时任务服务尚未就绪"));
            }

            var now = DateTime.Now;
            var items = store.Items
                .Where(job => job is not null)
                .Select(job => new
                {
                    id = job.Id,
                    name = job.Name,
                    target = job.RunsSaiProject
                        ? "sai_project"
                        : job.RunsCaslScript
                            ? "casl_script"
                            : "ai_instruction",
                    when = job.When,
                    describe = job.Spec?.Describe(),
                    enabled = job.Enabled,
                    next = FormatScheduleTime(job.NextOccurrence(now)),
                    lastRunAt = FormatScheduleTime(job.LastRunAt),
                    speak = job.Speak,
                    project_id = job.RunsSaiProject ? job.ProjectId : null,
                    project_name = job.RunsSaiProject ? job.ProjectName : null,
                    source_chars = job.RunsCaslScript ? job.CaslSource.Length : (int?)null,
                    instruction = PreviewInstruction(job.Instruction)
                })
                .ToList();

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                count = items.Count,
                items
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取定时任务失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> RemoveScheduleAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var store = ResolveScheduleStore();
            if (store is null)
            {
                return Task.FromResult(ToolOutcome.Fail("定时任务服务尚未就绪"));
            }

            var key = GetScheduleKey(args);
            if (string.IsNullOrWhiteSpace(key))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 name（要删除的任务名称或 id）"));
            }

            var job = store.Find(key);
            if (job is null)
            {
                return Task.FromResult(ToolOutcome.Fail($"没有找到名称或 id 为「{key}」的定时任务。"));
            }

            if (!store.Remove(job.Id))
            {
                return Task.FromResult(ToolOutcome.Fail($"删除定时任务「{job.Name}」失败。"));
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                id = job.Id,
                name = job.Name,
                removed = true
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("删除定时任务失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> SetScheduleEnabledAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var store = ResolveScheduleStore();
            if (store is null)
            {
                return Task.FromResult(ToolOutcome.Fail("定时任务服务尚未就绪"));
            }

            var key = GetScheduleKey(args);
            if (string.IsNullOrWhiteSpace(key))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 name（要启用或停用的任务名称或 id）"));
            }

            if (!HasArgument(args, "enabled"))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 enabled（true 表示启用，false 表示停用）"));
            }

            var enabled = JsonUtil.GetBool(args, "enabled");

            var job = store.Find(key);
            if (job is null)
            {
                return Task.FromResult(ToolOutcome.Fail($"没有找到名称或 id 为「{key}」的定时任务。"));
            }

            if (enabled)
            {
                var spec = job.Spec;
                if (spec is null)
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        $"定时任务「{job.Name}」的 when 表达式「{job.When}」无法解析，不能启用。"));
                }

                if (spec.Kind == ScheduleKind.Once && !spec.NextOccurrence(DateTime.Now, null).HasValue)
                {
                    return Task.FromResult(ToolOutcome.Fail(
                        $"一次性任务「{job.Name}」的触发时间已经过去，无法重新启用，请新建任务。"));
                }
            }

            if (!store.SetEnabled(job.Id, enabled, out var updated) || updated is null)
            {
                return Task.FromResult(ToolOutcome.Fail($"修改定时任务「{job.Name}」状态失败。"));
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                id = updated.Id,
                name = updated.Name,
                enabled = updated.Enabled,
                next = FormatScheduleTime(updated.NextOccurrence(DateTime.Now))
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("修改定时任务状态失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 获取定时任务存储。正常情况下使用构造时记下的当前实例；
    /// 若容器还没创建它，则尝试从 ClassIsland 的 DI 容器解析（首次解析会自动加载并记下实例）。
    /// </summary>
    private static ScheduleStore ResolveScheduleStore()
    {
        var store = ScheduleStore.Current;
        if (store is not null)
        {
            return store;
        }

        try
        {
            return ClassIslandBridge.TryGet<ScheduleStore>();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>兼容用 name 或 id 指定任务。</summary>
    private static string GetScheduleKey(JsonElement args)
    {
        var key = JsonUtil.GetString(args, "name");
        if (string.IsNullOrWhiteSpace(key))
        {
            key = JsonUtil.GetString(args, "id");
        }

        return string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    }

    private static bool HasArgument(JsonElement args, string name)
    {
        return args.ValueKind == JsonValueKind.Object &&
               args.TryGetProperty(name, out var value) &&
               value.ValueKind != JsonValueKind.Null &&
               value.ValueKind != JsonValueKind.Undefined;
    }

    private static string PreviewInstruction(string instruction)
    {
        var text = (instruction ?? string.Empty).Trim().Replace("\r", " ").Replace("\n", " ");
        return text.Length <= 40 ? text : text.Substring(0, 40) + "…";
    }

    private static string FormatScheduleTime(DateTime? time)
    {
        return time.HasValue ? time.Value.ToString("yyyy-MM-dd HH:mm") : null;
    }
}
