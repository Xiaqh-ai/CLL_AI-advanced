---
name: classisland-automation
description: 使用 CASL（ClassIsland Automation Script Language）编写、试运行和管理 ClassIsland 自动化脚本。用户要求定时、课间/上课事件、条件判断、提醒、语音、切换组件布局等自动化时，默认使用本技能和 casl_* 工具。
---

# CASL：ClassIsland 自动化脚本语言

当用户要求创建“自动化”“定时任务”“课间自动检查”“是不是英语就切布局”等行为时，优先用 CASL 和 `casl_*` 工具实现。
只有用户明确要求 SuperAutoIsland / Blockly / JavaScript 项目，或确实需要 SAI 专有的数据积木时，才改用 SAI 的 `sai_create_javascript_project` 路径。

## 工具

- `casl_validate`：只检查语法，参数 `{ "source": "..." }`。
- `casl_run`：立即解释执行脚本，用于立即动作或试运行。会真正执行其中的 action/notify。
- `casl_create_task`：保存脚本并创建自动化任务。参数 `name`、`source`，以及 `when`、`cron`、`trigger_id` 三者选一；事件触发器可再带 `trigger_settings`。
- `casl_list_tasks`：列出 CASL 自动化任务；`include_source=true` 时返回完整脚本。
- `casl_remove_task`：按 id 删除 CASL 自动化任务。
- 查询行动/规则：`list_classisland_actions` / `describe_classisland_action`，以及 `list_classisland_rules` / `describe_classisland_rule`。
- 查询触发器和科目：`list_classisland_triggers`、`list_subjects`。

触发方式：

- `when`：`once 2026-12-20 08:00`、`daily 07:20`、`weekdays 07:20`、`weekly mon 16:30`。由 AIIsland Agent 调度器直接解释执行，不依赖 ClassIsland 自动化总开关，不出现在 ClassIsland 自动化面板。
- `cron`：5 段（分 时 日 月 周，本地时间）。例如工作日 16:20 是 `20 16 * * 1-5`。交给 ClassIsland 自动化，需要总开关开启。
- `trigger_id`：课间、上课、放学、启动、间隔等事件触发器。先用 `list_classisland_triggers` 查 id 与字段，再传 `trigger_id`（以及必要的 `trigger_settings`）。需要自动化总开关开启。例如课间休息时是 `classisland.lessons.onBreakingTime`，ExtraIsland 间隔触发是 `extraIsland.trigger.timePassed`，设置可写 `{ "TimeGapSeconds": 180 }`。
- `aiisland.trigger.aiDecision`：AIIsland 自己的 **AI 判断结果触发器**。`trigger_settings` 是 `{ "Topic": "主题", "ExpectYes": true }`（`ExpectYes=false` 表示 AI 回答否时触发）。它监听带同一主题的 `ai_judge` 调用或 `aiisland.automation.aiJudge` 行动的结果，不是定时器；需要先在某个脚本或行动里发起判断，且 ClassIsland 自动化总开关必须开启。主题不区分大小写，多个工作流可以订阅同一主题。

## 语法

脚本是一组语句。语句用分号结束，代码块用大括号：

```casl
// 单行注释；也支持 # 注释和 /* 块注释 */
const subjects = ["英语", "生物"];
let count = 0;

if (count == 0) {
    notify("自动化测试", "CASL 工作正常");
} else {
    log("skip");
}
```

- 变量：`let x = 1;`、`const x = 1;`、`var x = 1;`；之后用 `x = 2;` 赋值。支持给 `map.key` 和 `list[0]` 赋值。
- 类型：字符串、数字、布尔、`null`、列表 `[1, "a"]`、映射 `{ SubjectId: "..." }`。数字都是双精度；整数/小数在传给行动设置时会自动转换。
- 字符串、列表、映射可以用 `.length` 取长度；列表/字符串可以用下标访问，支持负数下标（例如 `list[-1]`）。
- 运算符：`+ - * / %`，`== != < <= > >=`，`&& || !`（也支持 `and or not`），以及 JS 风格的 `===` / `!==`。字符串用 `+` 拼接。
- 条件：`if (条件) { ... } else if (条件) { ... } else { ... }`。
- 循环：`while (条件) { ... }`、`repeat 3 { ... }`、`repeat 3 as i { ... }`（`i` 从 0 开始）。可用 `break;`、`continue;`；`exit;` 立即结束脚本。
- 语句末尾必须有分号；`if`/`while`/`repeat` 代码块后不需要分号。
- 内置函数可直接调用。`await` 可以写也可以不写，函数调用会自动等待；函数调用也可以出现在表达式里（例如 `log("结果是 " + await rule(...))`）。
- 没有用户自定义函数，没有 `try/catch`。脚本出错会立即停止；用条件、`assert` 和 `log` 提前防错。

## 内置函数

| 写法 | 作用 |
|---|---|
| `await action("行动id", { 字段: 值 })` | 执行一个已注册的 ClassIsland 行动；失败会报错。字段名用 `describe_classisland_action` 查。 |
| `await rule("规则id", { 字段: 值 })` | 判断一个 ClassIsland 规则，返回 `true` / `false`；字段用 `describe_classisland_rule` 查。 |
| `await ai_judge("问题")` / `await ai_judge("问题", 图片?, "主题?")` | 把问题和图片（可选）发给已配置的 AI，只做一次严格的是 / 否判断，返回布尔 `true`（yes）或 `false`（no）。失败会报错并中止脚本，绝不会当 false。第三个参数主题用于发布 AIIsland 触发器事件；不填则不发布。 |
| `await ai_judge_all("问题", "文件夹")` | **批量 AI 判断**：遍历目标文件夹顶层的**所有**图片，每张单独请求一次 `ai_judge`（严格 yes/no）；每张成功后立即删除该图片，识别结束通常文件夹已清空；返回 `true` 表示至少一张 yes，全部 no 或目录为空返回 `false`。任何一张失败会中止并保留失败/未处理图片供重试。不支持主题参数；`ai_judge` 的目录模式仍只取最新一张且不清理。 |
| `await face_monitor_start({...})` | **控制型语句**：启动 SystemTools 的后台低帧率人脸捕捉（1–5 fps），立即返回；本地只跑人脸检测 + 去重，捕捉到新脸就把**整帧**平铺输出到 CASL 指定的 `faceOutputFolder`。监控**不调用线上 AI**；AI 判断由 CASL 的 `ai_judge_all(问题, faceOutputFolder)` 遍历全部整帧、逐张判断并清空已处理图片完成。参数见下方「后台人脸监控」。 |
| `await face_monitor_stop()` | **控制型语句**：停止由 `face_monitor_start` 启动的后台人脸监控；没有监控在运行时也安全返回。 |
| `notify("标题", "正文", false)` | 弹出 ClassIsland 提醒；第三个参数为是否朗读，可省略。 |
| `speak("要朗读的话")` | 加入 ClassIsland 语音队列。 |
| `switch_layout("111")` | 切换主界面组件配置；也接受 `111.json`，会按 `.json` 前缀匹配；方案不存在会报错。 |
| `subject_id("英语")` | 按名字取当前课表档案中的科目 GUID，供 `classisland.lessons.*` 规则使用。 |
| `get_setting("IsSpeechEnabled")` | 读取 ClassIsland 应用设置；枚举返回数字。 |
| `sleep(秒)` | 等待，0–3600 秒，可被取消。 |
| `now()` / `today()` | 当前本地时间 `yyyy-MM-dd HH:mm:ss` / 日期 `yyyy-MM-dd`。 |
| `len(x)` / `contains(x, y)` | 字符串、列表、映射的长度 / 包含判断。 |
| `log(值...)` | 写入执行日志（`casl_run` 的观察结果里能看到）。 |
| `assert(条件, "说明")` | 条件为假时中止并报错。 |

写入其他应用设置可用 `await action("classisland.settings", { Name: "属性名", Value: 新值 })`；设置名先用 `list_settings` 查，属性类型必须匹配。
`get_setting` 返回的类型以 ClassIsland 当前值为准。常用行动、规则的字段和枚举必须先通过查询工具确认。

### AI 判断与 SystemTools 系统控制

`ai_judge` 的第二个参数可省略/`null`（纯文字判断）、一个图片路径字符串，或最多 4 个图片路径的列表。路径可以是 PNG / JPEG / GIF / WebP / BMP 文件，也可以是**目录**（自动取目录中最近修改的一张图片，适合接在 `SystemTools.ScreenShot` 之后）。单张最多 10MB，原图字节发送到当前配置的 API；带图时和聊天一样走视觉模型自动路由。它不携带对话历史，也不执行工具循环，适合“图里是不是……？”这种触发条件。

判断失败（无 API、文件不存在、接口报错、模型回答含糊）会抛出错误并中止整个 CASL 脚本，因此 `if` 后面的动作不会执行；只有明确得到 yes/no 才继续。判定规则要求“证据不足/看不清 = no”，所以 `false` 时也会继续执行 `if` 之外的代码——只有写进 `if` 分支的系统操作才是有条件执行的。

SystemTools 的系统行动已注册在 ClassIsland 行动服务里，直接用 `action` 调用。**先用 `list_classisland_actions`（可传 `query:"SystemTools"`）和 `describe_classisland_action` 确认 id 与字段名**；SystemTools 2.5.1.0 的字段多为 camelCase。例如：

```casl
// 先截图到固定目录（SystemTools 的字段名是 saveFolder）
await action("SystemTools.ScreenShot", { saveFolder: "C:\\AIIsland-Shots" });

// 传目录：自动读取最近修改的截图；第三个参数 "screen-game" 同时发布同名触发事件
const isGame = await ai_judge("当前屏幕中是否有一个正在运行的游戏窗口？", "C:\\AIIsland-Shots", "screen-game");
if (isGame) {
    // 字段名先 describe_classisland_action({id:"SystemTools.SetVolume"}) 确认
    await action("SystemTools.SetVolume", { volumePercent: 20 });
} else {
    log("AI 判断为否：不调整音量");
}
```

常用入口：`SystemTools.SetVolume`（`volumePercent`）、`SystemTools.AdjustScreenBrightness`（`brightnessPercent`）、`SystemTools.LockScreen`、`SystemTools.ScreenShot`（`saveFolder`）、`SystemTools.TriggerCustomTrigger`（`triggerId`，与 SystemTools 的“行动进行时”触发器配合）。其他能力（窗口操作、模拟键鼠、文件、主题、电源等）以查询结果为准；系统关机/重启/睡眠/锁屏/结束进程等危险行动仍须按系统提示词确认，不要未经用户要求编排。

### 后台人脸监控（`face_monitor_start` / `face_monitor_stop`）

这是 **SystemTools 2.5.1.0+** 提供的控制型语句：CASL 触发后，SystemTools 在后台低帧率持续做**本地人脸捕捉**，发现新脸时把**整帧**平铺输出到 CASL 指定的 `faceOutputFolder`。**监控本身不调用任何线上大模型，也不读取 API Key**；AI 判断由 CASL 的 **`ai_judge_all(问题, faceOutputFolder)`** 遍历整个文件夹、逐张判断并清空已完成图片来完成。监控循环在 SystemTools 后台服务中运行，`face_monitor_start` 立即返回，不会占住整个 CASL 任务。

启动：

```casl
await face_monitor_start({
  deviceName: "F2 CAM",
  faceOutputFolder: "C:\\AIIsland-Shots\\FaceFrames",
  fps: 1,
  faceConfidence: 0.5,
  maxFaces: 12
});
```

让 CASL 的 AI 判断遍历目标文件夹里的所有整帧（每张单独判断一次；识别完成后逐张清理）：

```casl
// 等待监控捕捉到整帧后再停止；停止后快照更稳定，不会在判断期间继续写入新图
await sleep(5);
await face_monitor_stop();
const anyAlert = await ai_judge_all(
  "逐张判断整帧中是否有学生正在走神或睡觉？只回答 yes 或 no。",
  "C:\\AIIsland-Shots\\FaceFrames"
);
if (anyAlert) {
  notify("人脸判断", "检测到需要关注的情况");
}
```

停止：

```casl
await face_monitor_stop();
```

行为与字段：

- 本地只运行 YOLO 人脸检测 +（可用时）Dlib 人脸特征去重；不跑本地表情分类，**不调用线上 AI**。无脸帧不输出图片。
- 捕捉到新脸时，把**整帧**直接写入 `faceOutputFolder\face-yyyyMMdd-HHmmss-fff.png`；**没有 `events\event-XXXX\` 子目录，也没有 session/events 文件**，CASL 可直接把该目录传给 `ai_judge_all` 遍历。一帧多个新脸只写一张整帧。
- **同一张脸在本次监控会话中只捕捉一次**：IoU 轨迹跟踪防止持续重复；Dlib 可用时按 128 维人脸特征（距离 <0.5 视为同一张脸）跨离开/重新进入去重。Dlib 不可用或特征提取失败时退化为轨迹去重（离开约 5 秒后再出现会再次捕捉）。
- 字段：`deviceName`（摄像头名）、`faceOutputFolder`（**必填**：整帧输出文件夹 / CASL 读取文件夹）、`fps`（1–5，默认 1）、`faceConfidence`（默认 0.5）、`maxFaces`（默认 12）、`imagePath`（可选：循环读取静态图片，用于测试/联调）。旧版的 `saveFolder`、`enableAiRecognition`、`aiPrompt`、`aiSettingsPath` 已从监控行动移除。
- 同一时间只允许一个监控运行；重复 `face_monitor_start` 报错，先 `face_monitor_stop()`。ClassIsland 退出时自动停止摄像头；监控不会自己结束，必须由 CASL 安排 `face_monitor_stop()`。
- `ai_judge_all` 会为文件夹里每张图片各请求一次 AI（每张一张图），全部判断成功后这些图片会被删除；`ai_judge` 的目录模式仍只取最新一张且不清理。`ai_judge_all` 不支持主题参数，需要条件联动请用返回值 `if (anyAlert) { action(...) }`。
- `casl_run` 单次约 120 秒、定时任务约 3 分钟上限；测试持续监控可在同一脚本中 `face_monitor_start(...)`、`sleep(10)`、`face_monitor_stop()`，正式使用请用开始/停止两个 CASL 任务。

#### 批量 AI 判断与清空（`ai_judge_all`）

`await ai_judge_all("问题", "文件夹")`：

- 遍历目标文件夹**顶层**所有 PNG / JPEG / GIF / WebP / BMP（监控输出为平铺 PNG），按修改时间从旧到新排序；**每张单独请求一次 AI**（不使用一次 4 张的合并请求），严格解析 yes / no。
- 每张成功后**立即删除该图片**；全部成功时文件夹中的图片已清空（非图片文件不会动）。返回 `true` 表示至少一张 yes；全部 no 或目录为空返回 `false`。
- 任何一张 AI 失败/回答含糊会立即中止：已成功处理的图片已删除，失败图片和尚未处理的图片保留供重试；`ai_judge_all` 本身不发布主题触发事件。
- 判断期间新写入的图片不在本次快照内、不会被删除，留给下一次调用；若要确保整批清空，建议先 `face_monitor_stop()` 再判断。
- 每次 `ai_judge_all` 的实际请求数 = 图片数，可能产生对应 token 费用；图片多时注意 CASL 任务超时，按需分批。

**把 AI 判断当作真正的触发器**：先在一个 CASL 脚本（例如定时或手动运行）里执行 `await ai_judge("图中是值日表吗？", "C:\\AIIsland-Shots", "duty-roster");`，再另建一个 `trigger_id: "aiisland.trigger.aiDecision"`、`trigger_settings: { "Topic": "duty-roster", "ExpectYes": true }` 的工作流，其 `source` 可为 `action("SystemTools.SetVolume", { volumePercent: 50 });` 或其他 CASL 动作。这样判断只在第一个脚本里发生一次，是/否结果会按主题触发一个或多个独立工作流。也可在 ClassIsland 自动化编辑器的行动菜单中直接选「AIIsland：用 AI 判断（是 / 否）」，下一步用「AIIsland · AI 判断结果」触发器联动 SystemTools 行动。

注意：如果在被 AI 判断触发的同一个工作流里再次调用 `ai_judge(..., "同一个主题")`，会造成自我循环；应省略第三个参数（不发布事件）或使用另一个主题。触发器仅在 ClassIsland 自动化总开关开启时生效；直接用 `if (await ai_judge(...))` 分支不依赖该总开关（仍受 CASL 总开关约束）。

## 推荐流程

1. 明确触发方式：立即执行、时间规则还是事件触发器。
2. 查能力：行动用 `list_classisland_actions` / `describe_classisland_action`，规则用 `list_classisland_rules` / `describe_classisland_rule`，事件触发用 `list_classisland_triggers`。工具返回的 ID 和字段名必须原样使用。
3. 编写脚本，先 `casl_validate`。如要验证规则，只写 `rule`、`log`、`assert` 并用 `casl_run` 试运行，避免副作用；需要执行真实动作时先用安全的条件。
4. 创建一个任务用 `casl_create_task`，保存后立即做一次 `casl_list_tasks` 核对。如果返回结果里的 `task_id` 不存在，不要对用户说已创建。
5. 条件判断写在脚本里，不要把“如果……就……”拆成十几个按时间点跑的 AI 定时任务。

## 示例：每节下课时按科目切换布局

```casl
const isEnglish = await rule("classisland.lessons.nextSubject", {
    SubjectId: subject_id("英语")
});
const isBiology = await rule("classisland.lessons.nextSubject", {
    SubjectId: subject_id("生物")
});

if (isEnglish || isBiology) {
    await switch_layout("111");
}
```

用以下参数调用 `casl_create_task`（`source` 填上面的脚本原文）：

```json
{
  "name": "课间按科目切布局",
  "source": "...",
  "trigger_id": "classisland.lessons.onBreakingTime"
}
```

这只需要一个课间触发器任务，不需要拆成多个定时任务。如果下节课不是英语或生物，脚本什么也不做。

## 示例：立即执行一次

```casl
await notify("测试", "这是一次 CASL 立即执行");
```

调用 `casl_run`，参数 `source` 为脚本原文。该脚本不会创建任何定时或触发器任务；立即执行使用 `casl_run`，不要编造过去的 `when` 时间。

## 示例：AI 判断为是时操作，否则不操作

```casl
const result = await ai_judge("图片里是一份待提交的作业吗？", "C:\\Users\\你的名字\\Pictures\\homework.png", "homework-check");
if (result) {
    await action("SystemTools.SetVolume", { volumePercent: 15 });
} else {
    log("AI 判断为否，保持原样");
}
```

如果用户只想要条件分支，可省略第三个参数；如果还要让别的 ClassIsland 工作流按这个结果联动，就填一个主题，并用 `list_classisland_triggers` 查 `aiisland.trigger.aiDecision` 的字段后创建 `trigger_id` 工作流。每次调用 `ai_judge` 都会真实请求一次 AI，可能有少量 token 费用；不要把外部 API 判断放在 `repeat`/`while` 的高频循环里。

## 约束与安全

- 脚本限制：最多 200,000 字符、200,000 个执行步骤、100,000 次 repeat/while 循环；`casl_run` 单次最长约 120 秒。不要写无限循环。
- CASL 受一个用户手动控制的全局开关约束（「AI 组件设置」的「CASL 自动化」卡片、任务对话框顶部，或「AI 对话」右侧「CASL 自动化」按钮打开的控制窗口）。如果上下文显示“CASL 自动化：用户已手动关闭”，不要调用 `casl_run` / `casl_create_task`，它们会返回失败；应说明需要用户在「AI 组件设置」重新开启，或改用 SAI / 普通定时任务。不要尝试绕过开关。
- `action` 会真正改变 ClassIsland 状态。关机、重启、锁屏、退出、结束进程等危险动作仍按系统提示词的确认规则处理；不要在无人要求时调用。
- 删除 CASL 任务用 `casl_remove_task`，会删除对应的时间任务或 ClassIsland 自动化工作流，不会影响 SAI 项目或其他任务。
- `casl_run` 只运行脚本本身，不创建任务；`casl_create_task` 不立即运行脚本。不要把两者混用。
- 需要 SAI 专有的规则集项目、数据积木或 Blockly JavaScript 项目时，继续使用 `sai_*` 工具和 SAI JavaScript；CASL 默认面向 ClassIsland 原生的行动、规则和触发器。
