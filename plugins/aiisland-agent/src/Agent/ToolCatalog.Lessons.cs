using System.Text.Json;
using AIIsland.Agent.Infrastructure;
using ClassIsland.Shared.Enums;
using ClassIsland.Shared.Models.Profile;

namespace AIIsland.Agent.Agent;

/// <summary>课程 / 档案相关工具的实现。</summary>
public sealed partial class ToolCatalog
{
    /// <summary>注册与课程、档案相关只读工具。</summary>
    private static void AddLessonTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "get_lesson_state",
            "读取当前课表状态：上课/课间/放学、当前科目、当前时间点起止、剩余时间、下一节课。",
            "{}",
            false,
            GetLessonStateAsync));

        tools.Add(new AgentTool(
            "get_today_timetable",
            "读取今天实际执行的课表（每节课和课间，含科目与起止时间）。",
            "{}",
            false,
            GetTodayTimetableAsync));

        tools.Add(new AgentTool(
            "get_timetable",
            "读取档案中指定课表的完整安排（按名称或 ID 匹配）。",
            "{\"plan\":\"周三课表\"}",
            false,
            GetTimetableAsync));

        tools.Add(new AgentTool(
            "list_class_plans",
            "列出档案中所有课表（名称、ID、对应时间表、是否启用、是否为当前课表）。",
            "{}",
            false,
            ListClassPlansAsync));

        tools.Add(new AgentTool(
            "list_subjects",
            "列出档案中的所有科目（名称、简称、任课教师）。",
            "{}",
            false,
            ListSubjectsAsync));
    }

    /// <summary>注册会修改档案（换课 / 改课表）的工具。</summary>
    private static void AddProfileTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "switch_temp_class_plan",
            "临时套用档案中已有的某个课表（常用于临时换课、调休），按课表名称匹配。",
            "{\"name\":\"周五课表\"}",
            true,
            SwitchTempClassPlanAsync));

        tools.Add(new AgentTool(
            "restore_class_plan",
            "清除临时课表，恢复档案里原本启用的课表。",
            "{}",
            true,
            RestoreClassPlanAsync));
    }

    /// <summary>当前时间（ClassIsland 精确时间）。</summary>
    private static Task<ToolOutcome> GetCurrentTimeAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var exactTime = ClassIslandBridge.ExactTime;
        var now = exactTime?.GetCurrentLocalDateTime() ?? DateTime.Now;

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            date = now.ToString("yyyy-MM-dd"),
            time = now.ToString("HH:mm:ss"),
            weekday = WeekdayText(now.DayOfWeek),
            source = exactTime is null ? "系统时间" : "ClassIsland 精确时间"
        })));
    }

    /// <summary>日期信息：星期、是否为周末、距今天数，用于节日/调休判断。</summary>
    private static Task<ToolOutcome> GetDateInfoAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var exactTime = ClassIslandBridge.ExactTime;
        var today = (exactTime?.GetCurrentLocalDateTime() ?? DateTime.Now).Date;
        var text = JsonUtil.GetString(args, "date");

        var target = today;
        if (!string.IsNullOrWhiteSpace(text) && !DateTime.TryParse(text, out target))
        {
            return Task.FromResult(ToolOutcome.Fail("无法解析日期：" + text + "（示例：2026-12-24）"));
        }

        target = target.Date;
        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            date = target.ToString("yyyy-MM-dd"),
            weekday = WeekdayText(target.DayOfWeek),
            isWeekend = target.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday,
            daysFromToday = (int)(target - today).TotalDays,
            today = today.ToString("yyyy-MM-dd")
        })));
    }

    private static Task<ToolOutcome> GetLessonStateAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var lessons = ClassIslandBridge.Lessons;
        if (lessons is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 课程服务尚未就绪"));
        }

        var currentItem = lessons.CurrentTimeLayoutItem;
        var nextItem = lessons.NextClassTimeLayoutItem;
        var plan = lessons.CurrentClassPlan;

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            planLoaded = lessons.IsClassPlanLoaded,
            planEnabled = lessons.IsClassPlanEnabled,
            planName = plan?.Name,
            state = StateText(lessons.CurrentState),
            currentSubject = lessons.CurrentSubject?.Name,
            currentStart = FormatTime(currentItem?.StartTime),
            currentEnd = FormatTime(currentItem?.EndTime),
            classLeftTime = FormatSpan(lessons.OnClassLeftTime),
            breakingLeftTime = FormatSpan(lessons.OnBreakingTimeLeftTime),
            nextSubject = lessons.NextClassSubject?.Name,
            nextStart = FormatTime(nextItem?.StartTime),
            nextEnd = FormatTime(nextItem?.EndTime)
        })));
    }

    private static Task<ToolOutcome> GetTodayTimetableAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var lessons = ClassIslandBridge.Lessons;
        if (lessons is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 课程服务尚未就绪"));
        }

        var plan = lessons.CurrentClassPlan;
        if (plan is null)
        {
            return Task.FromResult(ToolOutcome.Fail("当前没有加载课表"));
        }

        var profile = ClassIslandBridge.Profile?.Profile;
        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            plan = plan.Name,
            date = DateTime.Today.ToString("yyyy-MM-dd"),
            items = BuildTimetableRows(plan, profile)
        })));
    }

    private static Task<ToolOutcome> GetTimetableAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var profile = ClassIslandBridge.Profile?.Profile;
        if (profile is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 档案服务尚未就绪"));
        }

        var name = JsonUtil.GetString(args, "plan");
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 plan（课表名称或 ID）"));
        }

        var matches = FindClassPlans(profile, name.Trim());
        if (matches.Count == 0)
        {
            return Task.FromResult(ToolOutcome.Fail($"没有找到名称或 ID 包含「{name}」的课表。可用：{string.Join("、", profile.ClassPlans.Values.Where(p => p is not null).Select(p => p.Name))}"));
        }

        if (matches.Count > 1)
        {
            return Task.FromResult(ToolOutcome.Fail($"「{name}」匹配到多个课表：{string.Join("、", matches.Select(p => p.Name))}，请给出更精确的名称。"));
        }

        var plan = matches[0];
        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            plan = plan.Name,
            timeLayout = plan.TimeLayout?.Name,
            enabled = plan.IsEnabled,
            items = BuildTimetableRows(plan, profile)
        })));
    }

    private static Task<ToolOutcome> ListClassPlansAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var profile = ClassIslandBridge.Profile?.Profile;
        if (profile is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 档案服务尚未就绪"));
        }

        var current = ClassIslandBridge.Lessons?.CurrentClassPlan;
        var plans = profile.ClassPlans
            .Where(pair => pair.Value is not null)
            .Select(pair => new
            {
                id = pair.Key.ToString(),
                name = pair.Value.Name,
                timeLayout = pair.Value.TimeLayout?.Name,
                enabled = pair.Value.IsEnabled,
                isCurrent = ReferenceEquals(pair.Value, current)
            })
            .ToList();

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new { count = plans.Count, plans })));
    }

    private static Task<ToolOutcome> ListSubjectsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var profile = ClassIslandBridge.Profile?.Profile;
        if (profile is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 档案服务尚未就绪"));
        }

        var subjects = profile.Subjects
            .Where(pair => pair.Value is not null)
            .Select(pair => new
            {
                id = pair.Key.ToString(),
                name = pair.Value.Name,
                initial = pair.Value.Initial,
                teacher = pair.Value.TeacherName
            })
            .ToList();

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new { count = subjects.Count, subjects })));
    }

    private static Task<ToolOutcome> SwitchTempClassPlanAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var name = JsonUtil.GetString(args, "name");
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 name（要切换到的课表名称）"));
        }

        var profileService = ClassIslandBridge.Profile;
        var profile = profileService?.Profile;
        if (profile is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 档案服务尚未就绪"));
        }

        var matches = FindClassPlans(profile, name.Trim());
        if (matches.Count == 0)
        {
            var available = string.Join("、", profile.ClassPlans
                .Where(pair => pair.Value is not null)
                .Select(pair => pair.Value.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n)));
            return Task.FromResult(ToolOutcome.Fail($"档案中没有名称包含「{name}」的课表。可选课表：{available}"));
        }

        if (matches.Count > 1)
        {
            var candidates = string.Join("、", matches.Select(p => p.Name));
            return Task.FromResult(ToolOutcome.Fail($"「{name}」匹配到多个课表：{candidates}，请给出更精确的名称。"));
        }

        var plan = matches[0];
        var id = profile.ClassPlans.First(pair => ReferenceEquals(pair.Value, plan)).Key;

        try
        {
            var tempId = profileService.CreateTempClassPlan(id, plan.TimeLayoutId, null);
            if (tempId is null)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "ClassIsland 没有创建临时课表：当前可能已经存在临时课表，或课表尚未加载。请先 restore_class_plan 再重试。"));
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                switchedTo = plan.Name,
                tempClassPlanId = tempId?.ToString(),
                message = "已创建临时课表，ClassIsland 下次刷新课表时生效。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("切换课表失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> RestoreClassPlanAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var profileService = ClassIslandBridge.Profile;
        if (profileService is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 档案服务尚未就绪"));
        }

        try
        {
            profileService.ClearTempClassPlan();
            return Task.FromResult(ToolOutcome.Ok("已清除临时课表，恢复档案中原有的课表。"));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("恢复课表失败：" + ex.Message));
        }
    }

    /// <summary>按名称或 ID 模糊匹配课表。</summary>
    private static List<ClassPlan> FindClassPlans(Profile profile, string nameOrId)
    {
        return profile.ClassPlans
            .Where(pair => pair.Value is not null)
            .Where(pair =>
                string.Equals(pair.Key.ToString(), nameOrId, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(pair.Value.Name) &&
                 pair.Value.Name.Contains(nameOrId, StringComparison.OrdinalIgnoreCase)))
            .Select(pair => pair.Value)
            .ToList();
    }

    /// <summary>把课表展开成“上课 / 课间”行，按开始时间排序。</summary>
    private static List<object> BuildTimetableRows(ClassPlan plan, Profile profile)
    {
        var rows = new List<(TimeSpan Start, object Row)>();

        foreach (var info in plan.Classes)
        {
            if (info is null)
            {
                continue;
            }

            var item = info.CurrentTimeLayoutItem;
            // ClassInfo.IsEmpty 只有静态 Empty 实例为 true；实际“空课”用 SubjectId == Guid.Empty 表示。
            var isEmpty = info.SubjectId == Guid.Empty;
            var subject = isEmpty ? null : ResolveSubject(profile, info.SubjectId);
            rows.Add((item?.StartTime ?? TimeSpan.Zero, new
            {
                type = "上课",
                period = info.Index + 1,
                subject = subject?.Name,
                empty = isEmpty,
                teacher = subject?.TeacherName,
                enabled = info.IsEnabled,
                changed = info.IsChangedClass,
                start = FormatTime(item?.StartTime),
                end = FormatTime(item?.EndTime)
            }));
        }

        var layoutItems = (IEnumerable<TimeLayoutItem>)plan.TimeLayout?.Layouts ?? Array.Empty<TimeLayoutItem>();
        foreach (var item in layoutItems)
        {
            if (item.TimeType != 1)
            {
                continue;
            }

            rows.Add((item.StartTime, new
            {
                type = "课间",
                name = string.IsNullOrWhiteSpace(item.BreakNameText) ? "课间" : item.BreakNameText,
                start = FormatTime(item.StartTime),
                end = FormatTime(item.EndTime)
            }));
        }

        return rows.OrderBy(row => row.Start).Select(row => row.Row).ToList();
    }

    private static Subject ResolveSubject(Profile profile, Guid subjectId)
    {
        if (profile is null || subjectId == Guid.Empty)
        {
            return null;
        }

        return profile.Subjects.TryGetValue(subjectId, out var subject) ? subject : null;
    }

    private static string FormatTime(TimeSpan? time) =>
        time?.ToString(@"hh\:mm") ?? string.Empty;

    private static string FormatSpan(TimeSpan time) =>
        time <= TimeSpan.Zero ? "0 分钟" : $"{(int)time.TotalMinutes} 分钟";

    private static string StateText(TimeState state) => state switch
    {
        TimeState.OnClass => "上课",
        TimeState.PrepareOnClass => "准备上课",
        TimeState.Breaking => "课间",
        TimeState.AfterSchool => "放学",
        _ => "无课"
    };

    private static string WeekdayText(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "星期一",
        DayOfWeek.Tuesday => "星期二",
        DayOfWeek.Wednesday => "星期三",
        DayOfWeek.Thursday => "星期四",
        DayOfWeek.Friday => "星期五",
        DayOfWeek.Saturday => "星期六",
        _ => "星期日"
    };
}
