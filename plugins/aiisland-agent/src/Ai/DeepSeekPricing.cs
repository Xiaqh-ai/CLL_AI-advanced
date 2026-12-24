namespace AIIsland.Agent.Ai;

/// <summary>
/// DeepSeek 官方 API 的 token 计价规则（人民币，元 / 百万 tokens）。
/// 价格来源：https://api-docs.deepseek.com/zh-cn/quick_start/pricing/
/// 取价日期：2026-12-18。DeepSeek 保留调整价格的权利；价格变更时需要更新本类。
/// 空闲时段价格为高峰时段的一半；高峰时段为北京时间周一至周五（不含法定节假日）
/// 09:00–12:00、14:00–18:00；周末与法定节假日全天为空闲时段。
/// </summary>
public static class DeepSeekPricing
{
    public const string PriceVersion = "2026-12-18";
    public const string SourceUrl = "https://api-docs.deepseek.com/zh-cn/quick_start/pricing/";

    private static readonly TimeSpan PeakMorningStart = new(9, 0, 0);
    private static readonly TimeSpan PeakMorningEnd = new(12, 0, 0);
    private static readonly TimeSpan PeakAfternoonStart = new(14, 0, 0);
    private static readonly TimeSpan PeakAfternoonEnd = new(18, 0, 0);
    private static readonly TimeSpan BeijingOffset = TimeSpan.FromHours(8);

    public sealed record ModelRates(string Label, decimal PeakCacheHit, decimal PeakCacheMiss, decimal PeakOutput);

    private static readonly ModelRates FlashRates = new("deepseek-flash", 0.04m, 2m, 8m);
    private static readonly ModelRates ProRates = new("deepseek-v4-pro", 0.30m, 9m, 27m);

    /// <summary>
    /// 仅对 DeepSeek 官方接口计价，避免把官方价格错误套用到价格不同的第三方网关。
    /// </summary>
    public static bool IsOfficialEndpoint(string endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint) ||
            !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Host, "api.deepseek.com", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 识别当前官方页面列出的模型及仍可调用的旧 Flash 模型名。
    /// deepseek-v4-flash / deepseek-v4-flash-vision-exp 由 V4.1 Flash 提供服务，按 Flash 价格计费。
    /// </summary>
    public static bool TryGetModelRates(string model, out ModelRates rates)
    {
        rates = null;
        var key = (model ?? string.Empty).Trim().ToLowerInvariant();
        switch (key)
        {
            case "deepseek-flash":
            case "deepseek-v4-flash":
            case "deepseek-v4-flash-vision-exp":
                rates = FlashRates;
                return true;
            case "deepseek-v4-pro":
                rates = ProRates;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// 按北京时间判断是否处于高峰时段。周末和 2026–2027 年法定节假日全天为空闲时段。
    /// </summary>
    public static bool IsPeakTime(DateTimeOffset time)
    {
        var beijing = time.ToOffset(BeijingOffset);
        if (beijing.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            return false;
        }

        if (IsHoliday(DateOnly.FromDateTime(beijing.DateTime)))
        {
            return false;
        }

        var clock = beijing.TimeOfDay;
        return (clock >= PeakMorningStart && clock < PeakMorningEnd) ||
               (clock >= PeakAfternoonStart && clock < PeakAfternoonEnd);
    }

    /// <summary>
    /// 中国法定节假日日期（含调休放假日；调休上班的周末仍按周末计空闲时段）。
    /// 2026 年依据国办发明电〔2025〕7 号，2027 年依据国办发明电〔2026〕10 号。
    /// </summary>
    public static bool IsHoliday(DateOnly date)
    {
        return Holidays.Contains(date);
    }

    /// <summary>
    /// 计算单次 API 调用的费用（未四舍五入）。返回 null 表示：
    /// 非 DeepSeek 官方接口、未识别模型、或接口没有返回任何 token 用量。
    /// </summary>
    public static decimal? CalculateCost(
        string endpoint,
        string model,
        long promptTokens,
        long cacheHitTokens,
        long cacheMissTokens,
        long completionTokens,
        DateTimeOffset at)
    {
        if (!IsOfficialEndpoint(endpoint) || !TryGetModelRates(model, out var rates))
        {
            return null;
        }

        var prompt = Math.Max(0, promptTokens);
        var hit = Math.Max(0, cacheHitTokens);
        var miss = Math.Max(0, cacheMissTokens);
        var output = Math.Max(0, completionTokens);
        if (prompt == 0 && hit == 0 && miss == 0 && output == 0)
        {
            return null;
        }

        // 接口未返回缓存拆分时，输入全部按未命中计价；若 prompt_tokens 还有未归类的剩余量，
        // 也保守按未命中计价，避免少算费用。
        if (hit + miss == 0)
        {
            miss = prompt;
        }
        else if (prompt > hit + miss)
        {
            miss += prompt - hit - miss;
        }

        var factor = IsPeakTime(at) ? 1m : 0.5m;
        return (hit * rates.PeakCacheHit + miss * rates.PeakCacheMiss + output * rates.PeakOutput) *
               factor / 1_000_000m;
    }

    private static readonly HashSet<DateOnly> Holidays = BuildHolidays();

    private static HashSet<DateOnly> BuildHolidays()
    {
        var dates = new HashSet<DateOnly>();
        AddRange(dates, 2026, 1, 1, 2026, 1, 3);   // 元旦
        AddRange(dates, 2026, 2, 15, 2026, 2, 23); // 春节
        AddRange(dates, 2026, 4, 4, 2026, 4, 6);   // 清明节
        AddRange(dates, 2026, 5, 1, 2026, 5, 5);   // 劳动节
        AddRange(dates, 2026, 6, 19, 2026, 6, 21); // 端午节
        AddRange(dates, 2026, 9, 25, 2026, 9, 27); // 中秋节
        AddRange(dates, 2026, 10, 1, 2026, 10, 7); // 国庆节

        AddRange(dates, 2027, 1, 1, 2027, 1, 3);   // 元旦
        AddRange(dates, 2027, 2, 5, 2027, 2, 13);  // 春节
        AddRange(dates, 2027, 4, 3, 2027, 4, 5);   // 清明节
        AddRange(dates, 2027, 5, 1, 2027, 5, 5);   // 劳动节
        AddRange(dates, 2027, 6, 9, 2027, 6, 9);   // 端午节
        AddRange(dates, 2027, 9, 15, 2027, 9, 15); // 中秋节
        AddRange(dates, 2027, 10, 1, 2027, 10, 7); // 国庆节
        return dates;
    }

    private static void AddRange(HashSet<DateOnly> dates, int y1, int m1, int d1, int y2, int m2, int d2)
    {
        var start = new DateOnly(y1, m1, d1);
        var end = new DateOnly(y2, m2, d2);
        for (var date = start; date <= end; date = date.AddDays(1))
        {
            dates.Add(date);
        }
    }
}
