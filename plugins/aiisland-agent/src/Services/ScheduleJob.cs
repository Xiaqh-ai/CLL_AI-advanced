using System.Globalization;
using System.Text.Json.Serialization;

namespace AIIsland.Agent.Services;

/// <summary>定时任务的触发规则类型。</summary>
public enum ScheduleKind
{
    /// <summary>只触发一次。</summary>
    Once,

    /// <summary>每天触发。</summary>
    Daily,

    /// <summary>每个工作日（周一至周五）触发。</summary>
    Weekdays,

    /// <summary>每周固定的一天触发。</summary>
    Weekly
}

/// <summary>
/// 一个 when 表达式解析后的调度规则。
/// 支持 <c>once 2026-12-20 08:00</c>、<c>daily 07:20</c>、<c>weekdays 07:20</c>、
/// <c>weekly mon 16:30</c>；类型也可写 <c>一次</c> / <c>每天</c> / <c>工作日</c> / <c>每周</c>，
/// 星期可写 <c>mon..sun</c>、<c>monday..sunday</c> 或 <c>周一..周日</c>。
/// 所有时刻都按本机本地时间解释。
/// </summary>
public sealed class ScheduleSpec
{
    private static readonly string[] DateTimeFormats =
    {
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-dd H:mm",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd H:mm:ss",
        "yyyy/M/d HH:mm",
        "yyyy/M/d H:mm",
        "yyyy/M/d HH:mm:ss",
        "yyyy/M/d H:mm:ss"
    };

    private static readonly string[] TimeFormats =
    {
        "H:mm",
        "HH:mm",
        "H:mm:ss",
        "HH:mm:ss"
    };

    private static readonly Dictionary<string, DayOfWeek> WeekdayAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mon"] = DayOfWeek.Monday,
        ["monday"] = DayOfWeek.Monday,
        ["周一"] = DayOfWeek.Monday,
        ["星期一"] = DayOfWeek.Monday,
        ["礼拜一"] = DayOfWeek.Monday,
        ["一"] = DayOfWeek.Monday,
        ["tue"] = DayOfWeek.Tuesday,
        ["tues"] = DayOfWeek.Tuesday,
        ["tuesday"] = DayOfWeek.Tuesday,
        ["周二"] = DayOfWeek.Tuesday,
        ["星期二"] = DayOfWeek.Tuesday,
        ["礼拜二"] = DayOfWeek.Tuesday,
        ["二"] = DayOfWeek.Tuesday,
        ["wed"] = DayOfWeek.Wednesday,
        ["wednesday"] = DayOfWeek.Wednesday,
        ["周三"] = DayOfWeek.Wednesday,
        ["星期三"] = DayOfWeek.Wednesday,
        ["礼拜三"] = DayOfWeek.Wednesday,
        ["三"] = DayOfWeek.Wednesday,
        ["thu"] = DayOfWeek.Thursday,
        ["thur"] = DayOfWeek.Thursday,
        ["thurs"] = DayOfWeek.Thursday,
        ["thursday"] = DayOfWeek.Thursday,
        ["周四"] = DayOfWeek.Thursday,
        ["星期四"] = DayOfWeek.Thursday,
        ["礼拜四"] = DayOfWeek.Thursday,
        ["四"] = DayOfWeek.Thursday,
        ["fri"] = DayOfWeek.Friday,
        ["friday"] = DayOfWeek.Friday,
        ["周五"] = DayOfWeek.Friday,
        ["星期五"] = DayOfWeek.Friday,
        ["礼拜五"] = DayOfWeek.Friday,
        ["五"] = DayOfWeek.Friday,
        ["sat"] = DayOfWeek.Saturday,
        ["saturday"] = DayOfWeek.Saturday,
        ["周六"] = DayOfWeek.Saturday,
        ["星期六"] = DayOfWeek.Saturday,
        ["礼拜六"] = DayOfWeek.Saturday,
        ["六"] = DayOfWeek.Saturday,
        ["sun"] = DayOfWeek.Sunday,
        ["sunday"] = DayOfWeek.Sunday,
        ["周日"] = DayOfWeek.Sunday,
        ["周天"] = DayOfWeek.Sunday,
        ["星期日"] = DayOfWeek.Sunday,
        ["星期天"] = DayOfWeek.Sunday,
        ["礼拜日"] = DayOfWeek.Sunday,
        ["礼拜天"] = DayOfWeek.Sunday,
        ["日"] = DayOfWeek.Sunday,
        ["天"] = DayOfWeek.Sunday
    };

    private ScheduleSpec()
    {
    }

    /// <summary>规则类型。</summary>
    public ScheduleKind Kind { get; private set; }

    /// <summary>每天（或每周固定那天）的触发时刻；<see cref="ScheduleKind.Once"/> 时不使用。</summary>
    public TimeSpan TimeOfDay { get; private set; }

    /// <summary>一次性任务的触发时间；其它类型时不使用。</summary>
    public DateTime OnceAt { get; private set; }

    /// <summary>每周触发时的星期；其它类型时不使用。</summary>
    public DayOfWeek Weekday { get; private set; }

    /// <summary>解析 when 表达式。失败时通过 <paramref name="error"/> 返回中文原因。</summary>
    public static bool TryParse(string when, out ScheduleSpec spec, out string error)
    {
        spec = null;
        error = null;

        if (string.IsNullOrWhiteSpace(when))
        {
            error = "when 不能为空。支持：once 2026-12-20 08:00、daily 07:20、weekdays 07:20、weekly mon 16:30";
            return false;
        }

        var text = string.Join(
            " ",
            when.Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));

        if (text.Length == 0)
        {
            error = "when 不能为空。";
            return false;
        }

        // 兼容「每周一 16:30」这类中文写法：去掉「每周」后按 weekly 解析。
        if (text.StartsWith("每周", StringComparison.Ordinal) && text.Length > 2)
        {
            text = "weekly " + text.Substring(2).Trim();
        }

        var parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var head = parts[0].ToLowerInvariant();
        var tail = parts.Length > 1 ? string.Join(" ", parts, 1, parts.Length - 1) : string.Empty;

        switch (head)
        {
            case "once":
            case "一次":
            case "单次":
            {
                if (!TryParseDateTime(tail, out var onceAt))
                {
                    error = $"无法解析 once 的时间「{tail}」，示例：once 2026-12-20 08:00";
                    return false;
                }

                spec = new ScheduleSpec
                {
                    Kind = ScheduleKind.Once,
                    OnceAt = onceAt
                };
                return true;
            }

            case "daily":
            case "每天":
            case "每日":
                return BuildTimeOfDaySpec(ScheduleKind.Daily, "daily", tail, out spec, out error);

            case "weekdays":
            case "工作日":
                return BuildTimeOfDaySpec(ScheduleKind.Weekdays, "weekdays", tail, out spec, out error);

            case "weekly":
            case "每周":
            {
                var weeklyParts = tail.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (weeklyParts.Length < 2)
                {
                    error = "weekly 需要「星期 + 时刻」，例如：weekly mon 16:30";
                    return false;
                }

                if (!TryParseWeekday(weeklyParts[0], out var weekday))
                {
                    error = $"无法识别的星期「{weeklyParts[0]}」，可用 mon..sun、monday..sunday 或 周一..周日";
                    return false;
                }

                var timeText = string.Join(" ", weeklyParts, 1, weeklyParts.Length - 1);
                if (!TryParseTime(timeText, out var time))
                {
                    error = $"无法解析时刻「{timeText}」，示例：weekly mon 16:30";
                    return false;
                }

                spec = new ScheduleSpec
                {
                    Kind = ScheduleKind.Weekly,
                    Weekday = weekday,
                    TimeOfDay = time
                };
                return true;
            }

            default:
                error = $"无法识别 when 的类型「{parts[0]}」。支持：once 2026-12-20 08:00、daily 07:20、" +
                        "weekdays 07:20、weekly mon 16:30（也可写 一次 / 每天 / 工作日 / 每周一）";
                return false;
        }
    }

    /// <summary>
    /// 计算下一次触发时间。
    /// </summary>
    /// <param name="after">起点：返回的时刻一定严格晚于它。</param>
    /// <param name="lastRun">上一次执行时间；不会早于它重复触发。一次性任务执行过后返回 null。</param>
    public DateTime? NextOccurrence(DateTime after, DateTime? lastRun)
    {
        // 已经执行过的时刻不再触发，因此起点取「起点」与「上次执行时间」中较晚的一个。
        var baseline = lastRun.HasValue && lastRun.Value > after ? lastRun.Value : after;

        switch (Kind)
        {
            case ScheduleKind.Once:
                if (lastRun.HasValue)
                {
                    return null;
                }

                return OnceAt > baseline ? OnceAt : (DateTime?)null;
            case ScheduleKind.Daily:
                return NextMatchingTime(baseline, null);
            case ScheduleKind.Weekdays:
                return NextMatchingTime(baseline, day => day != DayOfWeek.Saturday && day != DayOfWeek.Sunday);
            case ScheduleKind.Weekly:
                return NextMatchingTime(baseline, day => day == Weekday);
            default:
                return null;
        }
    }

    /// <summary>
    /// 判断任务是否落在 (now-window, now] 的触发窗口内。调度器在窗口内最多补触发一次，避免卡顿漏掉任务。
    /// </summary>
    public bool TryGetDue(DateTime now, DateTime? lastRun, TimeSpan window, out DateTime occurrence)
    {
        occurrence = default;
        if (window <= TimeSpan.Zero)
        {
            window = TimeSpan.FromMinutes(2);
        }

        var candidate = NextOccurrence(now - window, lastRun);
        if (candidate.HasValue && candidate.Value <= now)
        {
            occurrence = candidate.Value;
            return true;
        }

        return false;
    }

    /// <summary>规范化后的 when 文本，例如 <c>weekly mon 16:30</c>。</summary>
    public string Format()
    {
        return Kind switch
        {
            ScheduleKind.Once => "once " + OnceAt.ToString("yyyy-MM-dd HH:mm"),
            ScheduleKind.Daily => "daily " + TimeText(),
            ScheduleKind.Weekdays => "weekdays " + TimeText(),
            ScheduleKind.Weekly => "weekly " + WeekdayToken(Weekday) + " " + TimeText(),
            _ => string.Empty
        };
    }

    /// <summary>给用户看的中文描述，例如「每个工作日 07:20」。</summary>
    public string Describe()
    {
        return Kind switch
        {
            ScheduleKind.Once => OnceAt.ToString("yyyy-MM-dd HH:mm") + "（仅一次）",
            ScheduleKind.Daily => "每天 " + TimeText(),
            ScheduleKind.Weekdays => "每个工作日 " + TimeText(),
            ScheduleKind.Weekly => "每周" + WeekdayChinese(Weekday) + " " + TimeText(),
            _ => Format()
        };
    }

    private static bool BuildTimeOfDaySpec(
        ScheduleKind kind,
        string kindToken,
        string timeText,
        out ScheduleSpec spec,
        out string error)
    {
        spec = null;
        if (!TryParseTime(timeText, out var time))
        {
            error = $"无法解析时刻「{timeText}」，示例：{kindToken} 07:20";
            return false;
        }

        spec = new ScheduleSpec
        {
            Kind = kind,
            TimeOfDay = time
        };
        error = null;
        return true;
    }

    private DateTime? NextMatchingTime(DateTime baseline, Func<DayOfWeek, bool> filter)
    {
        var date = baseline.Date;
        for (var i = 0; i < 8; i++)
        {
            var candidate = date + TimeOfDay;
            if (candidate > baseline && (filter is null || filter(candidate.DayOfWeek)))
            {
                return candidate;
            }

            date = date.AddDays(1);
        }

        return null;
    }

    private static bool TryParseDateTime(string text, out DateTime value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        text = text.Trim();

        // 必须带时刻，避免「once 2026-12-20」被悄悄当成零点。
        if (!text.Contains(':'))
        {
            return false;
        }

        if (DateTime.TryParseExact(
                text,
                DateTimeFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out value))
        {
            return true;
        }

        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    private static bool TryParseTime(string text, out TimeSpan value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        text = text.Trim();

        if (DateTime.TryParseExact(
                text,
                TimeFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            value = parsed.TimeOfDay;
            return true;
        }

        // 兼容 730 / 0730 这类紧凑写法。
        if ((text.Length == 3 || text.Length == 4) && int.TryParse(text, out var compact))
        {
            var hour = compact / 100;
            var minute = compact % 100;
            if (hour >= 0 && hour <= 23 && minute >= 0 && minute <= 59)
            {
                value = new TimeSpan(hour, minute, 0);
                return true;
            }
        }

        return false;
    }

    private static bool TryParseWeekday(string text, out DayOfWeek value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return WeekdayAliases.TryGetValue(text.Trim(), out value);
    }

    private string TimeText()
    {
        return TimeOfDay.Seconds == 0 && TimeOfDay.Milliseconds == 0
            ? TimeOfDay.ToString(@"hh\:mm")
            : TimeOfDay.ToString(@"hh\:mm\:ss");
    }

    private static string WeekdayToken(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "mon",
        DayOfWeek.Tuesday => "tue",
        DayOfWeek.Wednesday => "wed",
        DayOfWeek.Thursday => "thu",
        DayOfWeek.Friday => "fri",
        DayOfWeek.Saturday => "sat",
        _ => "sun"
    };

    private static string WeekdayChinese(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "一",
        DayOfWeek.Tuesday => "二",
        DayOfWeek.Wednesday => "三",
        DayOfWeek.Thursday => "四",
        DayOfWeek.Friday => "五",
        DayOfWeek.Saturday => "六",
        _ => "日"
    };
}

/// <summary>
/// 一条定时任务，持久化在插件配置目录的 <c>schedules.json</c> 中。
/// </summary>
public sealed class ScheduleJob
{
    /// <summary>任务唯一标识（Guid 字符串）。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>任务名称，用于展示与按名称查找。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>规范化的 when 表达式，例如 <c>daily 07:20</c>。</summary>
    public string When { get; set; } = string.Empty;

    /// <summary>到点后交给 AI 执行的自然语言指令。</summary>
    public string Instruction { get; set; } = string.Empty;

    /// <summary>
    /// 可选：到点后直接运行的 SuperAutoIsland 项目 id。
    /// 非空时调度器会把该项目的行动提交给 ClassIsland，不再请求 AI。
    /// </summary>
    public string ProjectId { get; set; } = string.Empty;

    /// <summary>SuperAutoIsland 项目名称（用于列表展示，项目仍以 id 为准）。</summary>
    public string ProjectName { get; set; } = string.Empty;

    /// <summary>SuperAutoIsland 项目类型（用于列表展示）。</summary>
    public string ProjectType { get; set; } = string.Empty;

    /// <summary>可选：到点后要解释执行的 CASL 自动化脚本。</summary>
    public string CaslSource { get; set; } = string.Empty;

    /// <summary>是否直接运行 SuperAutoIsland 项目而不是让 AI 执行指令。</summary>
    [JsonIgnore]
    public bool RunsSaiProject => !string.IsNullOrWhiteSpace(ProjectId);

    /// <summary>是否直接解释执行 CASL 脚本而不是让 AI 执行指令。</summary>
    [JsonIgnore]
    public bool RunsCaslScript => !string.IsNullOrWhiteSpace(CaslSource);

    /// <summary>执行结果是否让 ClassIsland 语音朗读。</summary>
    public bool Speak { get; set; }

    /// <summary>是否启用。一次性任务执行后会自动置为 false。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>创建时间。</summary>
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    /// <summary>最近一次执行时间；从未执行时为 null。</summary>
    public DateTime? LastRunAt { get; set; }

    /// <summary>解析后的调度规则；when 非法时为 null。不参与 JSON 序列化。</summary>
    [JsonIgnore]
    public ScheduleSpec Spec => TryParseWhen(When, out var spec, out _) ? spec : null;

    /// <summary>计算下一次触发时间；已经不会再触发时返回 null。</summary>
    public DateTime? NextOccurrence(DateTime now)
    {
        return Spec?.NextOccurrence(now, LastRunAt);
    }

    /// <summary>解析 when 表达式。</summary>
    public static bool TryParseWhen(string when, out ScheduleSpec spec, out string error)
    {
        return ScheduleSpec.TryParse(when, out spec, out error);
    }
}
