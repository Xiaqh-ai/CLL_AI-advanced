using System.Text.Json;
using AIIsland.Agent.Infrastructure;
using ClassIsland.Shared.Models.Profile;

namespace AIIsland.Agent.Agent;

/// <summary>课表编辑工具：修改某节课的科目、调换两节课。</summary>
public sealed partial class ToolCatalog
{
    private static void AddTimetableEditTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "set_lesson_subject",
            "修改某个课表中第 N 节课的科目（只改这一节课，随后保存档案）。",
            "{\"plan\":\"周三课表\",\"period\":3,\"subject\":\"数学\"}",
            true,
            SetLessonSubjectAsync));

        tools.Add(new AgentTool(
            "swap_lessons",
            "调换某个课表中两节课的科目（例如把第 2 节和第 3 节对调）。",
            "{\"plan\":\"周三课表\",\"period_a\":2,\"period_b\":3}",
            true,
            SwapLessonsAsync));
    }

    private static Task<ToolOutcome> SetLessonSubjectAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var planName = JsonUtil.GetString(args, "plan");
        var subjectName = JsonUtil.GetString(args, "subject");
        var period = ReadPeriod(args, "period");

        if (string.IsNullOrWhiteSpace(planName))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 plan（课表名称或 ID）"));
        }

        if (string.IsNullOrWhiteSpace(subjectName))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 subject（科目名称）"));
        }

        if (period is null)
        {
            return Task.FromResult(ToolOutcome.Fail("缺少或非法的参数 period（第几节课，从 1 开始）"));
        }

        var profileService = ClassIslandBridge.Profile;
        var profile = profileService?.Profile;
        if (profile is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 档案服务尚未就绪"));
        }

        var plan = ResolveSinglePlan(profile, planName, out var planError);
        if (plan is null)
        {
            return Task.FromResult(ToolOutcome.Fail(planError));
        }

        var info = GetPeriod(plan, period.Value);
        if (info is null)
        {
            return Task.FromResult(ToolOutcome.Fail($"课表「{plan.Name}」没有第 {period.Value} 节课，共 {CountPeriods(plan)} 节。"));
        }

        var subjectId = ResolveSubjectIdByName(profile, subjectName, out var subjectError);
        if (subjectId is null)
        {
            return Task.FromResult(ToolOutcome.Fail(subjectError));
        }

        var oldSubject = info.SubjectId == Guid.Empty ? "（空）" : ResolveSubject(profile, info.SubjectId)?.Name;
        var newSubject = subjectId.Value == Guid.Empty
            ? "（空）"
            : ResolveSubject(profile, subjectId.Value)?.Name;

        UiThread.Run(() =>
        {
            info.SubjectId = subjectId.Value;
            info.IsChangedClass = true;
            profileService.SaveProfile();
        });

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            plan = plan.Name,
            period = period.Value,
            oldSubject,
            newSubject,
            message = "已修改并保存档案，ClassIsland 刷新课表后生效。"
        })));
    }

    private static Task<ToolOutcome> SwapLessonsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var planName = JsonUtil.GetString(args, "plan");
        var periodA = ReadPeriod(args, "period_a");
        var periodB = ReadPeriod(args, "period_b");

        if (string.IsNullOrWhiteSpace(planName))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 plan（课表名称或 ID）"));
        }

        if (periodA is null || periodB is null)
        {
            return Task.FromResult(ToolOutcome.Fail("缺少或非法的参数 period_a / period_b"));
        }

        if (periodA == periodB)
        {
            return Task.FromResult(ToolOutcome.Fail("两节课的节次相同，不需要调换"));
        }

        var profileService = ClassIslandBridge.Profile;
        var profile = profileService?.Profile;
        if (profile is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 档案服务尚未就绪"));
        }

        var plan = ResolveSinglePlan(profile, planName, out var planError);
        if (plan is null)
        {
            return Task.FromResult(ToolOutcome.Fail(planError));
        }

        var a = GetPeriod(plan, periodA.Value);
        var b = GetPeriod(plan, periodB.Value);
        if (a is null || b is null)
        {
            return Task.FromResult(ToolOutcome.Fail($"课表「{plan.Name}」共 {CountPeriods(plan)} 节课，无法调换第 {periodA} / {periodB} 节。"));
        }

        var subjectA = ResolveSubject(profile, a.SubjectId)?.Name;
        var subjectB = ResolveSubject(profile, b.SubjectId)?.Name;

        UiThread.Run(() =>
        {
            (a.SubjectId, b.SubjectId) = (b.SubjectId, a.SubjectId);
            a.IsChangedClass = true;
            b.IsChangedClass = true;
            profileService.SaveProfile();
        });

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            plan = plan.Name,
            periodA = periodA.Value,
            periodB = periodB.Value,
            subjectA,
            subjectB,
            message = "已调换并保存档案，ClassIsland 刷新课表后生效。"
        })));
    }

    private static int? ReadPeriod(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var element))
        {
            return null;
        }

        return element.ValueKind switch
        {
            JsonValueKind.Number when element.TryGetInt32(out var number) => number >= 1 ? number : null,
            JsonValueKind.String when int.TryParse(element.GetString(), out var parsed) => parsed >= 1 ? parsed : null,
            _ => null
        };
    }

    private static ClassPlan ResolveSinglePlan(Profile profile, string nameOrId, out string error)
    {
        var matches = FindClassPlans(profile, nameOrId.Trim());
        if (matches.Count == 1)
        {
            error = null;
            return matches[0];
        }

        if (matches.Count == 0)
        {
            var available = string.Join("、", profile.ClassPlans.Values.Where(p => p is not null).Select(p => p.Name));
            error = $"没有找到名称或 ID 包含「{nameOrId}」的课表。可用：{available}";
            return null;
        }

        error = $"「{nameOrId}」匹配到多个课表：{string.Join("、", matches.Select(p => p.Name))}，请给出更精确的名称。";
        return null;
    }

    private static List<ClassInfo> OrderedPeriods(ClassPlan plan)
    {
        // 不能过滤 IsEmpty：空课（自习/无科目）同样占一个节次，否则“第 N 节”会错位。
        return plan.Classes
            .Where(info => info is not null)
            .OrderBy(info => info.Index)
            .ToList();
    }

    private static ClassInfo GetPeriod(ClassPlan plan, int period)
    {
        var ordered = OrderedPeriods(plan);
        return period >= 1 && period <= ordered.Count ? ordered[period - 1] : null;
    }

    private static int CountPeriods(ClassPlan plan) => OrderedPeriods(plan).Count;

    private static Guid? ResolveSubjectIdByName(Profile profile, string name, out string error)
    {
        var trimmed = name.Trim();

        // “空课”在 ClassIsland 里用 Guid.Empty 表示。
        if (trimmed is "空" or "空课" or "无" or "清空" or "-")
        {
            error = null;
            return Guid.Empty;
        }

        var exact = profile.Subjects
            .Where(pair => pair.Value is not null)
            .Where(pair => string.Equals(pair.Value.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (exact.Count == 1)
        {
            error = null;
            return exact[0].Key;
        }

        var fuzzy = profile.Subjects
            .Where(pair => pair.Value is not null && !string.IsNullOrWhiteSpace(pair.Value.Name))
            .Where(pair => pair.Value.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (fuzzy.Count == 1)
        {
            error = null;
            return fuzzy[0].Key;
        }

        var available = string.Join("、", profile.Subjects.Values.Where(s => s is not null).Select(s => s.Name));
        error = fuzzy.Count == 0
            ? $"档案里没有科目「{trimmed}」。可用科目：{available}"
            : $"「{trimmed}」匹配到多个科目：{string.Join("、", fuzzy.Select(p => p.Value.Name))}，请写全名。";
        return null;
    }
}
