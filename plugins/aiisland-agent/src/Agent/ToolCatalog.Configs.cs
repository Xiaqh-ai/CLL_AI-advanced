using System.Text.Json;
using AIIsland.Agent.Infrastructure;
using ClassIsland.Services;

namespace AIIsland.Agent.Agent;

/// <summary>
/// 课表档案（Profiles）与主界面组件配置（ComponentLayouts）的安全切换工具。
/// 这两类设置指向磁盘上的文件；如果直接通过 set_setting 改成不存在的名字，
/// ClassIsland 会新建一个空档案/空配置，看起来就像课表或组件被清空了。
/// </summary>
public sealed partial class ToolCatalog
{
    private static void AddConfigTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "list_profiles",
            "列出可用的课表档案（Profiles 下的 *.json）以及当前正在使用的档案。切换档案用 switch_profile，不要用 set_setting 改 SelectedProfile。",
            "{}",
            false,
            ListProfilesAsync));

        tools.Add(new AgentTool(
            "switch_profile",
            "切换课表档案到已存在的档案（只换当前使用哪个档案，不改档案内容；不是组件配置）。",
            "{\"name\":\"Default.json\"}",
            true,
            SwitchProfileAsync));

        tools.Add(new AgentTool(
            "list_component_configs",
            "列出可用的主界面组件配置方案（ComponentLayouts 下的 *.json）和当前方案。" +
            "用户说「更改主界面布局 / 换主页布局 / 换桌面组件 / 换一套组件」时指的就是这里；组件配置不是课表档案。",
            "{}",
            false,
            ListComponentConfigsAsync));

        tools.Add(new AgentTool(
            "switch_component_config",
            "切换主界面组件配置方案到已存在的方案（只影响界面组件布局，不会改动课表、科目、时间表）。" +
            "用户说「更改主界面布局 / 换主页布局 / 换组件」时用本工具，不要用 switch_profile 或 set_setting。",
            "{\"name\":\"Default\"}",
            true,
            SwitchComponentConfigAsync));
    }

    private static Task<ToolOutcome> ListProfilesAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var profileService = ClassIslandBridge.Profile;
        if (profileService is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 档案服务尚未就绪"));
        }

        var directory = ProfileService.ProfilePath;
        var profiles = new List<string>();
        if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
        {
            profiles = Directory.GetFiles(directory, "*.json")
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrWhiteSpace(name) && !name.StartsWith('.'))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var currentPath = profileService.CurrentProfilePath;
        var current = ClassIslandBridge.Settings?.SelectedProfile;
        if (string.IsNullOrWhiteSpace(current) && !string.IsNullOrWhiteSpace(currentPath))
        {
            current = Path.GetFileName(currentPath);
        }
        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            current,
            profiles,
            hint = "切换课表档案用 switch_profile；新建/重命名/删除/编辑档案用 create_profile / rename_profile / delete_profile / get_profile 等工具。"
        })));
    }

    private static async Task<ToolOutcome> SwitchProfileAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var requested = JsonUtil.GetString(args, "name");
        if (string.IsNullOrWhiteSpace(requested))
        {
            return ToolOutcome.Fail("缺少参数 name（课表档案文件名，例如 Default.json）");
        }

        var profileService = ClassIslandBridge.Profile;
        var settingsService = ClassIslandBridge.SettingsService;
        var settings = settingsService?.Settings;
        if (profileService is null || settingsService is null || settings is null)
        {
            return ToolOutcome.Fail("ClassIsland 档案服务尚未就绪");
        }

        var directory = ProfileService.ProfilePath;
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return ToolOutcome.Fail("找不到课表档案目录");
        }

        var requestedName = requested.Trim();
        if (!requestedName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            requestedName += ".json";
        }

        var target = Directory.GetFiles(directory, "*.json")
            .Select(Path.GetFileName)
            .FirstOrDefault(name => string.Equals(name, requestedName, StringComparison.OrdinalIgnoreCase));

        if (target is null)
        {
            var available = string.Join("、", Directory.GetFiles(directory, "*.json")
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrWhiteSpace(name) && !name.StartsWith('.'))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
            return ToolOutcome.Fail($"课表档案「{requested}」不存在。可用档案：{available}");
        }

        var currentPath = profileService.CurrentProfilePath;
        var currentFile = ClassIslandBridge.Settings?.SelectedProfile;
        if (string.IsNullOrWhiteSpace(currentFile) && !string.IsNullOrWhiteSpace(currentPath))
        {
            currentFile = Path.GetFileName(currentPath);
        }
        if (string.Equals(currentFile, target, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(settings.SelectedProfile, target, StringComparison.OrdinalIgnoreCase))
        {
            return ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                profile = target,
                message = $"已经是当前课表档案：{target}"
            }));
        }

        try
        {
            var switched = false;
            Exception failure = null;
            UiThread.Run(() =>
            {
                try
                {
                    settings.SelectedProfile = target;
                    settingsService.SaveSettings("AIIsland Agent：切换课表档案 " + target);
                    switched = true;
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });

            if (failure is not null || !switched)
            {
                return ToolOutcome.Fail("切换课表档案失败：" + (failure?.Message ?? "设置未保存"));
            }

            if (profileService is ProfileService concrete)
            {
                await concrete.LoadProfileAsync();
            }

            var profile = profileService.Profile;
            return ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                profile = target,
                classPlans = profile?.ClassPlans?.Count ?? 0,
                timeLayouts = profile?.TimeLayouts?.Count ?? 0,
                subjects = profile?.Subjects?.Count ?? 0,
                message = "课表档案已切换。"
            }));
        }
        catch (Exception ex)
        {
            return ToolOutcome.Fail("切换课表档案失败：" + ex.Message);
        }
    }

    private static Task<ToolOutcome> ListComponentConfigsAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var components = ClassIslandBridge.Components;
        if (components is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 组件服务尚未就绪"));
        }

        try
        {
            UiThread.Run(() => components.RefreshConfigs());
        }
        catch
        {
            // 刷新失败时仍返回已缓存列表。
        }

        var current = ClassIslandBridge.Settings?.CurrentComponentConfig ?? string.Empty;
        var configs = (components.ComponentConfigs ?? Array.Empty<string>())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            current,
            configs,
            hint = "组件配置是主界面组件布局方案，不是课表档案；切换用 switch_component_config。"
        })));
    }

    private static Task<ToolOutcome> SwitchComponentConfigAsync(JsonElement args, CancellationToken cancellationToken)
    {
        var requested = JsonUtil.GetString(args, "name");
        if (string.IsNullOrWhiteSpace(requested))
        {
            return Task.FromResult(ToolOutcome.Fail("缺少参数 name（组件配置方案名称，例如 Default）"));
        }

        var components = ClassIslandBridge.Components;
        var settingsService = ClassIslandBridge.SettingsService;
        var settings = settingsService?.Settings;
        if (components is null || settingsService is null || settings is null)
        {
            return Task.FromResult(ToolOutcome.Fail("ClassIsland 组件服务尚未就绪"));
        }

        try
        {
            UiThread.Run(() => components.RefreshConfigs());
        }
        catch
        {
            // 忽略刷新异常。
        }

        var requestedName = requested.Trim();
        if (requestedName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            requestedName = requestedName.Substring(0, requestedName.Length - ".json".Length);
        }

        var configs = (components.ComponentConfigs ?? Array.Empty<string>())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var target = configs.FirstOrDefault(name => string.Equals(name, requestedName, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return Task.FromResult(ToolOutcome.Fail(
                $"组件配置方案「{requested}」不存在。可用方案：{string.Join("、", configs)}"));
        }

        if (string.Equals(settings.CurrentComponentConfig, target, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                ok = true,
                config = target,
                message = $"已经是当前组件配置方案：{target}"
            })));
        }

        Exception failure = null;
        UiThread.Run(() =>
        {
            try
            {
                settings.CurrentComponentConfig = target;
                settingsService.SaveSettings("AIIsland Agent：切换组件配置 " + target);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        if (failure is not null)
        {
            return Task.FromResult(ToolOutcome.Fail("切换组件配置失败：" + failure.Message));
        }

        try
        {
            UiThread.Run(() => components.RefreshConfigs());
        }
        catch
        {
            // 忽略刷新异常。
        }

        return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
        {
            ok = true,
            config = target,
            message = "组件配置方案已切换（只影响主界面组件布局，课表档案没有被改动）。"
        })));
    }

    /// <summary>指向磁盘配置文件的设置项不能通过通用的 set_setting 直接修改。</summary>
    internal static bool TryGetProtectedSettingHint(string propertyName, out string hint)
    {
        switch (propertyName)
        {
            case "SelectedProfile":
                hint = "SelectedProfile 是当前课表档案选择，直接改成不存在的文件会创建空档案，看起来像课表被清空。请用 list_profiles / switch_profile 切换到已存在的档案。";
                return true;
            case "CurrentComponentConfig":
                hint = "CurrentComponentConfig 是主界面组件配置方案选择。请用 list_component_configs / switch_component_config 切换到已存在的方案。";
                return true;
            case "CurrentAutomationConfig":
                hint = "CurrentAutomationConfig 是自动化配置方案选择，请先在 ClassIsland 的自动化设置中切换。";
                return true;
            default:
                hint = null;
                return false;
        }
    }
}
