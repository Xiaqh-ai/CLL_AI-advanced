using System.Reflection;
using System.Text.Json;
using AIIsland.Agent.Infrastructure;
using ClassIsland.Core.Abstractions.Services;

namespace AIIsland.Agent.Agent;

/// <summary>ClassIsland 注册规则的查询工具，供 CASL、SAI 和调试使用。</summary>
public sealed partial class ToolCatalog
{
    private static void AddRuleTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "list_classisland_rules",
            "列出 ClassIsland 与插件注册的自动化规则（id、名称、类别），可按关键字过滤。" +
            "CASL 中用 rule(id, settings) 判断，SAI JavaScript 中用 getRuleState(id, settings) 判断。",
            "{\"query\":\"下节课\"}",
            false,
            ListClassislandRulesAsync));

        tools.Add(new AgentTool(
            "describe_classisland_rule",
            "查看一个自动化规则的 settings 字段、类型、默认值、枚举和动态选项。规则 id 必须来自 list_classisland_rules。",
            "{\"id\":\"classisland.lessons.nextSubject\"}",
            false,
            DescribeClassislandRuleAsync));
    }

    private static Task<ToolOutcome> ListClassislandRulesAsync(
        JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var infos = IRulesetService.Rules;
            if (infos is null || infos.Count == 0)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "还没有读取到 ClassIsland 规则（ClassIsland 可能尚未完成启动）。"));
            }

            var query = JsonUtil.GetString(args, "query")?.Trim();
            var rules = infos.Values
                .Where(info => info is not null && !string.IsNullOrWhiteSpace(info.Id))
                .Where(info =>
                    string.IsNullOrWhiteSpace(query) ||
                    info.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    (info.Name ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(info => RuleCategoryOrder(RuleCategoryForId(info.Id)))
                .ThenBy(info => info.Id, StringComparer.OrdinalIgnoreCase)
                .Select(info => new
                {
                    id = info.Id,
                    name = info.Name ?? info.Id,
                    category = RuleCategoryForId(info.Id)
                })
                .ToList();

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                count = rules.Count,
                rules,
                hint = "用 describe_classisland_rule 查 settings 字段；规则不是行动。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取 ClassIsland 规则失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> DescribeClassislandRuleAsync(
        JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var id = JsonUtil.GetString(args, "id")?.Trim();
            if (string.IsNullOrWhiteSpace(id))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 id（规则 id）"));
            }

            if (!IRulesetService.Rules.TryGetValue(id, out var info) || info is null)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"找不到自动化规则「{id}」。请先用 list_classisland_rules 确认。"));
            }

            var fields = new List<Dictionary<string, object>>();
            if (info.SettingsType is not null)
            {
                try
                {
                    var instance = Activator.CreateInstance(info.SettingsType);
                    fields = DescribeSettingsType(
                        info.SettingsType,
                        instance,
                        0,
                        new HashSet<Type>());
                    AddRuleFieldHints(fields);
                }
                catch
                {
                    // 设置类型无法实例化时仍返回规则本身。
                }
            }

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                id = info.Id,
                name = info.Name ?? info.Id,
                category = RuleCategoryForId(info.Id),
                settings_type = info.SettingsType?.FullName,
                fields,
                hint = "CASL 中写 rule(id, settings)；SAI JavaScript 中写 await getRuleState(id, settings)。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取规则详情失败：" + ex.Message));
        }
    }

    private static void AddRuleFieldHints(List<Dictionary<string, object>> fields)
    {
        foreach (var field in fields)
        {
            if (!field.TryGetValue("name", out var nameValue) ||
                !string.Equals(nameValue?.ToString(), "SubjectId", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var options = new List<Dictionary<string, object>>();
            try
            {
                var subjects = ClassIslandBridge.Profile?.Profile?.Subjects;
                if (subjects is not null)
                {
                    foreach (var pair in subjects)
                    {
                        if (pair.Value is null)
                        {
                            continue;
                        }

                        options.Add(new Dictionary<string, object>
                        {
                            ["label"] = string.IsNullOrWhiteSpace(pair.Value.TeacherName)
                                ? pair.Value.Name
                                : $"{pair.Value.Name}（{pair.Value.TeacherName}）",
                            ["value"] = pair.Key.ToString("D")
                        });
                    }
                }
            }
            catch
            {
                // 档案服务不可用时忽略。
            }

            if (options.Count > 0)
            {
                field["options"] = options;
                field["optionsRef"] = "list_subjects";
            }
        }
    }

    private static string RuleCategoryForId(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return "其他";
        }

        if (id.StartsWith("classisland.", StringComparison.OrdinalIgnoreCase))
        {
            return "ClassIsland";
        }

        if (id.StartsWith("extraIsland.", StringComparison.OrdinalIgnoreCase))
        {
            return "ExtraIsland";
        }

        if (id.StartsWith("sai.", StringComparison.OrdinalIgnoreCase))
        {
            return "SuperAutoIsland";
        }

        return "其他";
    }

    private static int RuleCategoryOrder(string category)
    {
        return category switch
        {
            "ClassIsland" => 0,
            "ExtraIsland" => 1,
            "SuperAutoIsland" => 2,
            _ => 3
        };
    }
}
