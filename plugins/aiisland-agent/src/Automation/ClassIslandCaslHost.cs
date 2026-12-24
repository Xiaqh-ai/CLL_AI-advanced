using System.Collections;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AIIsland.Agent.Infrastructure;
using AIIsland.Agent.Services;
using ClassIsland.Core.Abstractions.Automation;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Enums;
using ClassIsland.Core.Models.Ruleset;
using ClassIsland.Shared.Models.Automation;

namespace AIIsland.Agent.Automation;

/// <summary>CASL 默认宿主：把脚本里的 action/rule 等内置函数接到真实的 ClassIsland 服务。</summary>
public sealed class ClassIslandCaslHost : ICaslHost
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public static ClassIslandCaslHost Instance { get; } = new();

    private ClassIslandCaslHost()
    {
    }

    public async Task InvokeActionAsync(
        string actionId,
        IReadOnlyDictionary<string, object> settings,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(actionId))
        {
            throw new InvalidOperationException("行动 id 为空。");
        }

        if (string.Equals(actionId, CaslRunAction.ActionId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "不能在 CASL 脚本里再次调用 CASL 自动化行动；需要复用逻辑请写成脚本片段。");
        }

        var actionService = ClassIslandBridge.Actions;
        if (actionService is null)
        {
            throw new InvalidOperationException("ClassIsland 行动服务尚未就绪。");
        }

        var json = JsonSerializer.SerializeToElement(
            CaslJson.Normalize(settings ?? new Dictionary<string, object>()),
            JsonOptions);
        var actionItem = new ActionItem
        {
            Id = actionId,
            Settings = json,
            IsRevertEnabled = false
        };

        ActionBase action;
        try
        {
            action = ActionBase.GetInstance(actionItem);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"无法解析行动「{actionId}」的设置：{ex.Message}", ex);
        }

        if (action is null || !IActionService.ActionInfos.ContainsKey(actionItem.Id))
        {
            throw new InvalidOperationException(
                $"行动「{actionId}」不存在或未注册。可用 list_classisland_actions / sai_list_blocks 查询。");
        }

        var actionSet = new ActionSet
        {
            Name = "CASL 自动化",
            IsEnabled = true,
            IsRevertEnabled = false
        };
        actionSet.ActionItems.Add(actionItem);
        await actionService.InvokeActionSetAsync(actionSet, isRevertable: false);

        if (!string.IsNullOrWhiteSpace(actionItem.Exception))
        {
            throw new InvalidOperationException($"行动「{actionId}」执行失败：{actionItem.Exception}");
        }
    }

    public bool EvaluateRule(string ruleId, IReadOnlyDictionary<string, object> settings)
    {
        if (string.IsNullOrWhiteSpace(ruleId))
        {
            throw new InvalidOperationException("规则 id 为空。");
        }

        if (!IRulesetService.Rules.TryGetValue(ruleId, out var info) || info is null)
        {
            throw new InvalidOperationException(
                $"规则「{ruleId}」不存在或未注册。可用 list_classisland_rules 查询。");
        }

        var rulesetService = ClassIslandBridge.Ruleset;
        if (rulesetService is null)
        {
            throw new InvalidOperationException("ClassIsland 规则集服务尚未就绪。");
        }

        object settingsObject = null;
        if (info.SettingsType is not null)
        {
            var json = JsonSerializer.Serialize(
                CaslJson.Normalize(settings ?? new Dictionary<string, object>()),
                JsonOptions);
            try
            {
                settingsObject = JsonSerializer.Deserialize(json, info.SettingsType, JsonOptions);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"规则「{ruleId}」的设置无法解析：{ex.Message}", ex);
            }

            if (settingsObject is null)
            {
                settingsObject = Activator.CreateInstance(info.SettingsType);
            }
        }

        var rule = new Rule
        {
            Id = ruleId,
            Settings = settingsObject,
            IsReversed = false
        };
        var ruleset = new Ruleset
        {
            Mode = RulesetLogicalMode.And,
            IsReversed = false,
            Groups = new ObservableCollection<RuleGroup>
            {
                new()
                {
                    Mode = RulesetLogicalMode.And,
                    Rules = new ObservableCollection<Rule> { rule }
                }
            }
        };

        return rulesetService.IsRulesetSatisfied(ruleset);
    }

    public Task NotifyAsync(string title, string body, bool speak, CancellationToken cancellationToken)
    {
        var provider = AgentNotificationProvider.Instance;
        if (provider is null)
        {
            throw new InvalidOperationException("ClassIsland 提醒提供方尚未就绪。");
        }

        if (!provider.Show(title, body, speak))
        {
            throw new InvalidOperationException("提醒没有显示成功：ClassIsland 提醒系统尚未就绪或被禁用。");
        }

        return Task.CompletedTask;
    }

    public Task SpeakAsync(string text, CancellationToken cancellationToken)
    {
        var speech = ClassIslandBridge.Speech;
        if (speech is null)
        {
            throw new InvalidOperationException("ClassIsland 语音服务尚未就绪。");
        }

        speech.EnqueueSpeechQueue(text);
        return Task.CompletedTask;
    }

    public Task SwitchLayoutAsync(string name, CancellationToken cancellationToken)
    {
        var components = ClassIslandBridge.Components;
        var settingsService = ClassIslandBridge.SettingsService;
        var settings = settingsService?.Settings;
        if (components is null || settingsService is null || settings is null)
        {
            throw new InvalidOperationException("ClassIsland 组件服务尚未就绪。");
        }

        try
        {
            components.RefreshConfigs();
        }
        catch
        {
            // 忽略刷新失败，后面仍按当前缓存校验。
        }

        var requested = (name ?? string.Empty).Trim();
        if (requested.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            requested = requested[..^".json".Length];
        }

        var configs = (components.ComponentConfigs ?? Array.Empty<string>())
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var target = configs.FirstOrDefault(item =>
            string.Equals(item, requested, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            throw new InvalidOperationException(
                $"组件配置方案「{name}」不存在。可用方案：{string.Join("、", configs)}");
        }

        settings.CurrentComponentConfig = target;
        settingsService.SaveSettings("CASL 自动化：切换组件配置 " + target);
        try
        {
            components.RefreshConfigs();
        }
        catch
        {
            // 已设置完成，刷新缓存失败不影响切换。
        }

        return Task.CompletedTask;
    }

    public string GetSubjectId(string name)
    {
        var profile = ClassIslandBridge.Profile?.Profile;
        if (profile is null)
        {
            throw new InvalidOperationException("ClassIsland 档案服务尚未就绪。");
        }

        var key = (name ?? string.Empty).Trim();
        var match = profile.Subjects
            .Where(pair => pair.Value is not null)
            .FirstOrDefault(pair => string.Equals(
                pair.Value.Name?.Trim(),
                key,
                StringComparison.OrdinalIgnoreCase));
        if (match.Value is null)
        {
            var available = string.Join("、", profile.Subjects.Values
                .Where(subject => subject is not null && !string.IsNullOrWhiteSpace(subject.Name))
                .Select(subject => subject.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase));
            throw new InvalidOperationException(
                $"找不到名为「{name}」的科目。当前科目：{available}");
        }

        return match.Key.ToString("D");
    }

    public object GetSetting(string name)
    {
        var settings = ClassIslandBridge.Settings;
        if (settings is null)
        {
            throw new InvalidOperationException("ClassIsland 设置服务尚未就绪。");
        }

        var key = (name ?? string.Empty).Trim();
        var property = settings.GetType().GetProperty(
            key,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (property is null)
        {
            throw new InvalidOperationException($"应用设置中找不到属性「{name}」。");
        }

        return ConvertSettingValue(property.GetValue(settings));
    }

    public DateTime GetNow()
    {
        return ClassIslandBridge.ExactTime?.GetCurrentLocalDateTime() ?? DateTime.Now;
    }

    public Task<AiJudgmentResult> JudgeAiAsync(AiJudgmentRequest request, CancellationToken cancellationToken)
    {
        var service = ClassIslandBridge.TryGet<AiJudgeService>();
        if (service is null)
        {
            throw new InvalidOperationException("AIIsland AI 判断服务尚未就绪。");
        }

        return service.JudgeAsync(request, cancellationToken);
    }

    private static object ConvertSettingValue(object value)
    {
        return value switch
        {
            null => null,
            string text => text,
            bool boolean => boolean,
            byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal =>
                Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture),
            Enum enumeration => Convert.ToDouble(
                Convert.ChangeType(enumeration, Enum.GetUnderlyingType(enumeration.GetType())),
                System.Globalization.CultureInfo.InvariantCulture),
            _ => value.ToString()
        };
    }
}

/// <summary>把 CASL 值转成 System.Text.Json 能正确写入的形态。</summary>
internal static class CaslJson
{
    public static object Normalize(object value)
    {
        switch (value)
        {
            case null:
                return null;
            case double number:
                if (double.IsNaN(number) || double.IsInfinity(number))
                {
                    throw new InvalidOperationException("数字不能是 NaN 或无穷大。");
                }

                if (Math.Abs(number - Math.Truncate(number)) < 1e-9 &&
                    number >= long.MinValue && number <= long.MaxValue)
                {
                    return (long)Math.Truncate(number);
                }

                return number;
            case float or decimal or int or long or short or byte:
                return Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
            case string or bool:
                return value;
            case IReadOnlyDictionary<string, object> readOnlyMap:
                return readOnlyMap.ToDictionary(pair => pair.Key, pair => Normalize(pair.Value));
            case IDictionary<string, object> map:
                return map.ToDictionary(pair => pair.Key, pair => Normalize(pair.Value));
            case IEnumerable enumerable:
                return enumerable.Cast<object>().Select(Normalize).ToList();
            default:
                return value;
        }
    }
}
