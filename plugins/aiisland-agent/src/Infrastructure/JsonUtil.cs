using System.Text.Encodings.Web;
using System.Text.Json;

namespace AIIsland.Agent.Infrastructure;

/// <summary>统一的 JSON 序列化与参数读取工具。</summary>
internal static class JsonUtil
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    public static string Serialize(object value) => JsonSerializer.Serialize(value, Options);

    public static string GetString(JsonElement args, string name, string fallback = null)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null or JsonValueKind.Undefined => fallback,
            _ => value.ToString()
        };
    }

    public static bool GetBool(JsonElement args, string name, bool fallback = false)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => bool.TryParse(value.GetString(), out var parsed) && parsed,
            JsonValueKind.Number => value.TryGetInt32(out var number) && number != 0,
            _ => fallback
        };
    }

    public static TimeSpan? GetTimeSpan(JsonElement args, string name)
    {
        var text = GetString(args, name);
        return TimeSpan.TryParse(text, out var value) ? value : null;
    }
}
