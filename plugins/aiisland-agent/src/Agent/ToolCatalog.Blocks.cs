using System.Reflection;
using System.Text.Json;
using AIIsland.Agent.Infrastructure;
using ClassIsland.Core.Abstractions.Automation;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared.Models.Automation;

namespace AIIsland.Agent.Agent;

/// <summary>
/// SuperAutoIsland Blockly 积木的能力查询工具。
/// 覆盖 ClassIsland、ExtraIsland、SuperAutoIsland 等类别里的行动 / 规则 / 数据积木，
/// 让 AI 写出的 JavaScript 能真正调用这些类别的能力。
/// </summary>
public sealed partial class ToolCatalog
{
    private static void AddBlockTools(List<AgentTool> tools)
    {
        tools.Add(new AgentTool(
            "sai_list_blocks",
            "列出 SuperAutoIsland Blockly / JavaScript 可用的自动化积木，覆盖 ClassIsland、ExtraIsland、SuperAutoIsland 类别。" +
            "不传 category、kind、query 时返回类别及数量；传 category（如 ClassIsland、ExtraIsland、SuperAutoIsland）后列出该类别下的 " +
            "action（用 callAction 调用）、rule（用 getRuleState 判断）、data（用 getData 读取）积木。可再用 kind、query 过滤。" +
            "写 SAI JavaScript 前先查它；不要只凭 list_classisland_actions 猜测 Blockly 能力。",
            "{\"category\":\"ClassIsland\"}",
            false,
            ListSaiBlocksAsync));

        tools.Add(new AgentTool(
            "sai_describe_block",
            "查看一个 Blockly 积木的类别、调用方式（callAction / getRuleState / getData）和 settings 字段、默认值、枚举/动态选项来源。" +
            "id 来自 sai_list_blocks；写 SAI JavaScript 前先查字段，不要凭印象编造。",
            "{\"id\":\"classisland.lessons.nextSubject\"}",
            false,
            DescribeSaiBlockAsync));
    }

    private sealed record BlockStub(
        string Category,
        string Kind,
        string Id,
        string Name,
        SuperAutoIslandBlocksBridge.BlockInfo Extra);

    private sealed record SyntheticBlock(string Id, string Name, string Kind, string Category);

    private static readonly SyntheticBlock[] SyntheticClassIslandBlocks =
    {
        new("classisland.settings.currentComponentConfig", "组件配置方案", "action", "ClassIsland"),
        new("classisland.settings.theme", "应用主题", "action", "ClassIsland"),
        new("classisland.settings.windowDockingLocation", "窗口停靠位置", "action", "ClassIsland"),
        new("classisland.settings.windowLayer", "窗口层级", "action", "ClassIsland"),
        new("classisland.settings.windowDockingOffsetX", "窗口向右偏移", "action", "ClassIsland"),
        new("classisland.settings.windowDockingOffsetY", "窗口向下偏移", "action", "ClassIsland"),
        new("classisland.os.run.program", "运行程序", "action", "ClassIsland")
    };

    private static Task<ToolOutcome> ListSaiBlocksAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var category = JsonUtil.GetString(args, "category")?.Trim();
            var rawKind = JsonUtil.GetString(args, "kind");
            var kind = NormalizeBlockKind(rawKind);
            if (!string.IsNullOrWhiteSpace(rawKind) && kind is null)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "kind 只能是 action（行动）/ rule（规则）/ data（数据）。"));
            }

            var query = JsonUtil.GetString(args, "query")?.Trim();
            var blocks = BuildBlockStubs(out var extraError);

            var hasFilter = !string.IsNullOrWhiteSpace(category) ||
                            !string.IsNullOrWhiteSpace(query) ||
                            !string.IsNullOrWhiteSpace(rawKind);

            var categories = blocks
                .GroupBy(block => block.Category, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => CategoryOrder(group.Key))
                .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    name = group.Key,
                    actions = group.Count(block => block.Kind == "action"),
                    rules = group.Count(block => block.Kind == "rule"),
                    data = group.Count(block => block.Kind == "data"),
                    total = group.Count()
                })
                .ToList();

            if (!hasFilter)
            {
                return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
                {
                    categories,
                    total_blocks = blocks.Count,
                    warning = extraError,
                    hint = "先选定 category，再查 sai_list_blocks；写 JS 前用 sai_describe_block 查字段。"
                })));
            }

            var matchedCategory = blocks
                .Select(block => block.Category)
                .FirstOrDefault(name => string.Equals(name, category, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(category) && matchedCategory is null)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"不存在 Blockly 类别「{category}」。可用类别：{string.Join("、", categories.Select(item => item.name))}"));
            }

            var filtered = blocks
                .Where(block =>
                    (matchedCategory is null ||
                     string.Equals(block.Category, matchedCategory, StringComparison.OrdinalIgnoreCase)) &&
                    (kind is null || string.Equals(block.Kind, kind, StringComparison.OrdinalIgnoreCase)) &&
                    (string.IsNullOrWhiteSpace(query) ||
                     block.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                     (block.Name ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(block => block.Category, StringComparer.OrdinalIgnoreCase)
                .ThenBy(block => KindOrder(block.Kind))
                .ThenBy(block => block.Id, StringComparer.OrdinalIgnoreCase)
                .Select(block => new
                {
                    category = block.Category,
                    kind = block.Kind,
                    id = block.Id,
                    name = block.Name,
                    call = KindToCall(block.Kind),
                    has_extra_metadata = block.Extra is not null
                })
                .ToList();

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                categories,
                category = matchedCategory,
                kind,
                query,
                count = filtered.Count,
                blocks = filtered,
                warning = extraError,
                hint = "kind=action 用 callAction，rule 用 getRuleState，data 用 getData；字段用 sai_describe_block 查。"
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取 Blockly 积木失败：" + ex.Message));
        }
    }

    private static Task<ToolOutcome> DescribeSaiBlockAsync(JsonElement args, CancellationToken cancellationToken)
    {
        try
        {
            var id = JsonUtil.GetString(args, "id")?.Trim();
            if (string.IsNullOrWhiteSpace(id))
            {
                return Task.FromResult(ToolOutcome.Fail("缺少参数 id（Blockly 积木 id，来自 sai_list_blocks）"));
            }

            var kind = JsonUtil.GetString(args, "kind")?.Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(kind) &&
                kind is not ("action" or "rule" or "data"))
            {
                return Task.FromResult(ToolOutcome.Fail(
                    "kind 只能是 action（行动）/ rule（规则）/ data（数据）。"));
            }

            var blocks = BuildBlockStubs(out var extraError);
            var matches = blocks
                .Where(block => string.Equals(block.Id, id, StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(kind) ||
                                 string.Equals(block.Kind, kind, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (matches.Count == 0)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"找不到 Blockly 积木「{id}」。先用 sai_list_blocks 确认可用 id 和类别。" +
                    (string.IsNullOrWhiteSpace(extraError) ? string.Empty : " " + extraError)));
            }

            if (matches.Count > 1)
            {
                return Task.FromResult(ToolOutcome.Fail(
                    $"积木 id「{id}」同时存在于多种类型：{string.Join("、", matches.Select(block => block.Kind))}，请补充 kind。"));
            }

            var block = matches[0];
            var fields = DescribeBlockFields(block);

            return Task.FromResult(ToolOutcome.Ok(JsonUtil.Serialize(new
            {
                id = block.Id,
                name = block.Name,
                category = block.Category,
                kind = block.Kind,
                call = KindToCall(block.Kind),
                returns = block.Kind switch
                {
                    "rule" => "boolean",
                    "data" => "string",
                    _ => "无（行动类积木会改变状态，异步执行）"
                },
                fields,
                warning = extraError,
                hint = KindUsageHint(block.Kind) +
                       (block.Kind == "action"
                           ? " 行动会改变状态；危险行动仍需按用户明确指令执行。"
                           : string.Empty)
            })));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ToolOutcome.Fail("读取 Blockly 积木详情失败：" + ex.Message));
        }
    }

    private static List<BlockStub> BuildBlockStubs(out string extraError)
    {
        extraError = null;
        var map = new Dictionary<string, BlockStub>(StringComparer.OrdinalIgnoreCase);

        void Add(BlockStub block)
        {
            var key = BlockKey(block.Kind, block.Id);
            if (map.TryGetValue(key, out var existing))
            {
                // 优先使用 SAI Blockly 元数据里的名称；没有元数据时保留注册表名称。
                if (block.Extra is not null)
                {
                    map[key] = existing with
                    {
                        Category = string.IsNullOrWhiteSpace(block.Category) ? existing.Category : block.Category,
                        Name = block.Name,
                        Extra = block.Extra
                    };
                }

                return;
            }

            map[key] = block;
        }

        try
        {
            foreach (var info in IActionService.ActionInfos.Values)
            {
                var category = CategoryForId(info.Id);
                if (category is null)
                {
                    continue;
                }

                Add(new BlockStub(category, "action", info.Id, info.Name ?? info.Id, null));
            }
        }
        catch
        {
            // 注册表尚未就绪时仍可返回 SAI 额外积木。
        }

        try
        {
            foreach (var info in IRulesetService.Rules.Values)
            {
                var category = CategoryForId(info.Id);
                if (category is null)
                {
                    continue;
                }

                Add(new BlockStub(category, "rule", info.Id, info.Name ?? info.Id, null));
            }
        }
        catch
        {
            // 规则表不可用时跳过。
        }

        var extra = SuperAutoIslandBlocksBridge.ListExtraBlocks();
        if (extra.Success)
        {
            foreach (var block in extra.Blocks)
            {
                var category = string.IsNullOrWhiteSpace(block.Category)
                    ? CategoryForId(block.Id)
                    : block.Category;
                if (category is null)
                {
                    continue;
                }

                Add(new BlockStub(
                    category,
                    NormalizeBlockKind(block.Kind) ?? "action",
                    block.Id,
                    block.Name,
                    block));
            }
        }
        else
        {
            extraError = extra.Error;
        }

        foreach (var synthetic in SyntheticClassIslandBlocks)
        {
            Add(new BlockStub(
                synthetic.Category,
                synthetic.Kind,
                synthetic.Id,
                synthetic.Name,
                null));
        }

        return map.Values
            .OrderBy(block => CategoryOrder(block.Category))
            .ThenBy(block => block.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(block => KindOrder(block.Kind))
            .ThenBy(block => block.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<Dictionary<string, object>> DescribeBlockFields(BlockStub block)
    {
        List<Dictionary<string, object>> fields;

        if (block.Kind == "action")
        {
            fields = DescribeActionFields(block.Id);
        }
        else if (block.Kind == "rule")
        {
            fields = DescribeRuleFields(block.Id);
        }
        else
        {
            fields = new List<Dictionary<string, object>>();
        }

        if (block.Extra is not null)
        {
            MergeExtraFields(fields, block.Extra);
        }

        ApplyDynamicOptions(block, fields);
        AddFieldHints(block, fields);
        return fields;
    }

    private static List<Dictionary<string, object>> DescribeActionFields(string id)
    {
        var special = DescribeSyntheticActionFields(id);
        if (special is not null)
        {
            return special;
        }

        try
        {
            var item = new ActionItem { Id = id };
            var action = UiThread.Invoke(() => ActionBase.GetInstance(item));
            if (action is null || item.Settings is null)
            {
                return new List<Dictionary<string, object>>();
            }

            return UiThread.Invoke(() => DescribeSettingsType(
                item.Settings.GetType(),
                item.Settings,
                0,
                new HashSet<Type>()));
        }
        catch
        {
            return new List<Dictionary<string, object>>();
        }
    }

    private static List<Dictionary<string, object>> DescribeRuleFields(string id)
    {
        try
        {
            if (!IRulesetService.Rules.TryGetValue(id, out var info) || info?.SettingsType is null)
            {
                return new List<Dictionary<string, object>>();
            }

            var settings = Activator.CreateInstance(info.SettingsType);
            return DescribeSettingsType(info.SettingsType, settings, 0, new HashSet<Type>());
        }
        catch
        {
            return new List<Dictionary<string, object>>();
        }
    }

    private static List<Dictionary<string, object>> DescribeSyntheticActionFields(string id)
    {
        if (!string.Equals(id, "classisland.settings.currentComponentConfig", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(id, "classisland.settings.theme", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(id, "classisland.settings.windowDockingLocation", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(id, "classisland.settings.windowLayer", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(id, "classisland.settings.windowDockingOffsetX", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(id, "classisland.settings.windowDockingOffsetY", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(id, "classisland.os.run.program", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.Equals(id, "classisland.os.run.program", StringComparison.OrdinalIgnoreCase))
        {
            return new List<Dictionary<string, object>>
            {
                new()
                {
                    ["name"] = "Value",
                    ["label"] = "程序路径",
                    ["type"] = "string"
                },
                new()
                {
                    ["name"] = "Args",
                    ["label"] = "启动参数",
                    ["type"] = "string"
                }
            };
        }

        var fields = new List<Dictionary<string, object>>
        {
            new()
            {
                ["name"] = "Value",
                ["label"] = id switch
                {
                    "classisland.settings.currentComponentConfig" => "修改为（组件配置方案名称）",
                    "classisland.settings.theme" => "修改为",
                    "classisland.settings.windowDockingLocation" => "移动到",
                    "classisland.settings.windowLayer" => "修改为",
                    "classisland.settings.windowDockingOffsetX" => "修改为（像素）",
                    _ => "修改为（像素）"
                }
            }
        };

        var value = fields[0];
        switch (id.ToLowerInvariant())
        {
            case "classisland.settings.currentcomponentconfig":
                value["type"] = "string";
                break;
            case "classisland.settings.theme":
                value["type"] = "enum";
                value["enumFormat"] = "number";
                value["values"] = new[]
                {
                    new Dictionary<string, object> { ["name"] = "跟随系统", ["value"] = 0 },
                    new Dictionary<string, object> { ["name"] = "明亮", ["value"] = 1 },
                    new Dictionary<string, object> { ["name"] = "黑暗", ["value"] = 2 }
                };
                break;
            case "classisland.settings.windowdockinglocation":
                value["type"] = "enum";
                value["enumFormat"] = "number";
                value["values"] = new[]
                {
                    new Dictionary<string, object> { ["name"] = "左上角", ["value"] = 0 },
                    new Dictionary<string, object> { ["name"] = "中上侧", ["value"] = 1 },
                    new Dictionary<string, object> { ["name"] = "右上角", ["value"] = 2 },
                    new Dictionary<string, object> { ["name"] = "左下角", ["value"] = 3 },
                    new Dictionary<string, object> { ["name"] = "中下侧", ["value"] = 4 },
                    new Dictionary<string, object> { ["name"] = "右下角", ["value"] = 5 }
                };
                break;
            case "classisland.settings.windowlayer":
                value["type"] = "enum";
                value["enumFormat"] = "number";
                value["values"] = new[]
                {
                    new Dictionary<string, object> { ["name"] = "置底", ["value"] = 0 },
                    new Dictionary<string, object> { ["name"] = "置顶", ["value"] = 1 }
                };
                break;
            default:
                value["type"] = "integer";
                break;
        }

        return fields;
    }

    private static void MergeExtraFields(
        List<Dictionary<string, object>> fields,
        SuperAutoIslandBlocksBridge.BlockInfo extra)
    {
        if (extra.Fields is null || extra.Fields.Count == 0)
        {
            return;
        }

        foreach (var extraField in extra.Fields)
        {
            var existing = fields.FirstOrDefault(field =>
                field.TryGetValue("name", out var name) &&
                string.Equals(name?.ToString(), extraField.Name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                if (!existing.ContainsKey("label") && !string.IsNullOrWhiteSpace(extraField.Label))
                {
                    existing["label"] = extraField.Label;
                }

                if (extraField.Type == "dynamic_dropdown" &&
                    !string.IsNullOrWhiteSpace(extraField.DynamicDropdownId))
                {
                    existing["dynamicOptions"] = extraField.DynamicDropdownId;
                }

                continue;
            }

            var field = new Dictionary<string, object>
            {
                ["name"] = extraField.Name,
                ["label"] = extraField.Label
            };

            switch (extraField.Type)
            {
                case "text":
                    field["type"] = "string";
                    break;
                case "number":
                    field["type"] = "number";
                    break;
                case "boolean":
                    field["type"] = "bool";
                    break;
                case "checkbox":
                    field["type"] = "bool";
                    if (extraField.DefaultValue is bool checkboxDefault)
                    {
                        field["default"] = checkboxDefault;
                    }
                    break;
                case "dropdown":
                    field["type"] = "enum";
                    field["enumFormat"] = extra.DropdownUseNumbers ? "number" : "string";
                    field["values"] = extraField.Options.Select(option =>
                    {
                        object value = extra.DropdownUseNumbers &&
                                       int.TryParse(option.Value, out var numeric)
                            ? numeric
                            : option.Value;
                        return (object)new Dictionary<string, object>
                        {
                            ["name"] = option.Label,
                            ["value"] = value
                        };
                    }).ToList();
                    break;
                case "dynamic_dropdown":
                    field["type"] = "string";
                    if (!string.IsNullOrWhiteSpace(extraField.DynamicDropdownId))
                    {
                        field["dynamicOptions"] = extraField.DynamicDropdownId;
                    }
                    break;
                default:
                    field["type"] = "any";
                    break;
            }

            if (extraField.DefaultValue is not null && !field.ContainsKey("default"))
            {
                field["default"] = extraField.DefaultValue;
            }

            fields.Add(field);
        }
    }

    private static void ApplyDynamicOptions(BlockStub block, List<Dictionary<string, object>> fields)
    {
        foreach (var field in fields)
        {
            if (!field.TryGetValue("name", out var nameValue) ||
                !field.TryGetValue("type", out var typeValue))
            {
                continue;
            }

            var name = nameValue?.ToString();
            var type = typeValue?.ToString();
            if (string.Equals(name, "SubjectId", StringComparison.OrdinalIgnoreCase))
            {
                var subjects = ListSubjectOptions();
                if (subjects.Count > 0)
                {
                    field["options"] = subjects;
                    field["optionsRef"] = "list_subjects";
                }
            }
            else if (string.Equals(name, "ProjectGuid", StringComparison.OrdinalIgnoreCase))
            {
                var options = ListProjectOptions(block.Id);
                if (options.Count > 0)
                {
                    field["options"] = options;
                }

                field["optionsRef"] = "sai_list_projects";
            }
            else if (string.Equals(block.Id, "classisland.settings.currentComponentConfig", StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(name, "Value", StringComparison.OrdinalIgnoreCase))
            {
                var configs = ListComponentConfigOptions();
                if (configs.Count > 0)
                {
                    field["options"] = configs;
                }

                field["optionsRef"] = "list_component_configs";
            }
            else if (field.TryGetValue("dynamicOptions", out var dynamicValue) &&
                     !string.IsNullOrWhiteSpace(dynamicValue?.ToString()))
            {
                var options = ListDynamicDropdownOptions(dynamicValue.ToString());
                if (options.Count > 0)
                {
                    field["options"] = options;
                }

                field["optionsRef"] = DynamicDropdownRef(dynamicValue.ToString());
            }

            if (string.Equals(type, "guid", StringComparison.OrdinalIgnoreCase) && !field.ContainsKey("optionsRef"))
            {
                // 多数 Guid 设置是科目/课表档案等对象 ID，让模型先查清单。
                field["optionsRef"] = "list_subjects";
            }
        }
    }

    private static void AddFieldHints(BlockStub block, List<Dictionary<string, object>> fields)
    {
        // 目前由 ApplyDynamicOptions 统一补充。保留此方法便于未来增加类别级说明。
    }

    private static List<Dictionary<string, object>> ListSubjectOptions()
    {
        var options = new List<Dictionary<string, object>>();
        try
        {
            var subjects = ClassIslandBridge.Profile?.Profile?.Subjects;
            if (subjects is null)
            {
                return options;
            }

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
        catch
        {
            // 档案服务不可用时忽略。
        }

        return options;
    }

    private static List<Dictionary<string, object>> ListProjectOptions(string blockId)
    {
        var options = new List<Dictionary<string, object>>();
        try
        {
            var projects = SuperAutoIslandBridge.ListProjects();
            if (!projects.Success)
            {
                return options;
            }

            var type = blockId switch
            {
                "sai.actions.runActionSet" => "CiActionSet",
                "sai.rules.runCiRuleset" => "CiRuleset",
                _ => "BlocklyAction"
            };
            foreach (var project in projects.Projects.Where(item =>
                         string.Equals(item.Type, type, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(type, "BlocklyAction", StringComparison.OrdinalIgnoreCase)))
            {
                if (type == "BlocklyAction" &&
                    !string.Equals(project.Type, "BlocklyAction", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(project.Type, "JavaScriptAction", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                options.Add(new Dictionary<string, object>
                {
                    ["label"] = project.Name,
                    ["value"] = project.Id.ToString("D")
                });
            }
        }
        catch
        {
            // SAI 未就绪时返回空列表。
        }

        return options;
    }

    private static List<Dictionary<string, object>> ListComponentConfigOptions()
    {
        var options = new List<Dictionary<string, object>>();
        try
        {
            var configs = ClassIslandBridge.Components?.ComponentConfigs;
            if (configs is null)
            {
                return options;
            }

            foreach (var name in configs.Where(name => !string.IsNullOrWhiteSpace(name)))
            {
                options.Add(new Dictionary<string, object>
                {
                    ["label"] = name,
                    ["value"] = name
                });
            }
        }
        catch
        {
            // 组件服务不可用时忽略。
        }

        return options;
    }

    private static List<Dictionary<string, object>> ListDynamicDropdownOptions(string id)
    {
        return id switch
        {
            "sai.actions.runBlockly.options" => ListProjectOptions("sai.actions.runBlockly"),
            "sai.actions.runActionSet.options" => ListProjectOptions("sai.actions.runActionSet"),
            "sai.rules.runCiRuleset.options" => ListProjectOptions("sai.rules.runCiRuleset"),
            "classisland.settings.componentConfigs" => ListComponentConfigOptions(),
            "classisland.lessons.subjects" => ListSubjectOptions(),
            _ => new List<Dictionary<string, object>>()
        };
    }

    private static string DynamicDropdownRef(string id)
    {
        return id switch
        {
            "sai.actions.runBlockly.options" or
            "sai.actions.runActionSet.options" or
            "sai.rules.runCiRuleset.options" => "sai_list_projects",
            "classisland.settings.componentConfigs" => "list_component_configs",
            "classisland.lessons.subjects" => "list_subjects",
            _ => null
        };
    }

    private static string CategoryForId(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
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

        return null;
    }

    private static string NormalizeBlockKind(string kind)
    {
        if (string.IsNullOrWhiteSpace(kind))
        {
            return null;
        }

        return kind.Trim().ToLowerInvariant() switch
        {
            "action" or "actions" or "行动" => "action",
            "rule" or "rules" or "规则" => "rule",
            "data" or "数据" => "data",
            _ => null
        };
    }

    private static string KindToCall(string kind)
    {
        return kind switch
        {
            "rule" => "getRuleState",
            "data" => "getData",
            _ => "callAction"
        };
    }

    private static string KindUsageHint(string kind)
    {
        return kind switch
        {
            "rule" => "在 SAI JavaScript 里用 await getRuleState(id, settings) 判断，返回 true/false。",
            "data" => "在 SAI JavaScript 里用 await getData(id, settings) 读取，返回字符串。",
            _ => "在 SAI JavaScript 里用 await callAction(id, settings) 执行；设置字段名必须完全一致。"
        };
    }

    private static string BlockKey(string kind, string id)
    {
        return (kind ?? "action") + "|" + (id ?? string.Empty);
    }

    private static int CategoryOrder(string category)
    {
        return category switch
        {
            "ClassIsland" => 0,
            "ExtraIsland" => 1,
            "SuperAutoIsland" => 2,
            _ => 3
        };
    }

    private static int KindOrder(string kind)
    {
        return kind switch
        {
            "action" => 0,
            "rule" => 1,
            "data" => 2,
            _ => 3
        };
    }
}
