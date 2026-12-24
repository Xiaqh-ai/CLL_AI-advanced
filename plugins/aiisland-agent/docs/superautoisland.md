# SuperAutoIsland 自动化集成

> 从 1.11.0.0 起，普通逻辑自动化默认由 [CASL](casl.md) 承担；本页用于用户明确要求 SuperAutoIsland / Blockly / JavaScript 项目，或需要 SAI 专有数据积木的场景。`list_classisland_actions` / `list_classisland_triggers` 等查询工具对 CASL 同样适用。

## 调用方式

AIIsland Agent 不通过 SuperAutoIsland 的 MCP 端口调用，而是在 ClassIsland 进程内通过反射定位已加载的
`SuperAutoIsland` 程序集，调用它的项目接口：

- `GlobalConstants.Configs.ProjectConfig.Data.Projects`：读取项目列表；
- `ProjectsConfigManager.CreateProject`、`SaveBlocklyProject`、`SaveJavaScriptProject`：创建并保存项目；
- `ProjectsConfigManager.LoadBlocklyProjectJs` / `LoadJavaScriptProjectJs`：创建后回读，确认代码落盘；
- SuperAutoIsland `ISaiServer` / `SaiServerBridger` 的 `ExtraBlocks`：读取 SuperAutoIsland、ExtraIsland 等类别注册的 Blockly 积木元数据；
- ClassIsland `IActionService.ActionInfos` 与 `IRulesetService.Rules`：读取已注册的行动和规则；
- ClassIsland `IAutomationService.Workflows`：按 `cron` 或任意 `trigger_id` 添加工作流；
- ClassIsland `IActionService`：立即执行（`run_sai_project`）以及按 `when` 由 AIIsland Agent 自己的调度器直接执行 SAI 行动；
  这些方式都使用 `sai.actions.runBlockly`、`sai.actions.runJavaScript` 或 `sai.actions.runActionSet`。

这样不依赖 SuperAutoIsland 设置里的 MCP 开关，也不需要打开额外端口。

## 版本兼容

### SuperAutoIsland 0.1.4.2（目前安装的版本）

- `ProjectsType` 只有 `BlocklyAction`、`CiRuleset`、`CiActionSet`，没有 JavaScript 项目类型；
- 创建 JavaScript 项目时改用 `BlocklyAction`：工作区写 `{}`，代码写进项目的 `.js` 文件；
- 运行时由 `sai.actions.runBlockly` 执行该 `.js`，但项目在 SAI 的 Blockly 编辑器里看起来是空工作区；
- **不要在 Blockly 编辑器里重新保存这种项目**，否则生成的空代码会覆盖保存的 JS。

### 新版 SuperAutoIsland（含 JavaScriptAction）

如果加载的 `SuperAutoIsland` 程序集里有 `ProjectsType.JavaScriptAction`，工具会自动使用
`CreateProject(JavaScriptAction, name)` + `SaveJavaScriptProject(project, code)`，
项目 id 对应的行动是 `sai.actions.runJavaScript`。SuperAutoIsland 0.3.9.4-dev.5 源码
属于这一类；它面向 ClassIsland 2.1.2 / .NET 10，当前 ClassIsland 2.1.0.1 环境安装的仍是 0.1.4.2。

## 创建自动化任务的流程

1. `sai_list_blocks` / `sai_describe_block`：查 Blockly 类别（ClassIsland / ExtraIsland / SuperAutoIsland）里的行动、规则、数据及其字段；
2. `sai_list_projects`：查已有项目；没有合适项目时用 `sai_create_javascript_project` 新建；
3. 需要立即执行一次时调用 `run_sai_project`；
4. 需要定时时调用 `create_sai_automation_task`，`when` 与 `cron` 二选一；需要课间/上课/间隔等事件时先 `list_classisland_triggers`，再传 `trigger_id`；
5. `list_sai_automation_tasks`：核对任务；必要时 `remove_sai_automation_task` 删除任务。

`sai_create_javascript_project` 的 `code` 是函数体（可使用顶层 `await`），不要自己再包 `async IIFE`：
旧版 SAI 会自动包成 Blockly 前端同款的 `(async () => { ... })();`，新版 JavaScript 项目按原文保存。

## Blockly 类别与积木

SAI JavaScript 可以使用 Blockly 工具箱三个主要类别里的能力：

| 类别 | 工具返回的 kind | SAI JavaScript 中的调用 | 示例 |
|---|---|---|---|
| ClassIsland | action / rule | `callAction` / `getRuleState` | `classisland.settings.currentComponentConfig`、`classisland.lessons.nextSubject` |
| ExtraIsland | action / rule | `callAction` / `getRuleState` | `extraIsland.action.setFlag`、`extraIsland.rule.flagIs` |
| SuperAutoIsland | action / rule / data | `callAction` / `getRuleState` / `getData` | `sai.actions.runBlockly`、`sai.rules.runCiRuleset`、`sai.rules.dialogs.text` |

- `sai_list_blocks` 不传分类时列出类别与数量；传 `category` / `kind` / `query` 后列出对应积木 id、名称和调用方式。
- `sai_describe_block` 返回字段名、类型、默认值、枚举以及动态选项来源（科目用 `list_subjects`，SAI 项目用 `sai_list_projects`，组件方案用 `list_component_configs`）。
- ClassIsland 类别中还包含 SAI 前端定义的伪行动，例如 `classisland.settings.currentComponentConfig`（切换组件配置）；AI 可以通过 `callAction` 使用。
- 规则用于条件判断，例如：

  ```js
  const isEnglish = await getRuleState("classisland.lessons.nextSubject", { SubjectId: "..." });
  if (isEnglish) {
      await callAction("classisland.settings.currentComponentConfig", { Value: "111" });
  }
  ```

## 立即执行一次

`run_sai_project` 会直接通过 ClassIsland 的 `IActionService` 运行一次指定项目，项目里的提醒、语音和其他行动都会执行。

- 只执行一次，不创建定时任务，也不会变成循环；
- 不会写入 `schedules.json` 或 ClassIsland 的自动化配置；
- 适合“立即触发”“现在跑一次”“建个 Blockly 自动化马上提醒一次”这类请求；
- 与 SAI 自动化面板里手动点运行效果相同；脚本中的危险行动仍受安全确认规则约束。

## 触发方式：when、cron 与 trigger_id

`create_sai_automation_task` 必须且只能提供 `when`、`cron`、`trigger_id` 之一。

### when：由 AIIsland Agent 调度器直接运行

支持与 `add_schedule` 相同的四种写法：

```
once 2026-12-20 08:00     一次性
daily 07:20               每天
weekdays 07:20            周一到周五
weekly mon 16:30          每周一
```

- 到点后由 AIIsland Agent 调度器直接调用 ClassIsland 行动服务运行 SAI 项目，不再请求大模型；
- 一次性任务执行后自动停用；不需要开启 ClassIsland 的自动化总开关；
- 这类任务保存在插件自己的 `schedules.json` 中，**不会出现在 ClassIsland 的自动化面板**，可通过 `list_sai_automation_tasks` / `list_schedules` 查看；
- 调度精度为分钟级（每 30 秒检查一次），迟到 2 分钟内会补触发；单次运行超过 3 分钟会中断；
- 项目的事件提醒、语音等输出由脚本里的行动产生；调度器在成功时不额外弹通知，失败时会提示。

### cron：ClassIsland 自动化循环

使用 ClassIsland 内置的 `classisland.cron` 触发器（TimeCrontab），5 段：

```
分 时 日 月 周
```

本地时间；周字段 0/7=周日、1=周一…6=周六。例如：

- `50 7 * * *`：每天 07:50；
- `20 16 * * 1-5`：工作日 16:20；
- `0 8 1 * *`：每月 1 日 08:00。

这种方式支持任意 5 段循环，但只支持循环、不能一次性；需要 ClassIsland 自动化总开关开启，任务会显示在 ClassIsland 自动化面板。`when` 与 `cron` 都是定时规则，不会立即执行；立即执行用 `run_sai_project`。

### trigger_id：ClassIsland / ExtraIsland 事件触发器

用 `list_classisland_triggers` 查询当前已注册的触发器及 settings 字段，然后把 id 传给 `create_sai_automation_task.trigger_id`，设置对象放 `trigger_settings`：

- `classisland.lessons.onBreakingTime`：课间休息时；
- `classisland.lessons.onClass`：上课时；
- `classisland.lessons.onAfterSchool`：放学时；
- `classisland.lifetime.startup` / `classisland.lifetime.stopping`：启动 / 退出时；
- `extraIsland.trigger.timePassed`：间隔触发，`trigger_settings` 可传 `{ "TimeGapSeconds": 120 }`。

这种方式创建的是一个真实的 ClassIsland 自动化工作流，条件判断写在 SAI JavaScript 里即可。例如“每节下课时检查下节是不是英语或生物，是就切组件布局”，只需要一个 `onBreakingTime` 任务加一个 SAI 脚本，不需要拆成多个按时间点运行的 AI 任务。课程科目 id 用 `list_subjects` 查。

## 已知限制

- 写代码前先用 `sai_list_blocks` / `sai_describe_block` 查 id 与字段；没有实际运行过脚本时，不要声称已经验证过运行效果；
- 积木元数据来自 SAI 注册表和 ClassIsland 的注册表；旧版 SAI 没有独立 JavaScript 项目时仍以 Blockly 项目承载 JS；
- 删除自动化任务只删除 ClassIsland 工作流，对应的 SuperAutoIsland 项目仍保留；
- 反射调用依赖 SAI 的内部接口名称；SAI 大版本改动接口时需适配，工具会返回明确错误；
- `cron` 与 `trigger_id` 任务要求 ClassIsland 的「自动化」总开关已开启；`when` 任务使用 AIIsland Agent 自己的调度器，不依赖该总开关。
