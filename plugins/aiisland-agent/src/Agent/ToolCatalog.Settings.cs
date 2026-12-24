using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using AIIsland.Agent.Infrastructure;
using ClassIsland.Models;

namespace AIIsland.Agent.Agent;

/// <summary>
/// ClassIsland 设置的读写。现在允许模型操作 Settings 上的全部公开设置项：
/// 标量（bool / 数字 / 字符串 / 枚举 / 日期 / 时间跨度 / GUID / 可空类型）可以直接 set_setting；
/// 集合、字典等复杂类型会在 list_settings 里标记为不可直接修改，并说明原因。
/// 所有公开设置项均可读写，不再限制写操作。
/// </summary>
public sealed partial class ToolCatalog
{
    private static void AddSettingsTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "list_settings",
            "列出 ClassIsland 的全部设置项（名称、类型、当前值；可写项标 writable=true），可用 keyword 按名称过滤。",
            "{\"keyword\":\"Notify\"}",
            false,
            ListSettingsAsync));

        tools.Add(new AgentTool(
            "set_setting",
            "修改任意一个可写的 ClassIsland 设置项（先 list_settings 确认名称与类型；枚举写名称或数字，日期写 ISO 字符串）。",
            "{\"name\":\"SpeechVolume\",\"value\":0.8}",
            true,
            SetSettingAsync));
    }

    private static Task<ToolOutcome> ListSettingsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var settings = ClassIslandBridge.Settings;
        if (settings is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 设置服务尚未就绪"));
        }

        var keyword = JsonUtil.GetString(args, "keyword");
        var items = new List<object>();

        foreach (var property in typeof(Settings).GetProperties(
                     BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(keyword) &&
                !property.Name.Contains(keyword.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            object value;
            try
            {
                value = property.GetValue(settings);
            }
            catch
            {
                continue;
            }

            var type = property.PropertyType;
            var isProtected = TryGetProtectedSettingHint(property.Name, out var protectedHint);
            items.Add(new
            {
                name = property.Name,
                type = TypeName(type),
                value = FormatValue(value),
                writable = IsWritable(property, type) && !isProtected,
                note = isProtected ? protectedHint : null
            });
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new { count = items.Count, settings = items })));
    }

    private static Task<ToolOutcome> SetSettingAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var name = JsonUtil.GetString(args, "name");
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 name（设置项名称）"));
        }

        if (!TryGetValueElement(args, out var valueElement))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 value"));
        }

        var settings = ClassIslandBridge.Settings;
        var settingsService = ClassIslandBridge.SettingsService;
        if (settings is null || settingsService is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 设置服务尚未就绪"));
        }

        var property = FindSettingProperty(name.Trim());
        if (property is null)
        {
            return Task.FromResult(ToolOutcome.Fail(
                $"ClassIsland 没有名为「{name}」的设置项，请先用 list_settings 查看全部设置名称。"));
        }

        if (!IsWritable(property, property.PropertyType))
        {
            return Task.FromResult(ToolOutcome.Fail(
                $"设置项「{property.Name}」的类型是 {TypeName(property.PropertyType)}，不能直接用单个值修改。"));
        }

        if (TryGetProtectedSettingHint(property.Name, out var protectedHint))
        {
            return Task.FromResult(ToolOutcome.Fail(protectedHint));
        }

        if (!TryConvert(valueElement, property.PropertyType, out var converted, out var error))
        {
            return Task.FromResult(ToolOutcome.Fail(error));
        }

        var oldValue = property.GetValue(settings);

        Exception failure = null;
        UiThread.Run(() =>
        {
            try
            {
                property.SetValue(settings, converted);
                settingsService.SaveSettings("AIIsland Agent：修改设置 " + property.Name);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        if (failure is not null)
        {
            return Task.FromResult(ToolOutcome.Fail("修改设置失败：" + failure.Message));
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            name = property.Name,
            oldValue = FormatValue(oldValue),
            newValue = FormatValue(property.GetValue(settings)),
            message = "设置已写入并保存；部分设置需要重启 ClassIsland 或稍后才能完全生效。"
        })));
    }

    private static PropertyInfo FindSettingProperty(string name)
    {
        return typeof(Settings)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .FirstOrDefault(property =>
                property.CanRead &&
                property.GetIndexParameters().Length == 0 &&
                string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsWritable(PropertyInfo property, Type type)
    {
        return property.SetMethod is not null &&
               property.SetMethod.IsPublic &&
               IsScalar(UnwrapNullable(type));
    }

    private static bool IsScalar(Type type)
    {
        if (type is null || type.IsEnum)
        {
            return type is not null;
        }

        return type == typeof(bool) ||
               type == typeof(int) ||
               type == typeof(long) ||
               type == typeof(short) ||
               type == typeof(byte) ||
               type == typeof(double) ||
               type == typeof(float) ||
               type == typeof(decimal) ||
               type == typeof(string) ||
               type == typeof(DateTime) ||
               type == typeof(DateTimeOffset) ||
               type == typeof(TimeSpan) ||
               type == typeof(Guid);
    }

    private static Type UnwrapNullable(Type type)
    {
        return Nullable.GetUnderlyingType(type) ?? type;
    }

    private static string TypeName(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null)
        {
            return TypeName(underlying) + "?";
        }

        if (type.IsEnum)
        {
            return type.Name;
        }

        if (type == typeof(bool)) return "bool";
        if (type == typeof(int)) return "int";
        if (type == typeof(long)) return "long";
        if (type == typeof(short)) return "short";
        if (type == typeof(byte)) return "byte";
        if (type == typeof(double)) return "double";
        if (type == typeof(float)) return "float";
        if (type == typeof(decimal)) return "decimal";
        if (type == typeof(string)) return "string";
        if (type == typeof(DateTime)) return "DateTime";
        if (type == typeof(DateTimeOffset)) return "DateTimeOffset";
        if (type == typeof(TimeSpan)) return "TimeSpan";
        if (type == typeof(Guid)) return "Guid";
        if (typeof(ICollection).IsAssignableFrom(type)) return "collection";
        if (typeof(IDictionary).IsAssignableFrom(type)) return "dictionary";
        return type.Name;
    }

    private static object FormatValue(object value)
    {
        if (value is null)
        {
            return null;
        }

        switch (value)
        {
            case string text:
                return text;
            case bool flag:
                return flag;
            case DateTime time:
                return time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            case DateTimeOffset offset:
                return offset.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
            case TimeSpan span:
                return span.ToString("c", CultureInfo.InvariantCulture);
            case Guid guid:
                return guid.ToString();
            case Enum enumValue:
                return enumValue.ToString();
            case int or long or short or byte or double or float or decimal:
                return value;
        }

        try
        {
            var json = JsonSerializer.Serialize(value);
            return json.Length <= 300 ? json : json.Substring(0, 300) + "…";
        }
        catch
        {
            return value.ToString();
        }
    }

    private static bool TryGetValueElement(JsonElement args, out JsonElement value)
    {
        value = default;
        return args.ValueKind == JsonValueKind.Object && args.TryGetProperty("value", out value);
    }

    private static bool TryConvert(JsonElement value, Type targetType, out object result, out string error)
    {
        result = null;
        error = null;

        var underlying = Nullable.GetUnderlyingType(targetType);
        var nullable = underlying is not null;
        var target = underlying ?? targetType;

        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            if (nullable || !target.IsValueType)
            {
                result = null;
                return true;
            }

            error = "该设置项不能为空";
            return false;
        }

        if (target.IsEnum)
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var enumNumber))
            {
                try
                {
                    result = Enum.ToObject(target, enumNumber);
                    return true;
                }
                catch (Exception ex)
                {
                    error = "枚举值不合法：" + ex.Message;
                    return false;
                }
            }

            var enumText = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
            if (!string.IsNullOrWhiteSpace(enumText) &&
                Enum.TryParse(target, enumText.Trim(), true, out var enumValue))
            {
                result = enumValue;
                return true;
            }

            error = $"值必须是 {target.Name} 的枚举名称或数字，例如：{string.Join(" / ", Enum.GetNames(target).Take(8))}";
            return false;
        }

        if (target == typeof(string))
        {
            result = value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
            return true;
        }

        if (target == typeof(bool))
        {
            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                result = value.GetBoolean();
                return true;
            }

            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            {
                result = number != 0;
                return true;
            }

            var text = (value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText())?.Trim();
            switch (text)
            {
                case "1":
                case "true":
                case "True":
                case "真":
                case "是":
                case "开":
                case "开启":
                case "启用":
                    result = true;
                    return true;
                case "0":
                case "false":
                case "False":
                case "假":
                case "否":
                case "关":
                case "关闭":
                case "停用":
                    result = false;
                    return true;
            }

            error = "值必须是 true/false（或 开/关、启用/停用）";
            return false;
        }

        if (target == typeof(DateTime))
        {
            var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
            {
                result = parsed;
                return true;
            }

            error = "值必须是日期时间字符串，例如 2026-12-20T08:00:00";
            return false;
        }

        if (target == typeof(DateTimeOffset))
        {
            var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
            if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
            {
                result = parsed;
                return true;
            }

            error = "值必须是日期时间字符串，例如 2026-12-20T08:00:00+08:00";
            return false;
        }

        if (target == typeof(TimeSpan))
        {
            var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
            if (TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out var parsed))
            {
                result = parsed;
                return true;
            }

            error = "值必须是时间跨度字符串，例如 00:05:00";
            return false;
        }

        if (target == typeof(Guid))
        {
            var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
            if (Guid.TryParse(text, out var parsed))
            {
                result = parsed;
                return true;
            }

            error = "值必须是 GUID 字符串";
            return false;
        }

        if (target == typeof(int) || target == typeof(long) || target == typeof(short) || target == typeof(byte) ||
            target == typeof(double) || target == typeof(float) || target == typeof(decimal))
        {
            var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
            if (value.ValueKind == JsonValueKind.Number || value.ValueKind == JsonValueKind.String)
            {
                try
                {
                    result = Convert.ChangeType(text, target, CultureInfo.InvariantCulture);
                    return true;
                }
                catch (Exception ex)
                {
                    error = $"值无法转换为 {target.Name}：{ex.Message}";
                    return false;
                }
            }

            error = $"值必须是 {target.Name} 类型的数字";
            return false;
        }

        error = "不支持直接修改类型为 " + TypeName(target) + " 的设置项";
        return false;
    }
}
