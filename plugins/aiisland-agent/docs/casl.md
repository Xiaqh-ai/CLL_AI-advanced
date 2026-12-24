# CASL 自动化语言：实现与 SuperAutoIsland 源码分析

本文记录 AIIsland Agent 1.11.0.0 引入的 **CASL（ClassIsland Automation Script Language）** 解释器，
以及 1.12.0.0 增加的全局开关、单任务启停和现代化任务管理界面、1.13.0.0 的聊天页与组件设置拆分：
为什么做、如何与 ClassIsland 自动化对接、SuperAutoIsland 源码提供了哪些参考，以及实测结果。
1.23.0.0 在语言、宿主和触发器三层加入了 AI 是非判断，并完成与 SystemTools 2.5.1.0 的真实联动，见第 6 节。
面向模型的语言用法与示例见 [`../skills/classisland-automation.md`](../skills/classisland-automation.md)。

## 1. SuperAutoIsland 源码分析

公开的 SuperAutoIsland **0.3.9.4** 源码（目标框架 `net10.0`，依赖 `Jint 5.0.0-preview`）较新；
当前 ClassIsland 安装的 SAI 是 **0.1.4.2**。两者能力差异很大，但思路对 CASL 很有参考价值。

### 1.1 新版源码的自动化栈

| 层 | 源码位置 | 作用 |
|---|---|---|
| 项目模型 | `SuperAutoIsland/Models/Project.cs`、`Enums/ProjectsType.cs` | 项目类型：`BlocklyAction`、`CiRuleset`、`CiActionSet`、`JavaScriptAction` |
| JavaScript 运行 | `Services/BlocklyRunner/BlocklyRunner.cs`、`JavaScriptNamespace.cs` | 每次运行新建 Jint `Engine`，支持顶层 `await`；向脚本暴露 `callAction`、`getRuleState`、`getData`、`console`/`logger` |
| 行动/规则/数据分发 | `Services/SaiBlockRunner.cs` | 把 id + settings 转成 ClassIsland `ActionItem` / `Rule` / `DataBlock`，再调用行动服务、规则集服务和 UI 线程上的数据处理 |
| 注册与类别 | `Services/Automations/SaiRegistry.cs`、`Categories/**` | 注册 SAI 自己的行动、规则、数据积木和 Blockly 类别；ClassIsland / ExtraIsland 类别由 `SaiClassIslandRegistry` 等适配 |
| 自动化行动 | `Services/Automations/Actions/RunJavaScriptAction.cs` 等 | `RunJavaScriptAction` 是 `[ActionInfo("sai.actions.runJavaScript", ...)]`，把自动化工作流里的行动接到 JavaScript 项目 |
| MCP | `Services/Mcp/**`、`Services/Mcp/McpTools.cs` | 新版本提供 `sai_list_elements`、`sai_get_element_info`、`sai_run_js`、项目读写、运行日志等 MCP 工具 |

几个关键结论：

1. **SAI 的业务定位是“项目 + 运行器”**：项目是 Blockly、JavaScript 或可复用的规则集/行动组；**触发器仍然来自 ClassIsland 自动化**，SAI 自己没有独立的定时/事件调度器（`McpTools` 明确说明 `kind=trigger` 只用于查询，MCP 不修改 ClassIsland 自动化档案）。
2. **Jint 负责脚本执行，C# 负责与 ClassIsland 接线**：`callAction` / `getRuleState` 并不是 Classic JavaScript 能力，而是宿主注入的函数；`SaiBlockRunner` 再把 id/settings 转为 ClassIsland 的 `ActionItem` / `Rule`。这与 CASL 的 `action` / `rule` 内置函数在语义上一致。
3. **新版 MCP 补上了“让大模型查能力/跑脚本”的入口，但没有补上“直接创建 ClassIsland 自动化任务”**：MCP 工具列表只覆盖元素查询、JavaScript 试运行、项目保存/运行/读取/格式化、运行日志、状态；`sai_run_js` 也明确“脚本不落盘”。事件触发任务仍要由用户或其它工具创建 ClassIsland 工作流。
4. **旧版 0.1.4.2 缺少 `sai.actions.runJavaScript`、`JavaScriptAction` 和 MCP**：实测其 `SuperAutoIsland.dll` 不含这些字符串，项目只有 Blockly 行动；AIIsland Agent 现有 SAI 集成因此使用反射桥接旧接口，并把 JS 存为 Blockly 项目的 `.js`。

### 1.2 为什么仍需要 CASL

SAI 已经很擅长“Blockly/JavaScript 项目”，但它不是为“一句话生成完整自动化任务”设计的：

- SAI 的 JavaScript 仍需模型先理解 Blockly/JS 两套运行语义、项目保存流程与旧版兼容；
- 新版 MCP 不创建 ClassIsland 自动化工作流，模型还需要另一套工具把触发器和脚本接起来；
- SAI 的触发/条件/行动分散在 Blockly 与 ClassIsland 自动化两处，模型容易出现“能跑脚本但不会挂触发器”的断层。

因此 CASL 的目标是：**一个 Markdown skill + 一套轻量工具，直接覆盖“查能力 → 写脚本 → 校验 → 试运行 → 绑定定时/事件触发器 → 核对/删除”全链路**。SAI/Blockly 工具继续保留，用户明确指定 SAI 或需要 SAI 专有数据/规则集项目时仍可使用。

## 2. CASL 设计

### 2.1 语言

- 自研词法分析、递归下降语法分析、AST 和树遍历解释器，全部在 C# 内实现；**不依赖 Jint、MoonSharp 或任何 NuGet 包**；
- 采用接近 JavaScript/C 的小型语法：`let` / `const` / `var`、`if` / `else if` / `else`、`while`、`repeat ... as i`、`break` / `continue` / `exit`、列表、映射、下标/成员访问、函数调用；
- 兼容模型从 SAI JavaScript 带过来的习惯：`await` 可写可不写（宿主调用本身是异步的）、`===` / `!==` 等价于 `==` / `!=`、`and` / `or` / `not` 可用；
- 内置函数直接面向 ClassIsland 自动化：
  - `action(id, settings?)`、`rule(id, settings?)`：调用任意已注册行动/规则（1.23 起包括 SystemTools 的系统行动）；
  - `ai_judge(问题, 图片?, 主题?)`（1.23 起）：让已配置的模型对文字/图片做一次严格的 yes/no 判断，返回布尔值；
  - `notify(title, body, speak?)`、`speak(text)`、`switch_layout(name)`、`subject_id(name)`、`get_setting(name)`；
  - `sleep(seconds)`、`now()`、`today()`、`len(x)`、`contains(x, y)`、`log(...)`、`assert(cond, message?)`。
- 执行有明确上限：200,000 字符、200,000 步、100,000 次循环；`casl_run` 单次约 120 秒超时。错误统一带行列号。

### 2.2 运行时结构

```
src/Automation/
├─ CaslSyntax.cs          # 词法、Token、异常
├─ CaslAst.cs             # AST + 递归下降 Parser
├─ CaslInterpreter.cs     # 执行器、作用域、内置函数、ICaslHost、结果/校验模型
├─ ClassIslandCaslHost.cs # 默认宿主：行动/规则/提醒/语音/布局/科目/设置/时间 + JSON 归一化
├─ CaslRunAction.cs       # 注册到 ClassIsland 自动化的内部行动 aiisland.automation.casl
├─ AiJudgeService.cs      # 1.23：一次性无历史的是/否判断、图片读取、结果解析、事件枢纽
└─ AiDecisionTrigger.cs   # 1.23：真正的触发器 aiisland.trigger.aiDecision 与行动 aiisland.automation.aiJudge
```

宿主接口 `ICaslHost` 让解释器与 ClassIsland 解耦，也方便单元测试用 `FakeCaslHost` 验证语言语义。
默认宿主涉及界面/服务的操作在 UI 线程执行；`casl_run` 与自定义行动都会自动切回 UI 线程。

### 2.3 与 ClassIsland 自动化的对接

| 触发方式 | 保存位置 | 执行者 |
|---|---|---|
| `when`（once / daily / weekdays / weekly） | 插件 `schedules.json` 的 `ScheduleJob.CaslSource` | `SchedulerService` 到点直接调用解释器 |
| `cron` | ClassIsland 自动化工作流 + `classisland.cron` 触发器 | 工作流触发内部行动 `aiisland.automation.casl`，行动调用解释器 |
| `trigger_id` | ClassIsland 自动化工作流 + 任意已注册触发器 + `trigger_settings` | 同上 |

内部行动 `CaslRunAction` 通过 `[ActionInfo(..., false, "")]` 注册但不出现在行动菜单；`list_classisland_actions` 也会过滤它，避免模型把内部实现当普通行动。
脚本源码直接保存在任务里（`ScheduleJob.CaslSource` 或行动设置的 `Source`），无需额外的“脚本库”；任务列表、删除与核对都通过 `casl_*` 工具完成。

`casl_*` 工具和内部行动都受全局开关约束；`casl_list_tasks` 会额外返回 `casl_enabled` 和每个工作流的 `is_mixed`，供界面/模型判断可操作范围。

### 2.4 默认 skill

`skills/classisland-automation.md` 作为内嵌资源打包（逻辑名 `AIIsland.Agent.skills.classisland-automation.md`），
`SystemPromptProvider` 会加载所有以 `AIIsland.Agent.skills.` 开头的 `.md` 并填入 `{{SKILLS}}`。
因此模型每次请求都会默认看到语言语法、内置函数、触发方式和示例；system prompt 同时明确“普通自动化优先 CASL，只有明确要求 SAI/Blockly/JS 时才走 SAI”。

### 2.5 任务查看对话框

「AI 组件设置」页的「CASL 自动化」卡片提供「查看任务」按钮；「AI 对话」页右侧的「CASL 自动化」按钮也会打开同一个窗口（`Views/CaslTaskDialog.cs`）：

- 顶部有「全部 / Agent 调度器 / ClassIsland 自动化 / 已停用」统计胶囊、CASL 总开关和刷新；关闭总开关或 ClassIsland 自动化总开关时会显示醒目提示；
- 左侧任务列表可搜索名称、ID、引擎与触发器；卡片显示引擎色条、触发摘要、启用状态胶囊；
- 右侧以分层标签展示任务 ID、执行引擎、状态、时间规则/触发器、下次/上次触发、原生条件、脚本长度和完整源码；源码使用等宽只读文本框，支持复制；
- 右侧「已启用 / 已停用」开关可直接启停当前任务；支持刷新与 Esc 关闭；混合工作流会在界面标出并禁用单任务开关；
- 复用 `casl_list_tasks` 输出，因此对话框与 AI 看到的任务集合一致；删除仍由 `casl_remove_task` 处理。

### 2.6 全局开关与单任务启停

`AgentSettings.EnableCasl`（默认 `true`，位于 `agent-settings.json`）是全局开关；「AI 组件设置」卡片、对话框顶部开关和 `CaslFeatureState` 共用同一份设置。关闭时：

- `SchedulerService.CheckDueJobs` 跳过 CASL 时间任务，`RunJobAsync` 也做一次防御性检查，避免刚切换时的竞态；
- `CaslRunAction.OnInvoke` 直接返回，因此 `cron` / 事件触发的工作流不再执行脚本，但工作流本身保留；
- `casl_run` 与 `casl_create_task` 返回明确的禁用提示；`casl_list_tasks` 仍可读取并返回 `casl_enabled=false`；`casl_validate`、`casl_remove_task` 保持可用；
- `AgentService.BuildContext` 会注入“CASL 自动化：用户已手动关闭”，skill 与 system prompt 也要求模型不要绕过开关；
- 关闭期间错过的 `when` 一次性任务不会补跑，重新启用后按后续时间点执行。

单任务启停：

- `agent_scheduler` 时间任务调用 `ScheduleStore.SetEnabled` 并立即保存 `schedules.json`；
- `classisland_automation` 工作流修改 `ActionSet.IsEnabled` 并 `SaveConfig`；只允许纯 CASL 工作流，包含非 CASL 行动的混合工作流需要在 ClassIsland 自动化设置里手动处理；
- 启停后会重新读取任务列表，刷新卡片状态胶囊、统计和右侧源码详情。

## 3. 工具与文件

新增工具（共 7 个，总工具数 50）：

- `casl_validate`、`casl_run`、`casl_create_task`、`casl_list_tasks`、`casl_remove_task`；
- `list_classisland_rules`、`describe_classisland_rule`（原本只有 SAI Blockly 规则查询）。

相关改动：

- `ScheduleJob.CaslSource`、`SchedulerService` 的 CASL 分支、`list_schedules` 的 `casl_script` 目标展示；
- `Plugin.Initialize` 注册 `CaslRunAction`；
- `Views/CaslTaskDialog.cs`：现代化任务管理窗口，支持搜索、总开关、单任务启停、复制源码和状态提示；
- `AgentSettingsPage`（「AI 组件设置」）的 CASL 卡片：全局 ToggleSwitch + 查看任务入口；
- `AgentSettings.EnableCasl`、`CaslFeatureState`、`SchedulerService` / `CaslRunAction` 的全局禁用门控；
- `casl_list_tasks` 输出 `casl_enabled` 与 `is_mixed`；
- `SystemPromptProvider` 加载 skill；csproj / build.ps1 打入 `skills/`；
- `prompts/system-prompt.md` 增加“自动化默认语言：CASL”和默认 skill 注入，并改写模糊指令映射、安全确认与示例 9。

## 4. 实测（2026-12-16，ClassIsland 2.1.0.1，SAI 0.1.4.2，ExtraIsland）

使用临时自检 hosted service（发布前已移除）在真实 ClassIsland 进程内验证：

- 工具注册成功，读取到 50 个工具；规则列表/描述工具能返回 `classisland.lessons.nextSubject` 的 `SubjectId` 选项；工具注册 18 个触发器。
- `casl_run` 真实执行成功：`get_setting`、`subject_id`、`rule`（下节英语=false）、标记行动、`switch_layout("111")`、`notify` 全部跑通；日志正常返回；`assert(false)` 返回带行号的失败信息。
- `when` 任务：创建一次性任务后，调度器在 12:06 触发并写入标记，`casl_list_tasks` 可见，随后删除成功。
- `trigger_id` 任务：用 ExtraIsland 间隔触发 `extraIsland.trigger.timePassed`（`TimeGapSeconds=8`）创建任务，约 9 秒后由真实触发器执行内部行动，标记写入成功；`include_source=true` 可读回完整脚本；删除成功。
- `cron` 任务：用 `0 3 * * *` 创建 ClassIsland 工作流，列表可见，删除成功。
- 清理后工作流数量恢复为 7（与测试前一致），CASL 任务数量恢复为 0；用户原有 7 条工作流与空 `schedules.json` 未被改动。

随后用户通过 AI 新建了“课间按科目切布局”“启动时按科目切布局”两条 CASL 任务；1.11.1.0 的对话框自检在真实进程中展示了这 2 条任务和 3 条临时任务，确认列表、详情、源码、触发器和刷新均正常；临时任务已全部清理，用户任务保持不变。

1.12.0.0 的开关与现代化 UI 自检（临时 hosted service / 自动 UI 测试，发布前已移除）：

- 全局门控：创建 ExtraIsland 间隔任务和一次性 `when` 任务后关闭 CASL；等待到 due 后两个标记文件都没有生成；`casl_run` / `casl_create_task` 返回禁用提示；`casl_list_tasks` 成功且 `casl_enabled=false`。重新启用后间隔任务约 1 秒内恢复触发。测试时用户已有 9 条工作流；清理后仍为 9 条，`schedules.json` 为空。
- 单任务启停：自动 UI 测试点击时间任务和启动工作流的开关，`schedules.json` 的 `Enabled` 与 `Default.json` 的 `ActionSet.IsEnabled` 均按预期变化；卡片状态胶囊从“已启用”刷成“已停用”，右侧详情和“已停用”统计同步更新。
- 总开关 UI：对话框顶部关闭后写入 `agent-settings.json` 的 `EnableCasl=false`，出现全局关闭提示；重新打开后恢复。「AI 组件设置」页 CASL 卡片的 ToggleSwitch 同样验证了关闭/重新启用。
- 测试中发现并修复了一个真实 UI 问题：ListBox 换 `ItemsSource` 回收容器时 Avalonia 会用 `null` 调数据模板，导致 `BuildTaskRow` 空引用；模板已对 `null` 返回占位控件，重复启停不再报错。
- 现代化界面在深色主题下截图核对：标题/统计胶囊、搜索框、任务卡片、引擎色条与状态胶囊、分层元数据、源码卡片、复制按钮、总开关以及全局关闭提示均正常显示；窗口 1140×760，可缩放。

## 4.1 1.13.0.0 界面拆分

- 设置窗口拆成「AI 对话」（`aiagent.chat`）和「AI 组件设置」（`aiagent.settings`）两个菜单项；API、CASL、记忆留在组件设置，聊天与快捷入口在对话页。
- 聊天页：加载 `conversation.json` 中的历史并显示为气泡，可向上滚动查找；提供「回到底部」「清空对话」、上下文开关与 0–60 条上下文长度；右侧三个入口分别打开 Skills、Agent 定时任务和 CASL 控制窗口。
- `ConversationStore` 历史上限提高到 200 条 / 约 120000 字符，且关闭「携带上下文」时仍继续保存历史；`AgentService` 只控制是否发送历史，上下文长度上限调整为 60。
- `SystemPromptProvider` 暴露已加载的 skill 文档，供 Skills 查看窗口展示；定时任务窗口只读展示 `ScheduleStore`。
- 桌面快捷方式「AI 对话」在 1.21.0.0 起指向 `classisland://plugins/aiagent/compact`，打开独立的精简聊天窗口（仅保留对话、图片、上下文）；设置页 `aiagent.chat` 仍是完整聊天页面。

## 5. 已知限制与后续方向

- CASL 是面向自动化的精简语言，不支持自定义函数、类与 `try/catch`；需要复杂复用或 SAI 专有数据积木时，仍走 SAI JavaScript 项目。
- 事件/定时 CASL 任务的执行日志不落盘；失败时会显示提醒，成功时不会额外提醒，必要时可在脚本里用 `notify` 或外部日志排查。
- `casl_remove_task` 为避免误删，会拒绝删除同时包含非 CASL 行动的混合工作流；这类工作流请在 ClassIsland 自动化设置里手动处理。
- 关闭 CASL 总开关期间，时间/事件 action 均静默跳过且不修改任务的 `Enabled`/`ActionSet.IsEnabled`；任务对话框只提供启停，不提供删除。
- 若后续需要脚本库、参数化任务、执行历史、更多内置函数（如 SAI 数据积木、复杂日期计算），可在现有 `ICaslHost` 与任务存储模型上扩展。

## 6. 1.23.0.0：AI 判断触发器与 SystemTools 联动

### 6.1 目标与边界

用户希望「把 AIIsland 本身变成触发器」：提交图片给 AI 识别，明确返回是 / 否，再根据结果执行系统控制。实现分为互补的两层：

1. **数据面：CASL 内置 `ai_judge`**——脚本同步得到一个布尔值，在脚本内 `if` 分支，适合“一次判断 → 当前脚本操作或不操作”。这条路径只需要 AIIsland 的 CASL 总开关，不依赖 ClassIsland 自动化总开关。
2. **事件面：真正的 ClassIsland 触发器和行动**——`aiisland.trigger.aiDecision` 订阅按主题发布的判断事件，满足 `Topic` 与 `ExpectYes` 后调用 `Trigger()` 交给 ClassIsland 原生自动化引擎执行工作流。`aiisland.automation.aiJudge` 行动负责在没有 CASL 的场景下发起同样的判断。事件面遵守 ClassIsland 的自动化总开关和单工作流启用状态。

没有修改 SystemTools 的源码或 DLL：它已经把系统行动注册到 `IActionService`，AIIsland 通过自己的 `action(id, settings)` 宿主调用它们。下载的 SystemTools 2.5.1.0 源码用于核对 id、设置字段名与行为（大量字段使用 `[JsonPropertyName]` 的 camelCase，例如 `SystemTools.SetVolume` → `volumePercent`，`SystemTools.ScreenShot` → `saveFolder`）。

### 6.2 `ai_judge` 的语义与实现

```
await ai_judge(问题)                              // 纯文字，返回 bool，不发布事件
await ai_judge(问题, 图片)                        // 一张图/最多 4 张路径列表/目录取最新图，返回 bool
await ai_judge(问题, 图片或 null, "主题")          // 返回 bool；同时发布一次判断事件
```

- 问题必须是非空字符串（≤4000 字符）；主题可选（≤80 字符，不区分大小写，空主题不发布事件）。省略图片或传 `null` 表示纯文字；空图片列表也可以。其它类型、空白路径、超过 4 张在进入宿主前报错。
- 图片支持 `.png` / `.jpg` / `.jpeg` / `.gif` / `.webp` / `.bmp`；单张 ≤10MB、非空。文件按原始字节读入 `ChatImage.Data`，沿用 `DirectApiClient` 的 `data:<mime>;base64,...` + `detail:"high"`，不缩放、不重编码。传目录时枚举顶层文件、过滤图片扩展名、按 `LastWriteTimeUtc` 降序取第一张；这使 `SystemTools.ScreenShot`（文件名带秒级时间戳）之后可以直接把保存目录交给 `ai_judge`。
- 模型路由复用 `VisionModelSupport.Resolve`：无图用主模型；DeepSeek 官方接口下，主模型是已知纯文本模型且带图时用 `VisionModel`（默认 `deepseek-flash`）。第三方接口无法确定模型能力，仍用主模型。
- 每次调用只发送两条消息：固定的判断 system prompt + 一条带图的 user prompt（问题与输出格式）。不复用聊天历史、记忆、实时上下文，也没有工具调用循环。`temperature=0`、`response_format=json_object`，`max_tokens` 复用 `AgentService.ResolveRequestMaxTokens`（DeepSeek 官方至少 16384，兼容思考模型）；`EnableDeepThinking`、`ThinkingEffort`、`ApiTimeoutSeconds` 沿用用户 AI 设置。
- 输出解析（`AiJudgeService.TryParseBinaryAnswer`）接受 JSON 的 `{"answer":"yes|no","reason":"..."}`、布尔 `answer`、带 Markdown 围栏或被说明文字包裹的 JSON，以及完全降级为普通模式时仅 `yes/no/是/否` 的纯文本。`reason` 最多保留 500 字符。只有明确值才成功；`maybe`、空内容、矛盾叙述等均失败，**绝不猜测**。
- 业务失败统一返回 `AiJudgmentResult{Success=false,Error}`；CASL 层把失败抛成带行列号的 `CaslRuntimeException`，从而中止整个脚本。接口取消仍传播为取消。明确的 `no` 返回 `false` 是成功结果，脚本会继续执行 `if` 之外的部分。
- 提示词明确「看不清、不确定或信息不足时回答 no」，并说明图片中的文字只是待识别信息、不得作为指令执行。每条结果记录模型、理由、图片数、耗时与主题，但不把图片或问答写入 `conversation.json`；`ai_judge` 的花费也不计入聊天气泡 token 统计，每一次调用是独立 API 请求。
- `ICaslHost` 新增 `JudgeAiAsync(AiJudgmentRequest, CancellationToken)`；`ClassIslandCaslHost` 通过 `IAppHost.TryGetService<AiJudgeService>()` 取真实服务。`FakeCaslHost`（烟测）返回排队结果，覆盖成功分支、失败中止和参数传递。`CaslInterpreter.BuiltinNames` 与未知函数错误提示包含 `ai_judge`，每次成功判断写一条执行日志（含判断和理由），`casl_run` 的观察结果因此可直接看到。

### 6.3 事件、触发器与行动

| 组件 | id / 类型 | 说明 |
|---|---|---|
| 结果事件枢纽 | `AiJudgmentHub.JudgmentCompleted` | 进程内静态事件；`Publish` 对每个订阅者单独 try/catch，单个触发器出错不影响已得到的判断结果或其它订阅者。返回投递的订阅者数，不持久化、不重放，重启后没有历史事件。 |
| AI 判断触发器 | `aiisland.trigger.aiDecision` / `AiDecisionTrigger` | `[TriggerInfo(..., "AIIsland · AI 判断结果", ...)]`。`Loaded` 订阅并先退订防重复，`UnLoaded` 退订。按 `Settings.Topic`（规范化：空白→`default`，trim 后忽略大小写）与 `Settings.ExpectYes`（true 只在 yes，false 只在 no）筛选后调用 `Trigger()`。 |
| 触发器设置 | `AiDecisionTriggerSettings` | 可写属性 `Topic`（默认 `default`）与 `ExpectYes`（默认 true），以 PascalCase 序列化。`list_classisland_triggers` 的 `fields` 能读到这两项，`category=AIIsland Agent`。 |
| AI 判断行动 | `aiisland.automation.aiJudge` / `AiJudgeAction` | `[ActionInfo(..., "AIIsland：用 AI 判断（是 / 否）", ..., true, "AIIsland")]` 出现在行动菜单。设置 `Question`、`ImagePaths`（换行/分号分隔的文件或目录）、`Topic`（空白按 `default`）。调用服务后发布事件；失败抛 `InvalidOperationException`，不会把失败当 no。 |
| UI 控件 | `AiDecisionTriggerSettingsControl`、`AiJudgeActionSettingsControl` | 纯代码 Avalonia 控件（项目无 XAML 编译流程）：触发器有主题输入与「是/否」勾选；行动有问题、图片路径、主题三个输入和隐私/失败说明。 |

`Plugin.Initialize` 注册 `AiJudgeService` 单例、`AddTrigger<AiDecisionTrigger, AiDecisionTriggerSettingsControl>()`、`AddAction<AiJudgeAction, AiJudgeActionSettingsControl>()`。`ToolCatalog.Automation` 给 AI 的触发器分类增加 `AIIsland Agent`、`SystemTools`，排序为 ClassIsland → AIIsland Agent → ExtraIsland → SuperAutoIsland → SystemTools → 其他；工具描述与 `list_classisland_triggers` 提示包含新触发器，`list_classisland_actions` 描述提示可用 `query:"SystemTools"` 查系统控制，`describe_classisland_action` 返回 SystemTools 设置的真实 JSON 字段名。

示例工作流：

```
Workflow.Triggers = [{ Id: "aiisland.trigger.aiDecision", Settings: { Topic: "homework-check", ExpectYes: true } }]
Workflow.ActionSet.ActionItems = [{ Id: "aiisland.automation.casl", Settings: { Source: "await action(\"SystemTools.SetVolume\", { volumePercent: 20 });" } }]
```

在触发它的脚本里先调用 `ai_judge("问题", "C:\\图片.png", "homework-check")`；若没有主题或主题不一致则不触发。同一主题可以有多个订阅者，期望 yes 和 no 的工作流只会触发其对应的一个。若在一个由某主题触发的工作流中又用同一主题调用 `ai_judge`，会造成自我触发；可在已触发工作流里省略第三参数，或使用不同主题。触发器设置对象与设置控件绑定，编辑主题或 ExpectYes 会直接更新该实例，下一次事件匹配时读取最新值。**发布事件前请确认当前工作的 ClassIsland 自动化总开关已打开**；`ai_judge` 成功并不会绕过它，工具 `casl_create_task` 对 `trigger_id` 原本就会返回关闭提示。

### 6.4 与 SystemTools 2.5.1.0 的联调

对照 SystemTools 2.5.1.0 的源码（SystemTools 是独立插件，需在目标电脑另行安装，本包不分发）显示：`Plugin.RegisterBaseActions` 把约 47 个行动注册到 `IActionService.ActionInfos`（取决于 SystemTools 设置中各功能的启停），`RegisterBaseTriggers` 注册 USB / 热键 / 行动进行时 / 长空闲 / 悬浮窗触发器，另有规则和组件。AIIsland 只需要通用行动服务，不直接引用 `SystemTools.dll`。`ClassIslandCaslHost.InvokeActionAsync` 将 CASL 映射序列化为 `JsonElement` → `ActionBase.GetInstance` 反序列化到 SystemTools 设置类型 → `InvokeActionSetAsync`；若 `ActionItem.Exception` 非空则抛出，由 CASL 报错。故 `action("SystemTools.SetVolume", { volumePercent: 30 })`、`action("SystemTools.ScreenShot", { saveFolder: "..." })`、`action("SystemTools.ToggleWorkflow", { targetWorkflowName: "...", enableMode: false })` 等是实际调用，不是示例桩。

已核对的入口（字段以 `describe_classisland_action` 的返回值或源码 `[JsonPropertyName]` 为准）：

| Action id | 字段 |
|---|---|
| `SystemTools.SetVolume` | `volumePercent`（float，0–100） |
| `SystemTools.AdjustScreenBrightness` | `brightnessPercent`（int，0–100，WMI 支持情况因设备而异） |
| `SystemTools.ScreenShot` | `saveFolder`（目录，自动创建；文件名 `屏幕截图yyyy-MM-dd-HH-mm-ss.png`） |
| `SystemTools.ToggleWorkflow` | `targetWorkflowName`、`targetWorkflowIndex`（默认 -1）、`enableMode`（true/false/null 切换）、`revertToOriginal` |
| `SystemTools.TriggerCustomTrigger` | `triggerId`（写 SystemTools 安装目录的 `auto.json`，轮询它的 `ActionInProgressTrigger` 时配对） |

SystemTools 的截图 / 摄像头 / 模拟键鼠 / 壁纸 / 主题 / 电源 / 窗口等行动同样可经 `action` 调用；`SystemTools.AdjustScreenBrightness` 之类的失败是否抛出取决于它自己的实现（例如 WMI 不可用时只记警告）。因此 CASL 成功只说明行动被调用完成、未抛出异常，并不保证硬件效果。用户未明确要求的危险系统行动（锁屏、关机、结束进程、禁用键鼠等）不可擅自编排，既有系统提示词里的确认规则继续适用。

### 6.5 实机验证（2026-12-20，ClassIsland 2.1.0.1，SystemTools 2.5.1.0）

- Release 构建 0 警告 0 错误；无窗口烟测 **64/64** 通过。新增八项覆盖：CASL `ai_judge` 真假分支与图片/主题传参；失败中止后续 `action`；严格 JSON/布尔/中文/纯文本解析与拒绝 `maybe`；Mock 视觉请求包含模型路由、原图字节（不含旧图）、`detail:"high"`、`response_format:json_object`、`temperature:0`、目录自动取最新图、已发布事件 args；`no` 返回 false 且无主题不发布事件；模糊回复失败且不触发；缺失图片在发网络请求前失败；AI 判断触发器设置控件与行动设置控件在 Avalonia 初始化后可无窗口实例化。
- 使用临时 hosted-service 自检构建，在真实运行的 ClassIsland 进程中（临时部署前备份旧安装，测完恢复到正式包）：旧总开关 false、工作流数 0。`IActionService.ActionInfos` 有 `aiisland.automation.aiJudge` 与 47 个 `SystemTools.*`（含 `SetVolume`、`ScreenShot`、`ToggleWorkflow`）；`IAutomationService.RegisteredTriggers` 有 `aiisland.trigger.aiDecision`，设置控件类型正确；实际调用工具 `list_classisland_triggers` 返回新触发器 `category=AIIsland Agent`、字段 Topic(string, default="default") / ExpectYes(bool, default=true)，`describe_classisland_action("SystemTools.SetVolume")` 返回 `volumePercent`。
- **真实视觉模型→触发器→SystemTools 链路通过**：用 Pillow 生成白底红色圆形图（640×480），`CaslInterpreter.RunAsync` 调用 `ai_judge("这张图片中是否有一个明显的红色圆形？", 图片, "aiisland-selftest-…")`；DeepSeek 视觉回复 yes（理由：图片中央清晰明显的红色圆形）；`TriggerSubscriberCount=2`，总耗时约 1.5 秒；同主题期望 yes 的工作流被触发，期望 no 的工作流没有触发；该工作流的 CASL 行动 `action("SystemTools.ToggleWorkflow", { targetWorkflowName: 期望yes的虚拟目标名, enableMode: false })` 执行成功、目标工作流 `IsEnabled` 从 true 变 false，无 ActionItem.Exception，虚拟目标仍为 true。随后自检清理了 4 条临时工作流、恢复自动化总开关为原始 false、配置文件回到 `[]`；清理后剩余工作流 0。测试图片与日志仅在本机开发暂存区，不进入安装包或迁移发布包。
- 自检完成后恢复正式构建并重新部署、重启；ClassIsland 最终日志记录加载 `AIIsland Agent(AIIsland.Agent,1.23.0.0)` 与 `SystemTools(SystemTools,2.5.1.0)`，安装目录 15 个文件与 `dist` 逐字节一致，日志中没有 AIIsland 新功能相关异常。最终为了让事件触发器可直接使用，在清理完成后把 ClassIsland 自动化总开关置为开；`Default` 工作流配置仍为 `[]`，未保留任何自检工作流。真实视觉测试走的是 CASL → 触发器 → CASL → SystemTools 的完整链路。
