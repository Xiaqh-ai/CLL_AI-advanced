# AIIsland Agent

[ClassIsland](https://github.com/ClassIsland/ClassIsland) 插件 —— 一个内置大模型 API 的长期助教：会调用 ClassIsland 服务，也会记住班级约定，支持多轮上下文和图片输入。插件内置自研的 **CASL（ClassIsland Automation Script Language）** 自动化脚本语言与解释器，模型默认会收到一份 CASL skill，用来编写、试运行和管理条件自动化。

**项目主页 / 源码仓库：** [Xiaqh-ai/CLL_AI-advanced](https://github.com/Xiaqh-ai/CLL_AI-advanced)　·　安装包发布页：[Releases](https://github.com/Xiaqh-ai/CLL_AI-advanced/releases)

程序集名 / 插件 ID：`AIIsland.Agent`　·　显示名称：**AIIsland Agent**

> 本插件**不依赖** AIIsland（`ClassIsland.AISmartClass`）插件，也不依赖任何官方 SDK：
> 它自己直接调用你填写的 OpenAI 兼容 `/chat/completions` 接口，Key 保存在本机插件配置目录里。
> AIIsland 插件可以同时安装，但两者互不影响。

---

## 能做什么

| 你说 | 插件实际做的事 |
|---|---|
| 每天 7:20 提醒值日生擦黑板 | 新建定时任务；每个工作日 7:20 自动让模型生成并弹出提醒 |
| 周四第 3 节临时改成数学 | 修改对应课表第 3 节课的科目并保存档案 |
| 把第 2 节和第 3 节对调 | 调换两节课的科目并保存 |
| 明天临时上周五的课 | 套用「周五课表」生成临时课表（换课 / 调休） |
| 下课提醒改成“记得喝水”，并朗读 | 定制 ClassIsland 的下课提醒文本与语音开关 |
| 放学提醒改成“值日生记得擦黑板” | 定制放学提醒文本 |
| 把提醒音量调到 0.8、主界面透明一点 | 修改 ClassIsland 设置（全部公开设置项均可查可改）并保存 |
| 记住：以后我说“老班”就是班主任王老师 | 写入长期记忆，之后的每次对话都会带上这条信息 |
| 把记忆导出成能带到另一台电脑的 JSON | 导出带格式版本的可迁移记忆文件；迁移时合并导入，设置页也提供导入 / 导出按钮 |
| 把主界面布局换成“简洁模式” | 识别为切换主界面组件配置方案，而不是改课表档案或猜设置名 |
| 前面我说过什么？ | 读取本地对话上下文（`conversation.json`），接着上一轮聊 |
| 看看这张照片，提醒大家该带什么 | 把图片（最多 4 张）作为多模态消息发给视觉模型，再按模型输出执行提醒 |
| 中秋节前一天提醒我准备活动 | 结合日期信息 + 定时任务 + 记忆完成安排 |
| 下节课是什么？还剩几分钟？ | 读取课程服务，给出当前状态与下一节 |
| 用 SuperAutoIsland 每天 7:50 自动弹提醒 | 新建 SAI 自动化项目 + ClassIsland cron 自动化任务；到点由 SAI 执行 JavaScript |
| 建一个 Blockly 自动化，立即弹提醒“test”，只跑一次 | 新建 SAI 项目后立即通过行动服务运行一次；不创建循环任务 |
| 每节下课时检查下节是不是英语或生物，是就切组件布局 | 默认用 CASL 条件脚本：`rule` 判断科目、`switch_layout` 切组件布局，再由 `casl_create_task` 绑定课间触发器；一个任务即可完成 |
| 做一个自动化：如果下节是体育就提前提醒 | 模型按 CASL skill 编写脚本，先校验再保存；定时/事件触发和条件判断都在同一条 CASL 任务里 |
| 看看现在有哪些自动化任务 / 先关掉某个自动化 | 打开现代化 CASL 任务对话框：搜索、查看触发器与源码、单独启停任务，顶部还有 CASL 总开关 |
| 新建一个时间表、改上课时间，或把整张课表换一套科目 | 用档案/时间表/课表管理工具直接修改 `Profiles/*.json`：读取、创建、整体替换时间点、整表设置科目、管理课表群/科目/预定课表 |
| 发来课程表、作息时间表图片，说“根据图片新建课表和时间表” | 1.19.0.0 起：模型先读图识别**作息时间点**与**星期×节次科目网格**，用 `create_weekly_timetable` 一次新建 1 个时间表、每个上课日 1 张课表和缺失科目；默认内置《从图片新建课表与时间表》技能 |
| 双击桌面的 **AI 对话** 快捷方式 | 1.21.0.0 起打开**独立的精简聊天窗口**：只保留对话记录、输入发送、图片附件和上下文开关/长度；不再进入设置页，也不显示 Skills / 定时任务 / CASL / 语音播报 / 回答后提醒等其它功能 |
| 新图标（1.22.0.0） | 重新绘制：保留 ClassIsland 同款的等距叠层卡片构图、浅灰蓝配色与层次阴影，把顶卡的亮色重点块换成 **DeepSeek 蓝渐变的白色蓝鲸徽标** |
| 提交图片让 AI 判断“是 / 否”，再根据结果控制系统 | 1.23.0.0 起：CASL 内置 `ai_judge` 返回 `true` / `false`；AIIsland 还注册了真正的 ClassIsland 自动化触发器和行动，可按主题订阅判断结果并调用 **SystemTools** 的系统控制行动（音量、亮度、截图、锁屏、窗口等） |

### 能力清单（80 个工具）

| 类别 | 工具 |
|---|---|
| 时间 / 日期 | `get_current_time`、`get_date_info` |
| 课表读取 | `get_lesson_state`、`get_today_timetable`、`get_timetable`、`list_class_plans`、`list_subjects` |
| 提醒 / 语音 | `send_notification`、`speak` |
| 导航 | `navigate`（仅 `classisland://`） |
| 课表修改 | `switch_temp_class_plan`、`restore_class_plan`、`set_lesson_subject`、`swap_lessons` |
| 提醒定制 | `get_reminder_settings`、`configure_break_reminder`、`configure_after_school_reminder` |
| 设置 | `list_settings`、`set_setting`（全部公开设置项） |
| 档案 / 组件配置 | `list_profiles`、`switch_profile`、`get_profile`、`create_profile`、`update_profile`、`rename_profile`、`delete_profile`、`get_time_layout`、`list_time_layouts`、`create_time_layout`、`update_time_layout`、`delete_time_layout`、`get_class_plan`、`create_class_plan`、`create_weekly_timetable`、`update_class_plan`、`delete_class_plan`、`create_subject`、`update_subject`、`delete_subject`、`create_class_plan_group`、`update_class_plan_group`、`delete_class_plan_group`、`set_ordered_class_plan`、`remove_ordered_class_plan`、`list_component_configs`、`switch_component_config` |
| 定时任务 | `add_schedule`、`list_schedules`、`remove_schedule`、`set_schedule_enabled` |
| CASL 自动化语言 | `casl_validate`、`casl_run`、`casl_create_task`、`casl_list_tasks`、`casl_remove_task`、`list_classisland_rules`、`describe_classisland_rule` |
| SuperAutoIsland / 自动化 | `sai_list_projects`、`sai_create_javascript_project`、`sai_list_blocks`、`sai_describe_block`、`list_classisland_actions`、`describe_classisland_action`、`list_classisland_triggers`、`run_sai_project`、`create_sai_automation_task`、`list_sai_automation_tasks`、`remove_sai_automation_task` |
| 记忆 | `memory_save`、`memory_list`、`memory_delete`、`memory_export_json`、`memory_import_json` |
| 文件 / 日志 | `write_log`（追加带时间戳日志）、`file_read`、`file_write`、`file_list`、`file_delete`、`file_move`、`file_copy` |

模型只能通过这些工具「看」和「做」，读不到的课表、时间不会被编造。

## 文件与日志工具（让大模型写日志、操作文件）

1.23.0.0 新增 7 个文件/日志工具，让模型可以记录过程、导出结果、读写文本资料、整理文件：

| 工具 | 作用 |
|---|---|
| `write_log` | 向日志文件**追加**一条带本地时间戳的记录：`{ "message": "...", "level": "INFO/WARNING/ERROR/SUCCESS", "file": "可选" }`。默认写入工作区的 `logs\agent-YYYYMMDD.log`，不会覆盖已有日志。 |
| `file_read` | 读取文本文件（UTF-8/UTF-16 BOM），支持 `offset`（起始行，1 开始）与 `limit`（默认 200，最大 1000）。5MB 以上拒绝，返回最多约 24000 字符。 |
| `file_write` | 新建/覆盖/追加文本文件（UTF-8 无 BOM）；`mode` 为 `overwrite`（默认）或 `append`；自动创建父目录。**覆盖已有文件必须 `confirm:true`**。 |
| `file_list` | 列出目录内容（文件/文件夹、大小、修改时间）；支持 `pattern`、`recursive`、`limit`。只读；不传 `path` 时列出工作区并返回实际路径。 |
| `file_delete` | 删除一个普通文件（不删文件夹）。**必须 `confirm:true`**；不可恢复；受保护系统目录拒绝。 |
| `file_move` | 移动/重命名文件或文件夹。**必须 `confirm:true`**；已存在的目标文件需 `overwrite:true`；目标父目录自动创建。 |
| `file_copy` | 复制文件或文件夹；目标文件已存在时需 `overwrite:true` 且 `confirm:true`；目标文件夹已存在时拒绝合并。 |

**默认工作区**：AIIsland Agent 插件配置目录下的 `workspace`（即 `ClassIsland 数据目录\Config\Plugins\AIIsland.Agent\workspace`）。相对路径都相对它解析；也可以传绝对路径访问其他位置。可用环境变量 `AIISLAND_AGENT_WORKSPACE` 覆盖工作区（重启插件/ClassIsland 后生效）。模型不确定实际路径时，可先调用 `file_list`（不传 `path`），返回的 `path` 就是实际工作区。

示例：

- 用户：“把今天检查到的迟到情况写进日志” → `write_log({"message":"第 3 组 2 人迟到，已提醒","level":"WARNING"})`。
- 用户：“把这份名单存成桌面上的 txt” → `file_write({"path":"C:\\Users\\<你>\\Desktop\\名单.txt","content":"..."})`（新文件无需 confirm）。
- 用户：“读一下 D:\notes\plan.md 的前 30 行” → `file_read({"path":"D:\\notes\\plan.md","limit":30})`。
- 用户：“删除我工作区里的 notes/old.md” → 先 `file_read`/`file_list` 确认，**得到确认后**再 `file_delete({"path":"notes/old.md","confirm":true})`。

**安全规则**：

- 删除、覆盖已有文件、移动、覆盖复制都必须 `confirm:true`，模型还应按系统提示词先向用户确认对象与后果；新建文件与追加无需确认。
- 拒绝写入/删除/移动/复制磁盘根目录及 `Windows`、`Program Files`、`Program Files (x86)`、`System32` 等受保护目录（`file_read`/`file_list` 只读不受此限制）。
- `file_read`/`file_write` 是**文本**工具，不读取/不写二进制；复制/移动二进制（图片、压缩包等）用 `file_copy`/`file_move`。
- 删除是不可恢复的（不进回收站）；模型必须先确认路径；没有调用成功就不能声称文件已删除/写入/移动。
- 日志默认 `logs\agent-YYYYMMDD.log` 按本地日期追加；需要自定义文件名时传相对或绝对 `file`。

## API 设置

在 **设置 → AI 组件设置** 页面填写：

| 字段 | 默认值 | 说明 |
|---|---|---|
| 接口地址 `ApiEndpoint` | `https://api.deepseek.com/chat/completions` | 任意 OpenAI 兼容的 `/chat/completions` 地址（DeepSeek、OpenAI、硅基流动、通义、本地网关等） |
| 主模型 `ApiModel` | `deepseek-flash` | 可手动输入；点「刷新模型」会从接口的 `/models` 实时获取当前可用模型列表并填入下拉框。DeepSeek 官方 `deepseek-flash` 同时支持文字与图片；`deepseek-v4-pro` 只支持文字 |
| 视觉模型 `VisionModel` | `deepseek-flash` | DeepSeek 官方接口下，主模型已知不支持图片（如 `deepseek-v4-pro`）时，**带图片的提问自动改用视觉模型**，纯文字对话仍用主模型；留空回退为 `deepseek-flash`。其他厂商/未知模型沿用主模型，需自行选择支持视觉的模型 |
| API Key `ApiKey` | 空 | 只保存在本机 `agent-settings.json`，界面上以圆点掩码显示 |
| 思考强度 | 自动 | 低 / 中 / 高；仅对支持 `reasoning_effort` 的模型生效（配合「深度思考」开关） |
| 语气 | 默认 | 默认 / 简洁 / 活泼 / 严肃 / 温柔 / 幽默 / 自定义（自定义可填一句话） |

模型列表说明：插件会把接口地址末尾的 `/chat/completions` 去掉后拼上 `/models`（例如 `https://api.deepseek.com/chat/completions` → `https://api.deepseek.com/models`，`https://api.openai.com/v1/chat/completions` → `https://api.openai.com/v1/models`），用当前 API Key 以 `Authorization: Bearer` 请求；返回的 `data[].id` 会去重排序后填入下拉框，并保留手动输入。若服务商的模型接口返回 404/格式不同，下拉框会显示中文错误，不影响手动输入模型名。

其他可在 `agent-settings.json` 中调整的字段：

| 字段 | 默认 | 说明 |
|---|---|---|
| `MaxTokens` | 1024 | 单次回复最大 token（**思考模式下包含思维链 token**）。DeepSeek 官方模型思考时实际预算至少 16384，不会让 1024 被思考全部吃光；若仍因 `finish_reason=length` 没有正文，重试会自动翻倍，最高 131072 |
| `ApiTimeoutSeconds` | 60 | 请求超时（5–600 秒） |
| `EnableContext` | true | 是否把历史对话作为上下文发送（关闭后聊天记录仍保存在本地） |
| `ContextMaxTurns` | 20 | 上下文最多携带多少条历史消息（0–60 生效；0 表示只发送本轮消息） |
| `Temperature` | 0.2 | 采样温度，留空不发送 |
| `EnableDeepThinking` | false | 是否开启深度思考（推理） |
| `ThinkingEffort` | Auto | 思考强度：Auto / Low / Medium / High |
| `Tone` | 默认 | 回复语气预设 |
| `CustomTone` | 空 | 自定义语气说明（`Tone` 为「自定义」时生效） |
| `MaxRounds` | 30 | 单次请求最多几轮工具调用（1–30） |
| `MaxActionsPerRound` | 5 | 每轮最多几个动作（1–8） |
| `SpeakAnswers` / `ShowNotificationOnAnswer` | false | 回答后语音播报 / 弹出提醒 |
| `EnableCasl` | true | CASL 总开关；关闭后所有 CASL 时间/事件任务暂停，已有任务保留 |

## 上下文

* 对话以标准 `messages` 数组发送：`system`（静态系统提示词）+ 历史 `user`/`assistant` + 本轮 `user`；之后每轮工具调用只追加 assistant 原文、观察结果和最新的「实时上下文」user 消息，不修改已有消息。
* 记忆、当前时间、课表状态、定时任务等动态信息不再放进 system 提示词，而是每轮以 `【实时上下文】` 开头的 user 消息追加在末尾；这样静态 system 前缀、工具清单与已生成历史在后续轮次可以复用 DeepSeek 前缀缓存。接口返回的 `prompt_cache_hit_tokens` / `prompt_cache_miss_tokens`（或 `prompt_tokens_details.cached_tokens`）会汇总显示在「AI 对话」状态栏，并写入日志。
* 每条助手回复气泡底部会显示该轮 `缓存命中率 90.9%（2000/2200） · 本次消耗 ¥0.0123`；这些数字随回复保存到 `conversation.json`，重新打开历史记录后仍会显示。接口未返回缓存字段时命中率显示 `—`；非 DeepSeek 官方接口、未知模型或没有 token 用量时费用显示 `—`。

### 回复费用估算（DeepSeek 官方 API）

1.16.0.0 起，插件会按 DeepSeek 官方页面估算每次回复消耗的人民币金额，并在每条助手回复气泡底部显示（保留四位小数）。价格取自 [DeepSeek 模型 & 价格](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/)（取价日期 **2026-12-18**，单位：元 / 百万 tokens）：

| 模型 | 缓存命中输入 | 缓存未命中输入 | 输出 |
|---|---|---|---|
| `deepseek-flash` / `deepseek-v4-flash` / `deepseek-v4-flash-vision-exp` | 高峰 0.04 / 空闲 0.02 | 高峰 2 / 空闲 1 | 高峰 8 / 空闲 4 |
| `deepseek-v4-pro` | 高峰 0.30 / 空闲 0.15 | 高峰 9 / 空闲 4.5 | 高峰 27 / 空闲 13.5 |

* 高峰时段：北京时间周一至周五（不含法定节假日）09:00–12:00、14:00–18:00；其余时段、周末及法定节假日全天为空闲时段（价格为高峰的一半）。
* 已内置 2026、2027 年中国法定节假日（依据国务院办公厅通知）；调休上班的周末仍按周末计空闲时段。更晚年份需要在 `DeepSeekPricing.cs` 中补充节假日。
* 费用 = （缓存命中输入 tokens × 命中价 + 缓存未命中输入 tokens × 未命中价 + 输出 tokens × 输出价）÷ 1,000,000。单次回复内的多次 API 调用按各自实际发生时段分别计费后累计，最终四舍五入保留 **4 位小数**；聊天页展示的 `本次消耗` 与状态栏、`conversation.json` 中保存的 `CostCny` 一致。
* 只对 DeepSeek 官方 `api.deepseek.com` 且模型为上面列出名称的调用计价；第三方网关、其他厂商模型、旧版 `deepseek-chat` / `deepseek-reasoner` 或接口未返回用量时，费用显示 `—`，不会套用官方价格。
* 带图片自动切换到视觉模型时，费用按**实际调用的模型**（例如 `deepseek-flash`）估算，不会按主模型 `deepseek-v4-pro` 的高价计算。
* 仅计算模型 token 费用；插件未调用 DeepSeek 的 Search/Fetch、文件解析/OCR、TTS/ASR 等另行计费的接口。价格、时段或节假日调整后需要同步更新 `DeepSeekPricing.cs`。
* 跨请求只会把最终的 `user`/`assistant` 写入 `conversation.json`；插件内部生成的实时上下文消息和工具轮次不会持久化。
* 本地聊天记录保存在插件配置目录的 `conversation.json`（只存文本，不存图片），上限 200 条 / 约 120000 字符；**即使关闭「携带上下文」也会继续保存历史**，方便之后回看。
* 「AI 对话」页面会在打开时加载历史并显示成聊天气泡，可以向上滚动查看；右侧有「回到底部」。顶部「清空对话」会清空当前页面和 `conversation.json`。
* 「AI 对话」页面的「携带上下文」开关控制是否把历史发给模型；「上下文长度」下拉框控制最多携带最近多少条（0–60，0 表示只发送本轮消息）。
* 长期记忆在 **AI 组件设置 → 记忆与对话数据** 中管理：「查看记忆」「清空记忆」管理 `memory.json`，「导出记忆（JSON）」「导入记忆（JSON）」用于在机器之间迁移。
* 多轮对话默认开启：回答里带 `ask`（提问）时，下一条用户消息会带着前文继续；模型也能引用上一轮说过的话。
* 长期事实仍走 `memory.json`（见下文），与短期对话上下文互补。

## 图片输入

* 点「添加图片」选择 PNG / JPEG / GIF / WebP / BMP，最多 4 张、单张 10MB；附件按原始文件的完整字节读取，**不缩放、不裁剪、不重编码**，以 `image_url`（`data:image/...;base64,...`）随下一条消息发送。
* 1.17.0.0 起，每个 `image_url` 显式携带 `"detail": "high"`，要求接口按原图完整大小处理而不是缩略图（DeepSeek 文档中 `high` 等价于 `original`，保留原图；`low` 才会把图片缩成 512×512 的缩略图）。最终采样尺寸仍由接口/模型决定。
* 1.18.0.0 起，DeepSeek 官方接口下若主模型是已知不支持图片的纯文本模型（`deepseek-v4-pro`、`deepseek-chat`、`deepseek-reasoner`），带图片的提问会**仅本轮自动改用视觉模型**（默认 `deepseek-flash`），并在对话区显示提示；纯文字对话继续使用主模型。若模型仍回复“不支持图片/看不到图片”，请确认接口是官方 `api.deepseek.com` 且视觉模型填写正确。第三方接口无法自动判断模型能力，需自行把模型设为支持视觉的型号。
* 1.19.0.0 起，模型默认还会收到《从图片新建课表与时间表》技能：用户本轮发来课程表/作息表图片并要求新建时，先 `get_profile` 看已有时间表、课表和科目，再把作息图整理成 `items`、课程表整理成 `days`，调用 `create_weekly_timetable` 真正写入，而不是只描述图片或让用户重新打字。图片仍不进入历史；后续追问若未重新附图，模型会请用户重新发图。
* 对话区只把预览缩小到 96 像素高显示，显示用的缩略图不会被发送；图片不写入 `conversation.json`，成功后清空待发送列表。
* 请使用支持视觉的模型与接口；模型不支持时接口通常会返回错误，插件会把错误原样显示。
* 图片发送过程中若请求失败，图片会保留，方便重试；点「清除图片」可手动移除。

## 模型回复格式（协议）

每一轮模型只输出**一个 JSON 对象**，插件据此执行：

```json
{
  "thought": "可选：一句话说明计划",
  "actions": [
    { "tool": "get_lesson_state", "args": {} },
    { "tool": "send_notification", "args": { "title": "提醒", "body": "下节课是数学", "speak": true } }
  ],
  "reply": "已提醒大家下节课是数学。",
  "ask": "需要用户补充信息时的提问（与 reply 二选一）"
}
```

规则要点：

* `actions` 与 `reply`/`ask` 至少要有一个；一轮最多 5 个动作、最多 30 轮；
* 出现 `reply` 或 `ask` 即结束本次请求，插件把文本展示给用户；
* 动作按顺序执行，单个动作失败不会中断其余动作，失败信息会回传给模型；
* 模型没按 JSON 输出（非空的纯文本/格式错误）时，插件会追加纠正消息重试（最多连续 2 次）；仍失败则明确提示“未能执行任何操作”，不会把纯文本当成已完成的操作结果展示。
* 1.20.0.0 起，**模型没有返回正文（content 为空）或 `finish_reason=length` 把正文截断得不是完整 JSON，不再当作协议失败**：DeepSeek 思考模式会先只返回 `reasoning_content`，或思考用完 `max_tokens` 预算。插件不会追加“你返回了空内容”的消息，也不会因为连续两轮没回复就中止；保留原上下文继续请求，界面提示“模型仍在思考，继续等待…”。DeepSeek 官方思考模型的预算至少 16384，遇到 length 时自动翻倍（最高 131072）。仍受总轮次上限 `MaxRounds` 和用户点「停止」约束。

可靠性与状态感知（1.6.0.0 起）：

* 请求会带上 `response_format: {"type":"json_object"}`；接口不支持时会自动退回普通模式重试一次；
* system 提示词保持静态（工具清单、技能、规则、语气、轮次上限），每轮不再重写；当前时间、课表状态、当前/下一节课、今日课表、设置摘要、定时任务、记忆改为末尾「实时上下文」消息，每轮追加最新值，旧消息不修改；
* 历史消息只追加不修改，工具调用前的请求可作为后续请求的完整前缀；
* 跨请求历史里的 `assistant` 消息以 JSON 协议格式保存（`{"reply":"..."}` / `{"ask":"..."}`），旧版纯文本历史会在读取时自动迁移，避免模型模仿纯文本回复；
* 限流/临时网络错误/超时会自动重试一次；非空的纯文本或格式错误会要求模型重新按 JSON 输出；空正文/仅思考内容则保留上下文继续等待，不算格式失败；
* 提示词新增“真实性与执行确认”规则：只有工具观察结果明确“成功”才能说已完成，失败必须如实告知；
* 提醒/语音等工具成功与否以实际执行结果为准（提醒未显示会返回失败，不再假成功）。

完整字段、校验顺序、错误处理与示例见 [`docs/protocol.md`](docs/protocol.md)；
**CASL 自动化语言**的设计、SuperAutoIsland 源码分析与测试见 [`docs/casl.md`](docs/casl.md)；
SuperAutoIsland 集成的版本兼容、cron 语义与已知限制见 [`docs/superautoisland.md`](docs/superautoisland.md)；
给大模型看的系统提示词见 [`prompts/system-prompt.md`](prompts/system-prompt.md)，它以**内嵌资源**打包，
运行时可被替换为自定义版本（重新构建即可），插件会把工具清单、默认 skill、语气、轮次上限等静态内容注入其中；记忆、当前时间、课表等动态内容通过「实时上下文」消息注入。
默认 skill 位于 [`skills/classisland-automation.md`](skills/classisland-automation.md)，同样作为内嵌资源随插件加载。

## 长期记忆

* 存放在插件配置目录的 `memory.json`，最多 200 条，按创建时间淘汰最旧的；
* 分为 `fact`（事实）/ `preference`（偏好）/ `event`（事件）/ `request`（长期要求）；
* 每次对话都会把最近的记忆注入「实时上下文」消息；
* 用户说「记住 / 以后 / 每次 / 别忘」时，模型会调用 `memory_save`；
* 记忆只在本地保存，不会上传到配置的 API 服务之外的地方（对话内容本身会发给 API）。
* 可迁移 JSON：`memory_export_json` 或设置页「导出记忆（JSON）」会生成 `format=aiisland-agent-memory`、`version=1` 的 JSON，包含 `items[].kind/text/createdAt`，不包含对话历史、API Key、课表或定时任务。导入采用**合并去重**，不会删除现有记忆；超过 200 条时跳过放不下的条目并报告。旧版 `memory.json` 数组也可以直接导入。

## 定时任务

* 存储在 `schedules.json`，支持 `once`（一次性）、`daily`（每天）、`weekdays`（周一到周五）、`weekly`（每周几）；
* 到点后自动把任务里的 `instruction` 作为一次独立请求发给模型，执行结果通过 ClassIsland 原生提醒展示；
* 任务里的指令必须是「未来某刻单独执行也能看懂」的中文，例如「提醒同学们下课后把作业交到讲台」；
* 同一任务不会并发执行，进程重启后继续生效；单次执行超过 3 分钟会被取消。

## 档案、课表与时间表编辑

模型现在可以完整管理 `data/Profiles/*.json` 里的档案内容。所有工具都接受可选的 `profile` 参数（档案文件名或名称，省略表示当前档案）：

- **档案**：`get_profile`（查看档案内容摘要）、`create_profile`（新建空白档案或从已有档案复制）、`update_profile`（显示名/选中课表群）、`rename_profile`、`delete_profile`（需 `confirm:true`，禁止删除当前档案）；切换当前档案仍用 `switch_profile`。
- **时间表**：`list_time_layouts`、`get_time_layout`、`create_time_layout`、`update_time_layout`、`delete_time_layout`。`items` 支持 `start`/`end`/`type`（0 上课、1 课间、2 分割线、3 行动）/`hidden`/`default_subject`/`break_name`；整体替换时会同步调整使用该时间表的课表节数与科目。被课表引用的时间表不能直接删除。
- **课表**：`get_class_plan`、`create_class_plan`、`update_class_plan`、`delete_class_plan`。支持改时间表、`week_day`（0–6 或 周日..周六 / sun..sat）、多周轮换、课表群、启停、`classes` 整表科目；删除被预定时段或当前正在使用的课表会被拒绝。
- **科目与课表群**：`create_subject` / `update_subject` / `delete_subject`、`create_class_plan_group` / `update_class_plan_group` / `delete_class_plan_group`；被课表引用的科目/群不能删除。
- **预定课表**：`set_ordered_class_plan` / `remove_ordered_class_plan` 按日期指定课表（写入 `OrderedSchedules`）。

建议流程：先 `get_profile` 看全貌，再用 `get_time_layout` / `get_class_plan` 读取待改结构；写操作会保存到对应档案。ClassIsland 会为档案保留 `.bak`，但删除/整体替换仍请先确认；当前档案的改动通过 ClassIsland 档案服务保存，切换档案后建议刷新课表或重启生效。

### 从图片自动识别并新建整套课表（1.19.0.0）

用户最常见的说法是“根据这两张图片新建课表和新的时间表”。插件为此内置了新技能 [`skills/classisland-timetable-from-image.md`](skills/classisland-timetable-from-image.md)，并把完整流程写进系统提示词：

1. 只有本轮实际附带的图片可见；模型先分辨**课程表**（星期几 × 第几节 × 科目）和**作息时间表**（起止时间），逐天逐节识别；看不清的格子会询问，不会编造。
2. 先 `get_profile` 查看已有名称和科目，避免重名并复用已有科目。
3. `items` 是全天时间点：`type:0` 为上课节次（正课、早自习、晚自习等），`type:1` 为课间/大课间/午休（可带 `break_name`）。相邻时间点首尾相接，两节课之间没写的时间空档会补成课间；单个时间点（如“22:30 熄灯”）不硬凑成课。
4. **ClassIsland 每张课表只对应一个星期几**：图片里有几天有课，就建几张课表（例如周一至周五 → 5 张），它们共用同一个新时间表。
5. `days` 每个上课日一项：`week_day`（周一…周日 / 1..6、0）、`name`、`classes`。`classes` 按 `items` 里 `type:0` 的顺序逐节写科目名，**长度必须等于 `type:0` 数量**；空课写 `""` 占位。
6. 一次调用 **`create_weekly_timetable`** 完成整套写入：新建时间表 → 自动补建 `classes` 中缺失的科目（`create_missing_subjects` 默认 true；已有同名科目复用）→ 为每个上课日新建课表并填好科目 → 保存档案。失败会说明具体哪一天哪一节/哪个名称冲突，可修正后重试；同名时间表/课表不会被覆盖。成功后模型会用 `get_profile` 等核对再汇报节数、天数和新建的科目。

单独的新建/修改仍可用 `create_time_layout`、`create_class_plan`、`create_subject` 等单步工具；只改已有结构用 `update_*`。相关实现见 `src/Agent/ToolCatalog.WeeklyTimetable.cs`。

## CASL 自动化脚本语言

CASL（ClassIsland Automation Script Language）是本插件自研的自动化脚本语言和解释器，不依赖 SuperAutoIsland 的 Jint 运行时，也不需要用户安装 SAI。模型默认会收到插件内置的 [`skills/classisland-automation.md`](skills/classisland-automation.md) 技能，因此普通的“定时/事件 + 条件 + 一组行动”自动化会优先用 CASL 完成。

### 语言与能力

- 语法接近精简的 JavaScript/C：`let` / `const` / `var`、`if` / `else if` / `else`、`while`、`repeat ... as i`、`break` / `continue` / `exit`、列表、映射、成员与下标访问、函数调用；`await` 可写可不写，`===` / `!==` 也支持，方便模型迁移 SAI 经验。
  - 内置函数：`action`、`rule`、`ai_judge`、`ai_judge_all`、`notify`、`speak`、`switch_layout`、`subject_id`、`get_setting`、`sleep`、`now`、`today`、`len`、`contains`、`log`、`assert`，以及 SystemTools 后台人脸监控控制语句 `face_monitor_start`、`face_monitor_stop`（2.5.1.0+）。
 - `action(id, settings)` 调用已注册的 ClassIsland / ExtraIsland / SAI / SystemTools 联动行动；`rule(id, settings)` 判断已注册规则；`switch_layout`、`notify`、`subject_id` 等把最常用的自动化操作做成内置函数。
  - 后台多脸监控：`await face_monitor_start({ deviceName, faceOutputFolder, fps, ... })` 启动 SystemTools 的低帧率本地人脸捕捉（立即返回），`await face_monitor_stop()` 停止。监控只做本地 YOLO 检测 + Dlib 去重，**不调用线上 AI**；每次捕捉到新脸把**整帧**平铺输出到 CASL 指定的 `faceOutputFolder`（无 event 子目录/session 文件），同一张脸只捕捉一次；再由 CASL 的 **`ai_judge_all(问题, faceOutputFolder)`** 遍历整个文件夹、逐张判断并删除已处理图片。完整字段与示例见 [skills/classisland-automation.md](skills/classisland-automation.md) 的「后台人脸监控」。
- 支持行动、规则和触发器的统一查询：`list_classisland_actions` / `describe_classisland_action`、`list_classisland_rules` / `describe_classisland_rule`、`list_classisland_triggers`。
- 单脚本上限：200,000 字符、200,000 个执行步骤、100,000 次循环；`casl_run` 单次约 120 秒超时。脚本出错会立即中止并返回带行号列号的错误。

### 模型怎么用

1. 用 `list_classisland_triggers`、`list_classisland_rules` / `describe_classisland_rule`、`list_classisland_actions` / `describe_classisland_action` 查清能力和字段；
2. 写脚本，先 `casl_validate` 校验语法；
3. 立即执行或试运行用 `casl_run`；创建任务用 `casl_create_task`，触发方式三选一：
   - `when`：`once` / `daily` / `weekdays` / `weekly`，由 AIIsland Agent 调度器直接解释执行，不依赖 ClassIsland 自动化总开关；
   - `cron`：5 段循环，交给 ClassIsland 的 `classisland.cron` 触发器；
   - `trigger_id`：课间、上课、放学、启动、间隔等任意已注册触发器，设置通过 `trigger_settings` 传入，需要自动化总开关开启；
4. 用 `casl_list_tasks` 核对，必要时 `casl_remove_task`。任务源码随任务保存，事件/定时触发时由注册的 ClassIsland 行动 `aiisland.automation.casl` 直接解释执行，不再请求 AI。

示例：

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

用 `casl_create_task` 把上面的脚本绑定到 `trigger_id: "classisland.lessons.onBreakingTime"`，就得到一个课间按科目切布局的自动化；不需要创建多个定时任务，也不需要 SAI 项目。

### AI 判断与事件触发（1.23.0.0）

可以把 AIIsland 的模型当作一个**二分类判断器**：提交一句问题和可选图片，模型明确回答 yes 或 no，CASL 据此决定是否继续执行。有两种用法：

1. **在脚本里直接分支**（最简单，不依赖 ClassIsland 自动化总开关）：

   ```casl
   // SystemTools.ScreenShot 的 settings 字段是 saveFolder；它会把截图保存为“屏幕截图日期-时间.png”
   await action("SystemTools.ScreenShot", { saveFolder: "C:\\AIIsland-Shots" });

   // 第二个参数传目录时自动取其中最新的一张图片；第三个参数是事件主题，只有传了才会发布触发事件
   const matched = await ai_judge("当前屏幕里是否有一个正在运行的游戏窗口？", "C:\\AIIsland-Shots", "screen-game");
   if (matched) {
       await action("SystemTools.SetVolume", { volumePercent: 20 });
   } else {
       log("AI 判断为否：不调整音量");
   }
   ```

   `ai_judge(问题, 图片?, 主题?)` 返回布尔 `true`（yes）或 `false`（no）。图片参数可以是省略 / `null`（纯文字判断）、一个文件路径、最多 4 个路径的列表，或一个目录（取最近修改的图片）；支持 PNG / JPEG / GIF / WebP / BMP，单张最多 10MB，按完整原图字节发送。带图时使用 AIIsland 的视觉模型自动路由，不带图时用主模型。

   **批量遍历整个文件夹并清空**：用 `await ai_judge_all(问题, 文件夹)`（如配合 `face_monitor_start` 的 `faceOutputFolder`）。它会枚举该目录顶层所有 PNG/JPEG/GIF/WebP/BMP，**逐张各请求一次 AI**，每张成功后立即删除该图片，全部成功时文件夹里的图片已清空；返回 `true` 表示至少一张 yes，全部 no 或目录为空返回 `false`。某张失败会中止，已处理图片已删除，失败/未处理图片保留供重试；不支持主题参数（需要条件联动请用返回值 `if (any) { ... }`）。判断期间新写入的图片不在本次快照内、不会被删除；想确保整批清空，先 `face_monitor_stop()` 再判断。`ai_judge` 的目录模式仍只取最新一张且不清理（旧任务保持兼容）。

  每次调用都是**一次独立的无状态请求**：不带聊天历史，不让模型执行工具，只要求其返回 `{"answer":"yes|no","reason":"..."}`。提示词要求证据不足、看不清或不确定时回答 `no`。返回值只接受明确的 yes/no；网络错误、API 报错、空回复、含糊回答都会**报错并中止脚本**，不会冒充 `false`，也不会触发后续动作。每次调用会产生一次模型费用，但不写入聊天记录，也不计入聊天气泡的 token 统计。

2. **把判断结果当作真正的 ClassIsland 触发器**（适合一个判断驱动多个工作流）：

   - AIIsland 注册了触发器 **「AIIsland · AI 判断结果」**，id 为 `aiisland.trigger.aiDecision`；设置字段 `Topic`（主题，默认 `default`）和 `ExpectYes`（`true` 只在 AI 明确回答 yes 时触发，`false` 只在 no 时触发）。主题不区分大小写。
   - 当 `ai_judge(问题, 图片, "主题")` 带有非空主题并得到明确结果时，会把结果发布给所有已加载且主题、期望回答都匹配的触发器实例。只有明确 yes/no 才发布；失败/含糊不会触发。没有订阅者也会正常返回布尔结果，事件不持久化、不重放。
   - 也可以不写 CASL，在 ClassIsland 自动化编辑器的行动菜单中选 **「AIIsland：用 AI 判断（是 / 否）」**（`aiisland.automation.aiJudge`），设置 `Question`、`ImagePaths`（每行一个路径或目录）、`Topic`。它计算并发布事件，不直接控制系统；再接一个「AIIsland · AI 判断结果」触发器即可按回答分支。也可以在 CASL 里用 `action("aiisland.automation.aiJudge", { Question: "...", ImagePaths: "...", Topic: "..." })` 调用它。

   例如先由另一个定时/事件工作流或手动执行：

   ```casl
   await ai_judge("图中是否是一张需要锁屏的通知？", "C:\\AIIsland-Shots", "lock-check");
   ```

   再创建一个事件工作流（或让 AI 用 `casl_create_task` 创建）：

   ```json
   {
     "name": "AI 判断是后降低音量",
     "source": "await action(\"SystemTools.SetVolume\", { volumePercent: 15 });",
     "trigger_id": "aiisland.trigger.aiDecision",
     "trigger_settings": { "Topic": "lock-check", "ExpectYes": true }
   }
   ```

   这个事件工作流只在 `lock-check` 主题收到明确 **yes** 时执行；把 `ExpectYes` 改为 `false` 则只在 no 时执行；不匹配的结果不会触发。**事件触发器需要 ClassIsland 自动化总开关开启**，`CaslRunAction` 还受 AIIsland 的 CASL 总开关约束。不要在订阅了某主题的 CASL 工作流里再用同一主题调用 `ai_judge`，否则会自我循环；只做条件时省略第三个参数即可。实时上下文消息现在会显示 ClassIsland 自动化总开关状态；创建事件任务前也会由工具检查。

#### 联动 SystemTools 的系统控制

[SystemTools](https://github.com/Programmer-MrWang/SystemTools) 与 AIIsland 都是独立的 ClassIsland 插件；AIIsland 通过同一个 `IActionService` 调用 SystemTools 注册的行动，不需要改它的 DLL 或给它打补丁。已对照 **SystemTools 2.5.1.0** 源码并使用本机已安装版本联调。在「AI 对话」里让 AI 先查后调，查询工具返回的当前结果如下：

```text
list_classisland_actions { "query": "SystemTools" }
describe_classisland_action { "id": "SystemTools.SetVolume" }
```

返回的字段名就是 `action` 的 settings 键（SystemTools 很多设置是 **camelCase**，不要擅自改成 PascalCase）。2.5.1.0 中常用的入口例如：

| 系统行动 id | settings 示例 | 作用 |
|---|---|---|
| `SystemTools.SetVolume` | `{ "volumePercent": 25 }` | 设置系统音量 0–100 |
| `SystemTools.AdjustScreenBrightness` | `{ "brightnessPercent": 50 }` | 调整屏幕亮度 0–100（取决于硬件支持） |
| `SystemTools.ScreenShot` | `{ "saveFolder": "C:\\AIIsland-Shots" }` | 截取主屏幕并保存 PNG；之后可把该目录传给 `ai_judge` |
| `SystemTools.LockScreen` | `{}` | 锁定屏幕（危险操作，先确认） |
| `SystemTools.ToggleWorkflow` | `{ "targetWorkflowName": "工作流名", "enableMode": false }` | 启用 / 禁用另一条 ClassIsland 自动化（`enableMode` 可省略表示切换） |
| `SystemTools.TriggerCustomTrigger` | `{ "triggerId": "标记" }` | 配合 SystemTools 自带「行动进行时」触发器的旧联动方式 |

SystemTools 还提供窗口操作、模拟键鼠、主题 / 壁纸 / 文件 / 电源等行动；**实际可用集合取决于它的安装与启用状态**，以 `list_classisland_actions` 与 `describe_classisland_action` 的当前结果为准。若查询不到，说明未安装或在 SystemTools 设置中禁用了对应功能，应如实告诉用户。截图、锁屏、重启、关机、结束进程等仍受系统提示词的安全确认约束；不要因为 AI 说 yes 就绕过确认。

**1.23.0.0 验证**：Release 构建 0 警告 / 0 错误；无窗口烟测 64/64 通过（包含 `ai_judge` 真/假分支、失败中止、严格解析、视觉模型路由、原图完整字节、主题事件、目录取最新图、缺失图片、两个 AI 判断设置控件实例化等）。另外在真实 ClassIsland 进程中用一张红色圆形测试图走通：真实视觉模型判断 yes → `aiisland.trigger.aiDecision`（主题 + ExpectYes 匹配）→ 该触发器的 CASL 行动 → `SystemTools.ToggleWorkflow` 确实禁用指定目标工作流；期望 no 的订阅者没有被触发，测试工作流和自动化总开关随后已恢复。完整设计见 [`docs/casl.md`](docs/casl.md)。

在开发机实测后，为让事件触发器可直接使用，ClassIsland 的自动化总开关最终处于打开状态，`Default` 自动化配置为空且没有保留自检工作流。该开关是每台电脑的本机配置，**不随这个发布包迁移**：新电脑请到 ClassIsland 的自动化设置中确认总开关已打开，否则 `aiisland.trigger.aiDecision` 事件工作流不会触发；只想使用 CASL 里 `if (await ai_judge(...))` 直接分支的话不受此开关影响。

### 界面与桌面快捷方式

设置窗口里拆成两个菜单项：

- **AI 对话**（`aiagent.chat`）：聊天记录、输入框、图片附件、上下文开关与长度、右侧「大模型 Skills / 定时任务 / CASL 自动化」三个入口；
- **AI 组件设置**（`aiagent.settings`）：CASL 总开关、API 与模型、记忆与对话数据。

「AI 对话」页面和 CASL 任务对话框使用同一套卡片式视觉：

- 聊天记录加载历史聊天气泡，可向上滚动查找；顶部有「回到底部」「清空对话」；
- 右侧三个按钮分别打开 Skills 查看窗口、Agent 定时任务查看窗口、CASL 任务控制窗口；
- 「上下文长度」位于聊天输入区下方，可选 0/5/10/20/30/40/60 条历史消息；
- 卡片、边框和强调色跟随 ClassIsland 深浅主题切换；`携带上下文`、`回答后语音播报`、`回答后弹出提醒` 使用 ToggleSwitch；
- **1.21.0.0 起**桌面的 **AI 对话** 快捷方式指向 `classisland://plugins/aiagent/compact`（等价于 `ClassIsland.exe --uri "classisland://plugins/aiagent/compact"`）。插件启动时向 ClassIsland 注册该 URI 路由；ClassIsland 的单实例 IPC 会把 URI 转到已运行的实例，打开独立的 `AgentCompactChatWindow`（约 500×740，居中、显示在任务栏；重复双击只激活已有窗口）。精简窗口另行收紧了卡片间距与内边距，隐藏了上下文说明文字，小屏也能完整显示全部控件。
- 精简聊天窗口只保留三类功能：**对话**（聊天记录、回到底部、清空对话、输入、发送、停止）、**图片**（添加/清除、缩略预览、原图完整字节发送）和**上下文**（携带上下文开关、上下文长度）。不包含右侧 Skills / 定时任务 / CASL 入口，也不显示语音播报、回答后弹出提醒等选项；这些仍可在「设置 → AI 对话」的完整页面使用。精简窗口与设置页共用同一份 `conversation.json`、上下文设置和 `AgentService`。
- 快捷方式使用插件自带的 `icon.ico`（由 `icon.png` 生成的多尺寸图标）；若桌面快捷方式丢失，可手动把目标设为 `<ClassIsland 程序目录>\ClassIsland.exe`，参数填 `--uri "classisland://plugins/aiagent/compact"`，起始位置填 `<ClassIsland 程序目录>`。
- **1.22.0.0 起**插件换用重新绘制的新图标：以 ClassIsland 原标志的等距三层卡片（白/冰蓝面板、深蓝灰侧面、层叠阴影）为风格基础，前卡右侧的重点色块改为 DeepSeek 蓝渐变圆角徽标，内嵌官方蓝鲸轮廓（白鲸、眼睛与腹部留白完整可见）。`icon.png` 为 256×256 透明 PNG，`icon.ico` 含 16/24/32/48/64/128/256 多尺寸，`icon.svg` 为可编辑的矢量源文件；窗口图标与桌面快捷方式也同步使用新图标。

### 手动启用 / 停用 CASL

- 在 **设置 → AI 组件设置** 顶部的「CASL 自动化」卡片里，有一个全局 `ToggleSwitch`；任务对话框顶部也有同一个总开关，状态实时保存在 `agent-settings.json` 的 `EnableCasl` 字段。
- 关闭后：AIIsland Agent 调度器会跳过 `when` 时间任务，ClassIsland 自动化事件/cron 任务里的内部 CASL 行动也会静默跳过；`casl_run` 和 `casl_create_task` 会返回「已被用户禁用」的失败结果。**已有任务、脚本和触发绑定全部保留**，重新打开后按原规则继续执行（关闭期间错过的 `once` 任务不会补跑）。
- 关闭期间 `casl_list_tasks`、`casl_remove_task` 仍可用；实时上下文消息会告诉模型「CASL 已禁用」，避免模型继续创建。
- 任务对话框里的每个任务还有独立开关：时间任务修改 `schedules.json` 的 `Enabled`，ClassIsland 自动化任务修改工作流 `ActionSet.IsEnabled`；包含非 CASL 行动的混合工作流不能在这里启停，需要到 ClassIsland 自动化设置里编辑。

### 在设置页查看所有 CASL 任务

在 **设置 → AI 组件设置** 顶部 CASL 卡片点击 **「查看任务」**，或在 **AI 对话** 右侧点击 **「CASL 自动化」**，会打开现代化的任务对话框：

- 顶部有统计胶囊（全部 / Agent 调度器 / ClassIsland 自动化 / 已停用）、CASL 总开关和刷新；关闭总开关或 ClassIsland 自动化总开关时会显示醒目提示；
- 左侧可按任务名、ID、引擎或触发器搜索；任务卡片显示引擎、触发摘要与启用状态；
- 右侧显示任务 ID、执行引擎、状态、触发器/下次触发、条件状态、脚本长度和完整源码，源码可一键复制；
- 右侧「已启用 / 已停用」开关可单独启停选中任务；`when` 任务与 `cron`/事件任务分别标注引擎；
- 对话框不提供删除；增删仍由 AI 的 `casl_create_task` / `casl_remove_task` 完成。

设计与实现细节、SuperAutoIsland 源码对比见 [`docs/casl.md`](docs/casl.md)，完整的语言用法和示例见 [`skills/classisland-automation.md`](skills/classisland-automation.md)。

## SuperAutoIsland 自动化

> 普通自动化优先使用 CASL；以下 SAI 路径用于用户明确要求 SuperAutoIsland / Blockly / JavaScript 项目，或需要 SAI 专有数据积木的场景。

除了 AIIsland Agent 自己的 `add_schedule`（到点让 AI 执行一句自然语言指令），插件还可以直接创建 **SuperAutoIsland（SAI）自动化任务**：

1. 先用 `sai_list_blocks` 查看 Blockly 类别与积木（ClassIsland / ExtraIsland / SuperAutoIsland 的行动、规则、数据），用 `sai_describe_block` 查 id、字段、枚举和动态选项来源；
2. 用 `sai_list_projects` 查看已有 SAI 项目，或用 `sai_create_javascript_project` 新建一个由 JavaScript 驱动的行动项目；
3. 要**立即执行一次**，项目创建后调用 `run_sai_project`；这不会创建循环任务；
4. 要**定时**，用 `create_sai_automation_task` 为项目设置时间：传 `when`（一次性 / 每天 / 工作日 / 每周，由 AIIsland Agent 调度器直接运行）或传 `cron`（5 段循环，交给 ClassIsland 自动化）；
5. 要**事件触发**，先用 `list_classisland_triggers` 查触发器，再传 `trigger_id` 和必要的 `trigger_settings`（例如课间休息时 `classisland.lessons.onBreakingTime`、ExtraIsland 间隔触发 `extraIsland.trigger.timePassed`）；
6. 用 `list_sai_automation_tasks` 核对，必要时用 `remove_sai_automation_task` 删除任务（不会删除 SAI 项目）。

SAI 项目 JavaScript 的写法：用 `await callAction("行动id", { ... })` 调 ClassIsland / ExtraIsland / SAI 行动，用 `await getRuleState(...)` 判断规则、用 `await getData(...)` 读取数据，必要时配合 `console`/`logger`；字段名、枚举和动态选项由 `sai_describe_block` 给出，`list_classisland_actions` / `describe_classisland_action` 仍可用于查看注册行动全集。

版本说明：

* 目前安装的 SuperAutoIsland 0.1.4.2 没有独立的 JavaScript 项目类型，也没有 MCP 服务。插件会通过反射调用已加载的 SAI 项目接口：把 JS 保存为一个 Blockly 项目的 `.js`，运行任务时由 SAI 的「运行 Blockly 项目」行动执行该 JS。**不要在 SAI 的 Blockly 编辑器里重新保存这样的项目**，否则生成的空工作区代码会覆盖 JS。
* 新版 SuperAutoIsland 若提供 `JavaScriptAction` 项目类型，会自动改用该类型保存 JS，不需要 MCP 开关。
* 触发规则有四种路径：
  - 立即执行一次：用 `run_sai_project` 直接调用项目，不创建定时任务。
  - `when`：交由 AIIsland Agent 自带的调度器直接运行项目，支持 `once`、`daily`、`weekdays`、`weekly`。一次性任务必须用这种方式；不依赖 ClassIsland 自动化总开关，也不会出现在 ClassIsland 自动化面板中。
  - `cron`：使用 ClassIsland 自带的 `classisland.cron` 触发器，5 段（分 时 日 月 周，本地时间），例如工作日 16:20 是 `20 16 * * 1-5`；支持复杂循环，需要 ClassIsland 自动化总开关开启。`when` 与 `cron` 都是定时规则，不会立即执行；立即执行用 `run_sai_project`。
  - `trigger_id`：创建带任意已注册触发器的 ClassIsland 自动化工作流（课间休息、上课、放学、启动、间隔触发等），可带 `trigger_settings`；需要自动化总开关开启。条件判断和动作都写在 SAI JavaScript 里（规则用 `getRuleState`，行动用 `callAction`，数据用 `getData`）。
* `sai_create_javascript_project` 只保存代码，不验证运行效果；需要实际运行时请在 SAI 或自动化设置中测试。

## 环境要求

| 依赖 | 版本 |
|---|---|
| ClassIsland | 2.x（开发基于 2.1.0.1，`apiVersion: 2.0.0.0`） |
| 操作系统 | Windows |
| 大模型接口 | 任意 OpenAI 兼容 `/chat/completions`（需要自己填 API Key） |
| SuperAutoIsland（可选） | 用于创建 SAI 自动化项目与任务；未安装时其余功能不受影响 |
| SystemTools（可选） | 用于 CASL 的系统控制联动；对照 2.5.1.0 源码并实测，未安装时其余功能不受影响 |

## 安装

1. 把**打包产物**（`dist\AIIsland.Agent` 里的全部文件，或解压后的 zip 内容）放进
   `<ClassIsland 程序目录>\data\Plugins\AIIsland.Agent\`（安装版为对应用户数据目录下的 Plugins）。
   目录里必须同时有：
   - `AIIsland.Agent.dll`
   - `AIIsland.Agent.deps.json`（ClassIsland 通过 `AssemblyDependencyResolver` 加载插件，缺这个文件会报
     `Failed to locate managed application`）
   - `manifest.yml`、`icon.png`、`README.md`

   > 不要把源码目录（含 `src/`、`obj/`、`bin/`）直接复制进 Plugins：DLL 不在插件根目录时同样会报
   > `Failed to locate managed application`。
2. 重启 ClassIsland，在「设置 → 插件」确认 AIIsland Agent 已加载；
3. 打开 **设置 → AI 组件设置**，填入接口地址、模型和 API Key；再打开 **设置 → AI 对话** 发一句话测试。

## 使用

1. 【设置 → AI 组件设置】填好 API 设置；【设置 → AI 对话】开始聊天（也可以双击桌面的「AI 对话」快捷方式）；
2. 在 **AI 对话** 页面输入要求，回车或点「发送」；可选「携带上下文」、图片附件、上下文长度；
3. 页面会显示模型调用了哪些工具、参数与结果，最后给出回答；可随时「停止」；
4. 上翻聊天记录可查看历史；右侧「大模型 Skills」查看技能， 「定时任务」查看 Agent 调度任务，「CASL 自动化」打开任务控制窗口；
5. 「清空对话」清空本地历史；长期记忆、API 与 CASL 总开关在 **AI 组件设置** 里管理。

### 口语理解

* 可以直接说日常口语，例如「更改主界面布局」会被理解为切换**主界面组件配置方案**，不会去改课表档案或猜设置名；「弹一下 / 播报 / 记一下 / 到点做」等说法也都有对应映射。
* 只有在对象不明确、存在多个同样合理的改法，或操作危险 / 不可逆时才会追问；用户已经把对象和动作说清楚的普通提醒不会重复确认。
* 逻辑自动化（条件、提醒、切布局、事件触发等）默认用 CASL：立即执行用 `casl_run`，定时/事件任务用 `casl_create_task`；明确指定 SAI/Blockly 项目时才走 SAI 工具。

## 权限与隐私

* **API Key 以明文形式保存在本机**插件配置目录的 `agent-settings.json` 中，请勿把该文件和配置目录分享给别人；
* 只发送必要内容：用户要求、图片、对话历史、工具清单、记忆、工具返回的课表/时间结果会发送给**你配置的 API 服务**；
* 插件自身不访问其他网络地址（除了你填写的接口地址）；
* 记忆、定时任务、对话上下文、设置全部保存在本地插件目录；
* 写操作不再有额外开关限制，模型可以直接调用全部工具；设置可操作全部公开属性（复杂集合类型仅能查看，不能直接用单值修改）。`SelectedProfile`、`CurrentComponentConfig`、`CurrentAutomationConfig` 受保护，普通 `set_setting` 会拒绝；课表档案内容用 `get_profile` / `create_profile` / `update_*` / `delete_*` 等工具管理，切换当前档案用 `switch_profile`，组件配置切换用 `switch_component_config`（只允许切换到已存在的文件）。

## 构建

需要 Windows、.NET 8 SDK，以及本机已安装的 ClassIsland 2.1.0.1（构建只引用它的程序集，不需要 NuGet 还原）。

推荐用 `build.ps1`：它会自动读取正在运行的 ClassIsland 进程目录，或 `CLASSISLAND_DIR` 环境变量，随后完成构建并生成目录与 zip。

```powershell
.\build.ps1

# 没有运行 ClassIsland 或使用便携版/自定义安装目录时显式指定
.\build.ps1 -ClassIslandDir "C:\Program Files\ClassIsland\app-2.1.0.1-0"

# 也可以设置环境变量
$env:CLASSISLAND_DIR = "C:\Program Files\ClassIsland\app-2.1.0.1-0"
.\build.ps1
```

> 若系统执行策略禁止运行 `.ps1`，可用 `powershell -ExecutionPolicy Bypass -File .\build.ps1` 或 `pwsh -File .\build.ps1`。如果 .NET SDK 在自定义目录，可设置环境变量 `DOTNET_ROOT` 指向 SDK 根目录（或把该目录加入 `PATH`）。

直接使用 `dotnet build` 时请通过 `-p:ClassIslandDir=...` 指定目录：

```powershell
dotnet build .\AIIsland.Agent.csproj -c Release `
  -p:ClassIslandDir="C:\Program Files\ClassIsland\app-2.1.0.1-0"
```

构建产物在 `..\dist\AIIsland.Agent\`，同时会生成可直接解压安装的 `..\dist\AIIsland.Agent.zip`。ClassIsland 程序集都以 `<Private>false</Private>` 引用，不会被打进插件包。

> 不要提交 `agent-settings.json`、`conversation.json`、`memory.json`、`schedules.json` 或 `dist/` 等运行期数据与构建产物；仓库的 `.gitignore` 已排除它们。

## 目录结构

```
AIIsland.Agent/
├─ AIIsland.Agent.csproj          # net8.0，引用 ClassIsland 2.x
├─ manifest.yml                   # 插件清单
├─ icon.png / build.ps1 / README.md
├─ prompts/system-prompt.md       # 大模型系统提示词（内嵌资源，含占位符）
├─ skills/classisland-automation.md # 默认推送的 CASL skill（内嵌资源）
├─ docs/protocol.md               # 回复协议说明
├─ docs/casl.md                    # CASL 语言、实现与 SuperAutoIsland 源码分析
├─ docs/api-notes.md              # ClassIsland 2.1 服务 / 设置 / 提醒 API 调研笔记（开发参考）
├─ docs/superautoisland.md        # SuperAutoIsland 项目/自动化任务集成说明
└─ src/
   ├─ Plugin.cs                   # 入口：注册服务、存储、调度器、提醒提供方、设置页
   ├─ Automation/                 # CASL：词法、语法、AST、解释器、ClassIsland 宿主、AI 判断服务/触发器/行动
   ├─ Agent/
   │  ├─ AgentService.cs          # 协议循环：请求 → 执行 actions → 回传观察结果
   │  ├─ AgentStep.cs             # JSON 协议解析（多动作、容错）
   │  ├─ AgentTool.cs             # 工具与结果模型
   │  ├─ SystemPromptProvider.cs  # 加载/渲染系统提示词
│  └─ ToolCatalog*.cs          # 73 个工具（课程/课表/提醒/设置/定时/记忆/配置/档案编辑/图片新建整套课表/CASL/Blockly 积木）
   ├─ Ai/
   │  ├─ ChatModels.cs            # 消息 / 图片 / 请求参数 / 结果
   │  ├─ DirectApiClient.cs       # OpenAI 兼容 /chat/completions 调用（上下文 + image_url）
   │  └─ ConversationStore.cs     # conversation.json 本地聊天记录与上下文
   ├─ Infrastructure/             # 设置、路径、服务桥、JSON、UI 线程
   ├─ Services/
   │  ├─ AgentNotificationProvider.cs  # 原生提醒提供方
   │  ├─ AgentMemory.cs                # 长期记忆
   │  ├─ ScheduleJob.cs / ScheduleStore.cs / SchedulerService.cs  # 定时任务
    ├─ Views/AgentChatPage.cs / AgentSettingsPage.cs / AgentInfoDialogs.cs / CaslTaskDialog.cs / AiJudgeControls.cs
                                  # 纯代码构建的聊天、组件设置、Skills/定时任务查看、CASL 任务窗口与 AI 判断控件
```

界面与工具列表均为代码构建，插件不需要 Avalonia XAML 编译流程，也不依赖 NuGet 包。

## 已知限制

* 设置与提醒定制依赖 ClassIsland 主程序集（非公开插件 API），ClassIsland 升级到新大版本后需重新编译；
* 课表、时间表和档案现已支持完整增删改（`ToolCatalog.ProfileAdmin.cs`），但这类修改会直接影响 ClassIsland 的运行规则；建议先 `get_profile` / `get_time_layout` / `get_class_plan` 核对，再执行写操作。删除或整体替换前可依赖 ClassIsland 生成的 `.bak` 备份；
* 设置修改覆盖 Settings 上的大部分公开标量设置项（含时间源、更新通道等），但指向磁盘配置文件的 `SelectedProfile`、`CurrentComponentConfig`、`CurrentAutomationConfig` 需走专用工具或在 ClassIsland 内切换，避免误建空档案/空配置；
* 工具协议依赖模型遵循 JSON 指令，能力较弱的小模型可能不稳定，建议使用可用的指令遵循模型；
* 图片输入依赖服务商接口与模型支持，插件只负责按 OpenAI 多模态格式发送；
* 定时任务的执行精度为分钟级（30 秒检查一次），可能迟到最多约 2 分钟（休眠后补触发），单次执行超过 3 分钟会被取消；
* CASL 是面向自动化的精简脚本语言，支持条件、循环、列表/映射和内置函数，但**不支持自定义函数、类、异常捕获**；可用 `action` / `rule` / 内置函数编排任意已注册能力。脚本快照随任务保存在 `schedules.json` 或 ClassIsland 自动化工作流里，`casl_run` 执行日志不持久化；事件/定时任务失败时会显示提醒，成功时不会额外弹提醒；
* CASL 的 `cron` 与 `trigger_id` 任务依赖 ClassIsland 自动化总开关与当前自动化配置；`when` 任务由 AIIsland Agent 调度器执行，不受总开关影响。修改当前自动化配置会影响所有工作流，删除 CASL 任务前请用 `casl_list_tasks` 确认 id；
* `ai_judge` / AI 判断行动每次都会真实请求当前配置的 API 并可能计费；不携带聊天上下文，结果不写入会话/记忆，费用不进入聊天气泡统计。图片原图会上传到该 API；最多 4 张、单张 10MB，事件仅在进程内短暂发布、不持久化。证据不足时模型可能回答 no；接口/解析失败则报错中止，不会静默执行“是”分支。`aiisland.trigger.aiDecision` 需要 ClassIsland 自动化总开关与工作流启用状态，是否可用还取决于当前激活的自动化配置；
* SystemTools 系统行动的实际可用性取决于该插件版本、安装状态、功能启用与设备支持；AIIsland 的 `action()` 原样调用并检查抛出的异常，不代表所有系统操作都成功生效。执行前先用查询工具核对 id 与字段；
* CASL 总开关关闭期间，时间/事件任务暂停且错过的 `when` 一次任务不会补跑；重新启用后按原有规则继续。任务对话框中的单任务启停以及 `casl_remove_task` 都会拒绝混合工作流（同时包含非 CASL 行动），这类工作流需要到 ClassIsland 自动化设置里手动编辑；
* SuperAutoIsland 自动化通过反射调用另一个插件的项目接口，SAI 大版本改动内部接口时可能需要适配；普通逻辑自动化默认已由 CASL 承担，只有明确要求 SAI/Blockly/JS 时才走 `run_sai_project`、`create_sai_automation_task` 等工具；旧版 SAI 的 JS 项目以 Blockly 项目 + `.js` 承载，不能在 Blockly 编辑器里重新保存；
* 一次请求的上下文会随轮次增长，长对话建议拆成多条要求或在「AI 对话」里调小「上下文长度」（`ContextMaxTurns`）。
* 提示词缓存命中率由 API 服务商决定；本插件通过稳定的静态 system 前缀与追加式实时上下文尽量提高可复用前缀，但修改语气、`MaxRounds`/`MaxActionsPerRound`、工具清单、模型或裁剪历史都会让前缀重新预热。接口没有返回缓存字段时，状态栏不显示缓存段，气泡底部显示占位符 `—`。
* 回复费用是按 DeepSeek 官方公开价格和本地内置节假日表估算的参考值，可能因价格调整、计费取整规则、第三方网关或调休安排与实际账单有差异；以 DeepSeek 平台账单为准。
* 每次工具轮次都会在末尾追加一条最新实时上下文快照；长工具链的上下文会比旧版增长稍快（这些历史消息在支持前缀缓存的接口上可复用，缓存命中 token 通常更便宜）。如果接口不支持缓存或用的是小上下文模型，建议拆成多轮对话。

## 常见问题

**启动时日志报 `Dependency resolution failed ... Failed to locate managed application [...\AIIsland.Agent.dll]`**

插件根目录里没有 `AIIsland.Agent.dll`，或缺少 `AIIsland.Agent.deps.json`。常见原因是把源码目录
（含 `src/`、`obj/`、`bin/`）直接复制进了 Plugins。请删除该目录，改为复制 `dist\AIIsland.Agent`
里的全部文件；确认目录中能直接看到 `AIIsland.Agent.dll` 与 `AIIsland.Agent.deps.json`。

**插件列表里显示已禁用 / 目录里出现 `.disabled` 文件**

ClassIsland 会禁用加载失败的插件。修复文件后删除插件目录下的 `.disabled`，或在「设置 → 插件」里重新启用。

**点发送后提示“尚未填写 API Key”/“API 接口地址无效”**

在「设置 → AI 组件设置」填写完整的接口地址、模型名称和 API Key；Key 输入框是掩码显示。
如果接口返回 HTTP 错误，插件会把服务商返回的错误信息（如 Key 无效、模型不存在、余额不足）显示在对话区。

**模型不响应工具调用、总是输出自然语言**

当前模型对 JSON 指令的遵循度不足。换一个更强的模型，或检查系统提示词（`prompts/system-prompt.md`）是否被改坏；插件会自动重试纠正格式，连续失败后会提示未执行，不会把纯文本当成操作成功。
