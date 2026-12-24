using System.Globalization;
using System.Text.Json;
using AIIsland.Agent.Infrastructure;
using ClassIsland.Shared.Models.Profile;

namespace AIIsland.Agent.Agent;

/// <summary>整套课表创建草稿中需要新建的科目。</summary>
public sealed class WeeklyTimetableSubjectDraft
{
    public Guid Id { get; init; }

    public string Name { get; init; }
}

/// <summary>整套课表创建草稿中的一个上课日课表。</summary>
public sealed class WeeklyTimetablePlanDraft
{
    public Guid Id { get; init; }

    public string Name { get; init; }

    public int WeekDay { get; init; }

    public string WeekDayName { get; init; }

    public List<Guid> SubjectIds { get; init; } = new();
}

/// <summary>
/// 经完整校验、尚未写入档案的「周课表」草稿：一个新时间表 + 多个上课日课表 + 需要新建的科目。
/// 生成草稿不改动档案，调用 <see cref="ToolCatalog.ApplyWeeklyTimetableDraft"/> 才一次写入。
/// </summary>
public sealed class WeeklyTimetableDraft
{
    public string LayoutName { get; init; }

    public Guid LayoutId { get; init; }

    public TimeLayout Layout { get; init; }

    public int ItemCount { get; init; }

    public int ClassCount { get; init; }

    public Guid GroupId { get; init; }

    public string GroupName { get; init; }

    public bool Enabled { get; init; }

    public IReadOnlyList<WeeklyTimetableSubjectDraft> NewSubjects { get; init; } = Array.Empty<WeeklyTimetableSubjectDraft>();

    public IReadOnlyList<WeeklyTimetablePlanDraft> Plans { get; init; } = Array.Empty<WeeklyTimetablePlanDraft>();
}

public sealed partial class ToolCatalog
{
    /// <summary>
    /// 校验「周课表」参数并生成草稿（不修改档案）。图片识别后模型把时间表 items 与各天课程网格传给
    /// <c>create_weekly_timetable</c>，由这里统一校验节数、星期、重名科目与已有对象冲突。
    /// </summary>
    public static bool TryBuildWeeklyTimetableDraft(
        Profile profile,
        JsonElement args,
        out WeeklyTimetableDraft draft,
        out string error)
    {
        draft = null;
        error = null;
        if (profile is null)
        {
            error = "档案内容为空。";
            return false;
        }

        if (args.ValueKind != JsonValueKind.Object)
        {
            error = "参数必须是 JSON 对象。";
            return false;
        }

        var layoutName = JsonUtil.GetString(args, "layout_name")?.Trim();
        if (string.IsNullOrWhiteSpace(layoutName))
        {
            error = "缺少参数 layout_name（新时间表名称）。";
            return false;
        }

        if (profile.TimeLayouts.Values.Any(layout =>
                layout is not null && string.Equals(layout.Name, layoutName, StringComparison.OrdinalIgnoreCase)))
        {
            error = $"时间表「{layoutName}」已存在；新建请换一个名称，修改已有时间表请用 update_time_layout。";
            return false;
        }

        if (!args.TryGetProperty("items", out var itemsElement) || itemsElement.ValueKind != JsonValueKind.Array)
        {
            error = "缺少参数 items（全天时间点数组）。每项包含 start、end、type；type=0 上课、1 课间。";
            return false;
        }

        if (!TryReadProfileTimeLayoutItems(args, profile, out var items, out error))
        {
            return false;
        }

        if (items.Count == 0)
        {
            error = "items 不能为空；至少要包含一个 type=0 的上课时段。";
            return false;
        }

        var classCount = items.Count(item => item.TimeType == 0);
        if (classCount == 0)
        {
            error = "items 中没有 type=0 的上课时段；课表至少要有一节课。课间、大课间、午休请用 type=1。";
            return false;
        }

        if (!args.TryGetProperty("days", out var daysElement) || daysElement.ValueKind != JsonValueKind.Array)
        {
            error = "缺少参数 days（上课日数组）。每个上课日一项：{week_day,name,classes}。";
            return false;
        }

        if (daysElement.GetArrayLength() == 0)
        {
            error = "days 不能为空；有多少天有课就提供多少个上课日（一天一张课表）。";
            return false;
        }

        var autoCreateSubjects = !HasProfileAdminArg(args, "create_missing_subjects") ||
                                 JsonUtil.GetBool(args, "create_missing_subjects", true);
        var enabled = !HasProfileAdminArg(args, "enabled") || JsonUtil.GetBool(args, "enabled", true);

        Guid groupId;
        var groupText = JsonUtil.GetString(args, "group");
        if (!string.IsNullOrWhiteSpace(groupText))
        {
            if (!TryResolveProfileGroup(profile, groupText, out groupId, out error))
            {
                return false;
            }
        }
        else if (profile.ClassPlanGroups.ContainsKey(profile.SelectedClassPlanGroupId))
        {
            groupId = profile.SelectedClassPlanGroupId;
        }
        else
        {
            groupId = ClassPlanGroup.DefaultGroupGuid;
        }

        var newSubjects = new List<WeeklyTimetableSubjectDraft>();
        var newSubjectIds = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var plans = new List<WeeklyTimetablePlanDraft>();
        var usedWeekDays = new HashSet<int>();
        var usedPlanNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dayIndex = 0;

        foreach (var day in daysElement.EnumerateArray())
        {
            dayIndex++;
            if (day.ValueKind != JsonValueKind.Object)
            {
                error = $"days 第 {dayIndex} 项必须是对象（包含 week_day、name、classes）。";
                return false;
            }

            var weekDayText = JsonUtil.GetString(day, "week_day");
            if (!TryParseProfileWeekDay(weekDayText, out var weekDay))
            {
                error = $"days 第 {dayIndex} 项 week_day 非法；支持 1–5（周一至周五）、0/6（周日/周六）或 周一..周日 / mon..sun。";
                return false;
            }

            if (!usedWeekDays.Add(weekDay))
            {
                error = $"days 中 {ProfileWeekDayName(weekDay)} 出现了多次；每周的每一天只能有一张课表。";
                return false;
            }

            var planName = (JsonUtil.GetString(day, "name") ?? string.Empty).Trim();
            if (planName.Length == 0)
            {
                planName = ProfileWeekDayName(weekDay) + "课表";
            }

            if (profile.ClassPlans.Values.Any(plan =>
                    plan is not null && string.Equals(plan.Name, planName, StringComparison.OrdinalIgnoreCase)))
            {
                error = $"课表「{planName}」已存在；新建请换一个名称（例如加日期或“新”字），或改用 update_class_plan 修改已有课表。";
                return false;
            }

            if (!usedPlanNames.Add(planName))
            {
                error = $"days 中课表名称「{planName}」重复；每张课表要有不同的名称。";
                return false;
            }

            if (!day.TryGetProperty("classes", out var classesElement) || classesElement.ValueKind != JsonValueKind.Array)
            {
                error = $"days 第 {dayIndex} 项（{planName}）缺少 classes 数组；请按时间表 type=0 的先后顺序逐节给出科目名，空课给空字符串。";
                return false;
            }

            if (classesElement.GetArrayLength() != classCount)
            {
                error = $"days 第 {dayIndex} 项（{planName}）的 classes 有 {classesElement.GetArrayLength()} 个，但时间表有 {classCount} 个 type=0 上课节次；每个上课日必须逐节一一对应，不能多也不能少（空课也占一个位置）。";
                return false;
            }

            var subjectIds = new List<Guid>(classCount);
            var periodIndex = 0;
            foreach (var classElement in classesElement.EnumerateArray())
            {
                periodIndex++;
                if (classElement.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                {
                    error = $"days 第 {dayIndex} 项 classes 第 {periodIndex} 节必须是科目名字符串；空课填空字符串。";
                    return false;
                }

                var subjectText = classElement.ValueKind == JsonValueKind.Null ? null : classElement.GetString();
                var subjectId = ResolveProfileSubjectId(profile, subjectText, out var subjectError);
                if (subjectId.HasValue)
                {
                    subjectIds.Add(subjectId.Value);
                    continue;
                }

                if (!autoCreateSubjects || subjectError is null ||
                    !subjectError.StartsWith("档案里没有科目", StringComparison.Ordinal))
                {
                    error = $"days 第 {dayIndex} 项（{planName}）第 {periodIndex} 节：{subjectError}";
                    return false;
                }

                var newName = subjectText.Trim();
                if (newName.Length > 100)
                {
                    error = $"days 第 {dayIndex} 项（{planName}）第 {periodIndex} 节科目名过长：{newName.Substring(0, 30)}…";
                    return false;
                }

                if (!newSubjectIds.TryGetValue(newName, out var newId))
                {
                    newId = Guid.NewGuid();
                    newSubjectIds[newName] = newId;
                    newSubjects.Add(new WeeklyTimetableSubjectDraft { Id = newId, Name = newName });
                }

                subjectIds.Add(newId);
            }

            plans.Add(new WeeklyTimetablePlanDraft
            {
                Id = Guid.NewGuid(),
                Name = planName,
                WeekDay = weekDay,
                WeekDayName = ProfileWeekDayName(weekDay),
                SubjectIds = subjectIds
            });
        }

        var layoutId = Guid.NewGuid();
        var layout = new TimeLayout { Name = layoutName };
        foreach (var item in items)
        {
            layout.Layouts.Add(item);
        }

        draft = new WeeklyTimetableDraft
        {
            LayoutName = layoutName,
            LayoutId = layoutId,
            Layout = layout,
            ItemCount = items.Count,
            ClassCount = classCount,
            GroupId = groupId,
            GroupName = GetProfileGroupName(profile, groupId),
            Enabled = enabled,
            NewSubjects = newSubjects,
            Plans = plans
        };
        return true;
    }

    /// <summary>把已校验的整套课表草稿一次写入档案（不负责保存文件）。</summary>
    public static void ApplyWeeklyTimetableDraft(Profile profile, WeeklyTimetableDraft draft)
    {
        foreach (var subject in draft.NewSubjects)
        {
            profile.Subjects[subject.Id] = new Subject
            {
                Name = subject.Name,
                Initial = StringInfo.GetNextTextElement(subject.Name),
                TeacherName = string.Empty,
                IsOutDoor = false
            };
        }

        profile.TimeLayouts[draft.LayoutId] = draft.Layout;
        foreach (var planDraft in draft.Plans)
        {
            profile.ClassPlans[planDraft.Id] = new ClassPlan
            {
                Name = planDraft.Name,
                TimeLayoutId = draft.LayoutId,
                IsEnabled = draft.Enabled,
                AssociatedGroup = draft.GroupId,
                TimeRule = new TimeRule
                {
                    WeekDay = planDraft.WeekDay,
                    WeekCountDiv = 0,
                    WeekCountDivTotal = 2
                }
            };
        }

        // 与单步 create_class_plan 一样：先刷新时间表/课表内部引用，再按节次写入科目。
        RefreshProfileWiring(profile);
        foreach (var planDraft in draft.Plans)
        {
            ApplyProfileClassSubjects(profile.ClassPlans[planDraft.Id], planDraft.SubjectIds);
        }
    }

    /// <summary>保存失败时把本次新增的科目、时间表、课表从内存档案移除，避免留下半成品。</summary>
    public static void RemoveWeeklyTimetableDraft(Profile profile, WeeklyTimetableDraft draft)
    {
        if (profile is null || draft is null)
        {
            return;
        }

        foreach (var plan in draft.Plans)
        {
            profile.ClassPlans.Remove(plan.Id);
        }

        profile.TimeLayouts.Remove(draft.LayoutId);
        foreach (var subject in draft.NewSubjects)
        {
            profile.Subjects.Remove(subject.Id);
        }

        try
        {
            RefreshProfileWiring(profile);
        }
        catch
        {
            // 回滚时刷新引用失败不影响把错误如实返回给调用方。
        }
    }

    private static Task<ToolOutcome> CreateWeeklyTimetableAdminAsync(JsonElement args, CancellationToken cancellationToken)
    {
        if (!TryResolveProfileEditContext(JsonUtil.GetString(args, "profile"), out var context, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        if (!TryBuildWeeklyTimetableDraft(context.Profile, args, out var draft, out error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        if (!ExecuteProfileEdit(context, () => ApplyWeeklyTimetableDraft(context.Profile, draft), out error))
        {
            RemoveWeeklyTimetableDraft(context.Profile, draft);
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            profile = context.FileName,
            layoutId = draft.LayoutId,
            layoutName = draft.LayoutName,
            itemCount = draft.ItemCount,
            classCount = draft.ClassCount,
            groupId = draft.GroupId,
            group = draft.GroupName,
            enabled = draft.Enabled,
            createdSubjects = draft.NewSubjects.Select(subject => new
            {
                id = subject.Id,
                name = subject.Name
            }).ToList(),
            createdPlans = draft.Plans.Select(plan => new
            {
                id = plan.Id,
                name = plan.Name,
                weekDay = plan.WeekDay,
                weekDayName = plan.WeekDayName,
                classCount = plan.SubjectIds.Count
            }).ToList(),
            message = $"已新建时间表「{draft.LayoutName}」（{draft.ItemCount} 个时间点、{draft.ClassCount} 节课）和 {draft.Plans.Count} 张课表；自动新建科目 {draft.NewSubjects.Count} 个。已保存到档案 {context.FileName}。"
        })));
    }
}
