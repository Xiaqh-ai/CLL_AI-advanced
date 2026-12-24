using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassIsland.Shared;

namespace AIIsland.Agent.Infrastructure;

/// <summary>
/// 读取 SuperAutoIsland Blockly 中由插件注册的额外积木（例如 SuperAutoIsland、ExtraIsland 类别）。
/// 通过反射读取当前已加载 SAI 服务器里的 <c>ExtraBlocks</c>，兼容旧版 SAI。
/// </summary>
internal static class SuperAutoIslandBlocksBridge
{
    public sealed record BlockFieldInfo(
        string Name,
        string Label,
        string Type,
        object DefaultValue,
        List<(string Label, string Value)> Options,
        string DynamicDropdownId);

    public sealed record BlockInfo(
        string Category,
        string Kind,
        string Id,
        string Name,
        List<BlockFieldInfo> Fields,
        bool DropdownUseNumbers);

    public sealed record BlockListResult(bool Success, List<BlockInfo> Blocks, string Error);

    public static BlockListResult ListExtraBlocks()
    {
        try
        {
            return UiThread.Invoke(ListExtraBlocksCore);
        }
        catch (Exception ex)
        {
            return new BlockListResult(false, new List<BlockInfo>(), ex.Message);
        }
    }

    private static BlockListResult ListExtraBlocksCore()
    {
        if (!SuperAutoIslandBridge.TryGetAssembly(out var assembly))
        {
            return new BlockListResult(false, new List<BlockInfo>(),
                "SuperAutoIsland 插件未加载（未安装、被禁用，或尚未完成启动）。");
        }

        var interfaceType = assembly.GetType("SuperAutoIsland.Interface.Services.ISaiServer", throwOnError: false) ??
                            AppDomain.CurrentDomain.GetAssemblies()
                                .Select(item => item.GetType(
                                    "SuperAutoIsland.Interface.Services.ISaiServer",
                                    throwOnError: false))
                                .FirstOrDefault(type => type is not null);
        if (interfaceType is null)
        {
            return new BlockListResult(false, new List<BlockInfo>(),
                "当前 SuperAutoIsland 版本没有 ISaiServer 接口，无法读取额外 Blockly 积木。");
        }

        var services = IAppHost.Host?.Services;
        var service = services?.GetService(interfaceType);
        if (service is null)
        {
            return new BlockListResult(false, new List<BlockInfo>(),
                "SuperAutoIsland 的积木服务尚未就绪。");
        }

        var server = service.GetType()
            .GetField("_instance", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(service) ?? service;
        var extraBlocks = server.GetType()
            .GetField("ExtraBlocks", BindingFlags.Instance | BindingFlags.Public)
            ?.GetValue(server) as IDictionary;
        if (extraBlocks is null)
        {
            return new BlockListResult(false, new List<BlockInfo>(),
                "当前 SuperAutoIsland 版本没有 ExtraBlocks，无法读取额外 Blockly 积木。");
        }

        var result = new List<BlockInfo>();
        foreach (DictionaryEntry categoryEntry in extraBlocks)
        {
            var category = categoryEntry.Key?.ToString();
            if (string.IsNullOrWhiteSpace(category))
            {
                continue;
            }

            var registerData = categoryEntry.Value;
            if (registerData is null)
            {
                continue;
            }

            AddBlocks(result, category, "action", ReadBlocks(registerData, "Actions"));
            AddBlocks(result, category, "rule", ReadBlocks(registerData, "Rules"));
            AddBlocks(result, category, "data", ReadBlocks(registerData, "Data"));
        }

        return new BlockListResult(true, result, null);
    }

    private static IEnumerable<object> ReadBlocks(object registerData, string propertyName)
    {
        try
        {
            return (registerData.GetType()
                .GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance)
                ?.GetValue(registerData) as IEnumerable)
                ?.Cast<object>()
                .Where(item => item is not null)
                .ToList() ?? new List<object>();
        }
        catch
        {
            return Array.Empty<object>();
        }
    }

    private static void AddBlocks(List<BlockInfo> target, string category, string kind, IEnumerable<object> blocks)
    {
        foreach (var block in blocks)
        {
            try
            {
                var type = block.GetType();
                var id = type.GetProperty("Id")?.GetValue(block) as string;
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var name = type.GetProperty("Name")?.GetValue(block) as string ?? id;
                var useNumbers = type.GetProperty("DropdownUseNumbers")?.GetValue(block) as bool? ?? false;
                var fields = new List<BlockFieldInfo>();
                if (type.GetProperty("Args")?.GetValue(block) is IDictionary args)
                {
                    foreach (DictionaryEntry entry in args)
                    {
                        var key = entry.Key?.ToString();
                        if (string.IsNullOrWhiteSpace(key) || entry.Value is null)
                        {
                            continue;
                        }

                        var arg = entry.Value;
                        var argType = arg.GetType();
                        var label = argType.GetProperty("Name")?.GetValue(arg) as string ?? key;
                        var metaType = argType.GetProperty("Type")?.GetValue(arg)?.ToString()?.ToLowerInvariant() ?? "text";
                        if (metaType == "dummy")
                        {
                            continue;
                        }

                        var defaultValue = argType.GetProperty("DefaultValue")?.GetValue(arg);
                        var dynamicId = argType.GetProperty("Id")?.GetValue(arg) as string;
                        var options = ReadOptions(argType.GetProperty("Options")?.GetValue(arg));
                        fields.Add(new BlockFieldInfo(key, label, metaType, defaultValue, options, dynamicId));
                    }
                }

                target.Add(new BlockInfo(category, kind, id, name, fields, useNumbers));
            }
            catch
            {
                // 单个积木读取失败不影响其他积木。
            }
        }
    }

    private static List<(string Label, string Value)> ReadOptions(object raw)
    {
        var result = new List<(string Label, string Value)>();
        if (raw is not IEnumerable options)
        {
            return result;
        }

        foreach (var option in options)
        {
            if (option is ITuple { Length: >= 2 } tuple)
            {
                result.Add((
                    tuple[0]?.ToString() ?? string.Empty,
                    tuple[1]?.ToString() ?? string.Empty));
            }
        }

        return result;
    }
}
