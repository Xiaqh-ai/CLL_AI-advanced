# AIIsland Agent 回复协议（v2）

本文档是人类可读的协议参考，描述插件与模型之间的「一问一答」格式约定。
模型侧实际看到的是内嵌资源 `prompts/system-prompt.md`；两者描述同一套格式，修改时必须同步，避免模型与解析器理解不一致。

---

## 1. 背景与目标

本插件直接调用 OpenAI 兼容的 `/chat/completions` 接口，使用标准的 `messages` 数组保存上下文：静态 `system` + 历史 `user`/`assistant` + 本轮 `user`，并在每轮末尾追加一条插件生成的「【实时上下文】」`user` 消息。图片以 `image_url`（data URL，原始文件字节直接 base64，不缩放或重编码）挂在 user 消息上，并始终携带 `"detail": "high"` 要求接口按原图完整大小处理（不使用缩略图 `low`）。带图片的请求若主模型是已知纯文本的 DeepSeek 官方模型（`deepseek-v4-pro`、`deepseek-chat`、`deepseek-reasoner`），插件仅本轮自动改用视觉模型（默认 `deepseek-flash`）；纯文字请求仍使用主模型，费用按实际调用的模型估算。接口不需要原生 function calling，本插件用一套严格的 JSON 协议实现多轮工具调用：

- 模型每一轮只输出一个 JSON 对象，声明「这一轮要做哪些动作」；
- 插件按顺序执行动作，把执行结果以「观察结果」文本追加到对话记录里；
- 模型读到观察结果后，再输出下一轮 JSON，直到给出面向用户的回答或轮次耗尽。

协议的三条硬性目标：

1. **可解析**：模型输出必须能被一个宽容但确定的解析器还原成结构化步骤，不能依赖自然语言猜测；
2. **可执行**：动作与参数必须能一一映射到插件注册的工具，不允许模型自创能力；
3. **可结束**：插件在任何轮次都能判断「继续执行」还是「把回答交给用户」，不会卡死。

---

## 2. 一次请求的时序

```
用户输入一句话（可附图片）
  └─ AgentService.RunAsync(instruction, images)
       1. 载入 prompts/system-prompt.md，替换静态占位符 → 静态 system 消息
       2. messages = [system] + 历史对话（conversation.json）+ 本轮 user（可带图片）
          + 末尾实时上下文消息（记忆/当前时间/课表/定时任务等，插件生成，不是用户输入）
       3. for round = 1 .. MAX_ROUNDS:
            a. DirectApiClient.CompleteAsync(messages)              // 模型看到完整 messages
            b. 解析模型输出 → AgentStep（actions / reply / ask）
            c. 若 content 为空（模型还在思考/仅 reasoning_content，或思考用尽 finish_reason=length 的预算），或 finish_reason=length 把正文截断得解析不了 → 不当作协议失败，保留上下文继续请求（不追加纠正消息）；官方 DeepSeek 思考模型预算至少 16384，length 时自动翻倍
            c2. 若 content 非空但格式错误 → 追加纠正消息与最新实时上下文并重试（最多连续 2 次格式失败），超过则结束为失败
            d. assistant 的 JSON 原文作为 assistant 消息；依次执行 actions，把观察结果作为 user 消息追加：
                 "调用工具：<tool> 参数：<args>"
                 "观察结果：<成功结果或失败原因>"
            e. 若本轮出现 reply 或 ask → 等 actions 执行完后结束，展示 reply/ask
            f. 否则在末尾追加最新实时上下文消息，进入下一轮
       4. 达到 MAX_ROUNDS 仍未出现 reply/ask → 追加总结提示与最新实时上下文，再请求一次；仍失败则提示用户拆分指令
       5. 本轮 user 与最终 assistant 文本写入 conversation.json（图片不落盘）
```

要点：

- 每轮请求都发送完整的 `messages`；`system` 提示词是静态的（只随工具清单、skill、语气、轮次上限变化），当前时间、课表状态、记忆、定时任务等动态内容以末尾的「【实时上下文】」user 消息追加。
- 同一轮请求内，旧消息从不改写，只追加 assistant 原文、工具观察、纠正/校验消息和新的实时上下文；因此上一轮请求是下一轮请求的完整前缀，适合 DeepSeek 的服务端前缀缓存。每轮末尾的实时上下文都由最新状态生成，模型以最后一条为准。
- 跨请求只持久化最终的 `user` 和 `assistant`，不保存工具轮次与实时上下文消息；下一轮从静态 system + 历史对话 + 本轮 user 重新开始，历史前缀在上一轮 user 消息处仍可复用。
- 本地聊天记录保存在 `conversation.json`（历史上限 200 条 / 约 120000 字符），由设置里的 `EnableContext` / `ContextMaxTurns`（0–60）控制发送给模型的上下文；关闭 `EnableContext` 仍会保存历史。聊天页顶部「清空对话」会清掉它。
- 同一轮内 `actions` 串行执行，顺序即数组顺序；不要并发，避免课表修改互相覆盖。
- 执行动作期间不解析新输出；模型只在轮次边界输出 JSON。

---

## 3. 系统提示词占位符与实时上下文

`prompts/system-prompt.md` 以 `EmbeddedResource` 方式嵌入程序集（逻辑名 `AIIsland.Agent.prompts.system-prompt.md`），
插件在发起请求前把下列占位符替换为运行时数据。占位符在模板中必须**原样保留**（可重复出现），不得改名、不得省略：

| 占位符 | 替换内容 | 备注 |
|---|---|---|
| `{{TOOLS}}` | 工具清单，由插件按注册表生成（名字 / 类型 / 说明 / 参数示例） | 与工具注册表保持同源，避免提示词与实现漂移 |
| `{{SKILLS}}` | 默认 skill（`skills/classisland-automation.md`，由内嵌资源加载） | 每次请求默认注入；模型据此使用 CASL。可通过重新构建替换，无需改提示词 |
| `{{TONE}}` | 语气要求（设置里的「语气」/「自定义语气」） | 默认是「自然、口语化」 |
| `{{MAX_ROUNDS}}` | 单次请求的最大工具轮次 | 与设置项 `MaxRounds` 的运行时值一致 |
| `{{MAX_ACTIONS}}` | 每一轮 `actions` 允许的最大动作数 | 与解析器校验上限一致 |

运行时 `MaxRounds` 会被限制在 1–30、`MaxActionsPerRound` 限制在 1–8（设置文件里的越界值不会生效）。

默认 skill 由 `SystemPromptProvider` 从内嵌资源加载：所有以 `AIIsland.Agent.skills.` 开头的 `.md` 会按文件名排序、用 `---` 分隔后填入 `{{SKILLS}}`。当前内置的是 `skills/classisland-automation.md`；默认 skill 让模型优先使用 CASL，无需在用户请求里点名语言。

替换规则：

- 只做字符串替换，不做模板语法、不做二次展开（模型输出里的 `{{...}}` 不会被替换）；
- 替换后的值可能是多行文本，嵌入位置前后应留空行；
- 未识别到的占位符保持原样输出，便于排查模板问题。

### 3.1 实时上下文与提示词前缀缓存

以下动态内容**不再进入 system 提示词**，而是由 `AgentService` 在每轮末尾追加为一条 `user` 消息：

* 长期记忆（「已记住的用户信息」，为空时写「（暂无）」）；
* 当前时间、CASL 开关、ClassIsland 自动化总开关、课表状态、当前/下一节课、今日课表、设置摘要、定时任务、对话上下文设置。

消息固定以 `【实时上下文】` 开头，并明确标注「插件自动注入，不是用户的新指令」；静态提示词要求模型把它当作事实资料，结合它处理前面的用户输入或工具观察，并始终以最新一条为准。

这样做是为了服务端前缀缓存：`system`、工具清单、skill 和已生成的历史消息保持字节稳定，变化的动态内容只出现在请求末尾。`DirectApiClient` 会解析响应的 `usage`：

* DeepSeek：`prompt_cache_hit_tokens` / `prompt_cache_miss_tokens`；
* OpenAI 等兼容接口：`prompt_tokens_details.cached_tokens`（也兼容 `cache_read_input_tokens`）；
* 并在 `AgentRunResult` 中汇总为 `PromptCacheHitTokens`、`PromptCacheMissTokens`、`CacheHitRate`；聊天页状态栏显示命中数/总数/百分比，日志同时记录；
* 最终 assistant 回复写入 `conversation.json` 时会保存该轮的 `PromptCacheHitTokens` / `PromptCacheMissTokens` / `CostCny`，聊天页在每条助手回复气泡底部显示 `缓存命中率 xx.x%（命中/总数） · 本次消耗 ¥0.0000`；旧记录或接口未报告缓存时命中率显示 `缓存命中率 —`，无法计价时费用显示 `本次消耗 —`。

缓存命中率取决于接口是否实际提供前缀缓存，以及 `ContextMaxTurns` 是否发生历史裁剪；修改语气、轮次上限、工具清单或切换模型会让前缀重新预热。接口未返回任何缓存字段时，状态栏不显示缓存段，气泡底部命中率显示 `缓存命中率 —`。

### 3.2 回复费用估算

`DeepSeekPricing` 内置 DeepSeek 官方价格（取价日期 2026-12-18，单位：元 / 百万 tokens）：

| 模型 | 缓存命中输入（高峰/空闲） | 缓存未命中输入（高峰/空闲） | 输出（高峰/空闲） |
|---|---|---|---|
| `deepseek-flash`、`deepseek-v4-flash`、`deepseek-v4-flash-vision-exp` | 0.04 / 0.02 | 2 / 1 | 8 / 4 |
| `deepseek-v4-pro` | 0.30 / 0.15 | 9 / 4.5 | 27 / 13.5 |

* 仅当 `ApiEndpoint` 主机是 `api.deepseek.com` 且模型名在上表中时计价；第三方网关、其他模型或接口无用量时返回 `CostCny = null`，UI 显示 `本次消耗 —`。
* 高峰时段：北京时间周一至周五（不含法定节假日）09:00–12:00、14:00–18:00；其余时间、周末及法定节假日为空闲时段（半价）。内置 2026、2027 年法定节假日，依据国务院办公厅通知；调休上班的周末仍按周末计空闲。后续年份需补充 `DeepSeekPricing` 的节假日表。
* 单次调用费用：`(hit × 命中价 + miss × 未命中价 + output × 输出价) × 时段系数 / 1_000_000`。接口没有缓存拆分时，prompt tokens 全部按未命中价保守估算；`prompt_tokens` 中未被 hit/miss 覆盖的剩余量同样按未命中计。
* 一次回复的多次 API 调用按各自实际发生时刻分别计费后累计，最终四舍五入保留 4 位小数存入 `AgentRunResult.CostCny` 与 `conversation.json` 的 `CostCny`；聊天页、状态栏、日志均显示该值。
* 不含 Search/Fetch、文件解析/OCR、TTS/ASR 等另行计费接口；价格变更需同步更新 `DeepSeekPricing.cs`。

---

## 4. 输出格式定义

### 4.1 顶层对象

每一轮模型输出必须是**恰好一个** JSON 对象，除该对象外不允许任何字符（空白除外）。

```json
{"thought":"先读当前课表状态","actions":[{"tool":"get_lesson_state","args":{}}]}
```

### 4.2 字段

| 字段 | 类型 | 必填 | 说明 | 约束 |
|---|---|---|---|---|
| `thought` | string | 否 | 一句话说明本轮打算做什么，仅供调试/追踪 | 不要写成长推理；不展示给用户 |
| `actions` | array | 否 | 本轮要串行执行的动作列表 | 长度 0–`{{MAX_ACTIONS}}`；元素为动作对象 |
| `reply` | string | 否 | 最终回答，给用户看的中文 | 与 `ask` 互斥；出现即结束本次请求 |
| `ask` | string | 否 | 向用户提问：需要补充信息或确认 | 与 `reply` 互斥；出现即结束本次请求 |

顶层组合必须满足：`actions` / `reply` / `ask` 至少出现一个；`reply` 与 `ask` 不能同时出现。

### 4.3 动作对象

| 字段 | 类型 | 必填 | 说明 |
|---|---|---|---|
| `tool` | string | 是 | 工具名，必须与工具清单完全一致（区分大小写，不支持别名） |
| `args` | object | 否 | 工具参数；没有参数时写 `{}`（缺省按 `{}` 处理，不接受 `null`） |

```json
{"tool":"send_notification","args":{"title":"作业提醒","body":"下课后请把作业交到讲台","speak":false}}
```

### 4.4 合法组合

| 组合 | 含义 | 插件行为 |
|---|---|---|
| `{"actions":[...]}` | 只做事，等观察结果 | 执行动作，追加观察结果，进入下一轮 |
| `{"actions":[...],"reply":"..."}` | 做完这些事就结束并回答 | 顺序执行动作，然后结束并展示 `reply` |
| `{"reply":"..."}` | 直接回答，不再调工具 | 不执行动作，立即结束 |
| `{"ask":"..."}` | 需要用户补充/确认 | 立即结束，把问题展示给用户 |
| `{"thought":"...",...}` | 附加追踪信息 | `thought` 不参与执行与校验 |
| `{"actions":[]}` | 空动作 | **无效轮次**：什么都不做却又不结束，视为协议错误 |
| `{"reply":"...","ask":"..."}` | 同时回答又提问 | 协议违规：以 `ask` 为准、丢弃 `reply`，并记录警告 |

### 4.5 禁止项

- 不得用 Markdown 代码块包裹 JSON（` ```json ` / ` ``` ` 围栏），不得在 JSON 前后写解释文字；
- 不得一次输出多个 JSON 对象（第二段 JSON 会被丢弃，且整轮视为可疑输出）；
- 不得使用单引号、尾随逗号、注释、`//`、`undefined`、`None` 等非标准 JSON；
- 不得输出空字符串字段（`reply:""` / `ask:""` 视为未提供）；
- 不得自创工具名或参数名；清单外的参数一律忽略（见 §5.3）。

### 4.6 JSON Schema（参考）

`additionalProperties: false` 表示未知字段按「忽略」处理（宽容解析），不是报错；`maxItems` 为运行时替换值。

```json
{
  "type": "object",
  "additionalProperties": false,
  "properties": {
    "thought": {"type": "string", "minLength": 1},
    "actions": {
      "type": "array",
      "minItems": 0,
      "maxItems": "{{MAX_ACTIONS}}",
      "items": {
        "type": "object",
        "required": ["tool"],
        "additionalProperties": false,
        "properties": {
          "tool": {"type": "string", "minLength": 1},
          "args": {"type": "object"}
        }
      }
    },
    "reply": {"type": "string", "minLength": 1},
    "ask": {"type": "string", "minLength": 1}
  },
  "anyOf": [
    {"required": ["actions"]},
    {"required": ["reply"]},
    {"required": ["ask"]}
  ],
  "not": {"required": ["reply", "ask"]}
}
```

---

## 5. 解析规则

### 5.1 严格契约（模型必须满足）

输出文本 `raw` 满足：`raw.Trim()` 以 `{` 开头、以 `}` 结尾，且中间是一个完整合法的 JSON 对象。

### 5.2 宽容提取（尽力而为，模型不得依赖）

解析器按以下顺序尝试，任一成功即进入校验：

1. 去掉首尾空白（含 BOM、零宽字符）；
2. 若整段被 ` ``` ` 围栏包裹，剥离围栏后再处理；
3. 否则若文本中能找到第一个 `{`，从该位置做花括号配对（跳过字符串内的 `{`、`}`，处理 `\"` 转义），取出第一个完整对象；
4. 反序列化为 JSON 对象（顶层必须是 object，不能是数组或标量）。

说明：宽容提取是为了让偶发的不规范输出不直接毁掉整次对话，**不是协议的一部分**；模型仍应严格输出裸 JSON。

### 5.3 校验顺序与原子性

解析出 JSON 后按下表校验，**结构校验是整轮原子的**：只要有一项不合法，本轮所有动作都不执行。

| 序号 | 校验项 | 不合法时的处理 |
|---|---|---|
| 1 | 顶层是 object | 提取失败 / 协议错误重试 |
| 2 | `thought` 若存在必须是 string | 该字段忽略 |
| 3 | `actions` 若存在必须是 array，且长度 ≤ `{{MAX_ACTIONS}}` | 整轮判定协议错误，不执行 |
| 4 | 每个动作必须是 object，`tool` 为非空 string | 整轮判定协议错误，不执行 |
| 5 | `args` 若存在必须是 object（`null` 视为 `{}`） | 该动作判定参数错误 |
| 6 | `reply` / `ask` 若存在必须是非空 string | 该字段视为未提供 |
| 7 | `reply` 与 `ask` 不同时出现 | `ask` 优先，丢弃 `reply`，记警告 |
| 8 | `actions` / `reply` / `ask` 至少一个存在，且不出现「空 actions 且无回复」 | 协议错误：回传格式提示观察，进入下一轮 |

第 8 条对应的「观察结果」建议文案：`你的输出不符合协议：每一轮必须包含 actions 或 reply/ask，且 actions 不能为空。请只输出一个 JSON 对象。`

**运行时校验**发生在结构校验之后、动作执行之前：

| 情形 | 处理 |
|---|---|
| 工具名不存在 | 该动作失败，观察结果 `不存在这个工具，请从工具清单中选择`；同一轮后续动作继续执行 |
| 参数缺失 / 类型不符 | 该动作失败，观察结果给出中文错误；后续动作继续 |
| 工具内部异常 | 该动作失败，观察结果 `执行失败：<异常信息>`；不得让进程崩溃 |

> 约定：单个动作的**运行时失败不中断**同一 `actions` 数组中的后续动作（串行执行，失败的记失败）。是否应该中断由模型根据观察结果决定，而不是解析器决定。

### 5.4 字符串与转义

- 中文直接写，不需要 `\uXXXX`；
- 引号、反斜杠、换行必须转义（`\"`、`\\`、`\n`）；推荐回答保持单行；
- `reply` / `ask` 中的换行最终会原样展示，但语音播报场景会自动合并空白；
- 参数值里的数字必须是 JSON number（`period:3`，不是 `"3"`；解析器对数字字符串可做宽容转换，但模型应写对类型）。

---

## 6. 错误处理

### 6.1 协议层错误

| 情形 | 插件处理 | 模型应做 |
|---|---|---|
| 输出为空（没有 content）或 `finish_reason=length` 截断不完整 | **视为模型仍在思考/输出预算不足，不是协议失败**：不追加纠正消息、不因连续两轮空回复中止，保留上下文继续请求；界面显示“模型仍在思考，继续等待…”。DeepSeek 官方思考模型的 `max_tokens` 至少 16384，`finish_reason=length` / 有 `reasoning_content` 时重试预算翻倍（上限 131072）；仍受总 `MaxRounds` 与停止按钮约束 | 不需要输出纠错；最终仍需按协议输出 JSON |
| 输出是自然语言、完全不含 JSON | 追加纠正消息并重试（最多连续 2 次），超过则结束为失败；**不会把纯文本当回答展示** | 不要这样输出；回答必须放进 `reply` |
| 含 `{` 但 JSON 语法错误（如尾随逗号、单引号） | 同上：纠正重试，超过阈值则失败；记录日志 | 严格输出合法 JSON |
| JSON 合法但字段全不合法（如空对象） | 视为无效轮次：回传格式提示观察，若还有轮次则继续 | 修正格式，不要重复同样输出 |
| `actions` 为空数组且无 `reply`/`ask` | 同上 | 要么列出真实动作，要么直接回答 |
| `actions` 超过 `{{MAX_ACTIONS}}` | 整轮不执行，回传格式错误观察 | 拆分到多轮或精简动作 |
| `reply` 与 `ask` 同时出现 | `ask` 优先，丢弃 `reply`，记警告 | 二选一 |

### 6.2 工具层失败

工具失败不会让对话失败：插件把失败原因写成观察结果，模型根据它决定补救或如实告诉用户。

| 情形 | 观察结果内容（示例） | 模型应对 |
|---|---|---|
| 工具名不存在 | `不存在这个工具，请从工具清单中选择。` | 换用清单里的工具，不要重复同一个名字 |
| 缺少必填参数 | `缺少参数：plan。` | 补参数重试，或 ask 用户 |
| 参数值非法 | `when 格式不正确，支持 once/daily/weekdays/weekly。` | 按报错提示修正格式 |
| 服务内部异常 | `执行失败：<原因>` | 最多重试一次；仍失败则 reply 如实说明 |
| 目标不存在（课表/任务/记忆） | `没有找到名为「周三课表」的课表。` | 先 list 查询，再确认名字；必要时 ask |

模型侧规则：

- 同一个工具 + 同一组参数失败后，**不要原样重试**；先改参数或换方法；
- 工具失败必须如实告知用户（可以换说法，但不能说成功）；
- 部分成功（多动作中有的成功、有的失败）时，回答里要分别说明。

### 6.3 轮次与取消

- 每次 API 请求（包括只返回思考内容的空正文请求）消耗一次 `{{MAX_ROUNDS}}`；达到上限仍未出现 `reply`/`ask` 时，插件结束并提示：`已达到最大执行轮次（N 轮），请把指令拆得更具体一些。`（若全部轮次都只有思考没有正文，会提示模型只进行了思考、没有给出最终回复）；
- 用户点「停止」时取消本次请求：当前动作执行完（或立即中断）后不再进入下一轮，已产生的副作用不回滚；
- 非空但格式错误、校验失败也计入轮次；没有正文的思考中回复同样占请求轮次，但不会被 2 次协议失败阈值提前掐掉。

### 6.4 真实性原则（替代旧版“兜底展示”）

> 宁可明确告诉用户“模型没有按约定格式回复、没有执行任何操作”，也绝不把未经工具执行的纯文本当成操作结果展示。

- 解析失败时绝不执行任何工具；
- 协议失败（非空的纯文本、JSON 语法错误、结构错误）会追加纠正消息重试，连续超过 2 次则以失败结束；**空正文（仅思考/思考被 max_tokens 截断）不是协议失败**，不追加纠正消息，继续等待并扩大思考预算；
- 历史中的 assistant 消息统一存为 `{"reply":"..."}` / `{"ask":"..."}` 协议 JSON，避免模型模仿纯文本风格。

---

## 7. 工具清单

共 80 个工具：30 个读取类（`IsWriteOperation = false`）与 50 个操作类（`IsWriteOperation = true`）。文件/日志工具（`write_log`、`file_read`、`file_write`、`file_list`、`file_delete`、`file_move`、`file_copy`）的详细说明见 README 的「文件与日志工具」与默认技能 `file-and-logs.md`。
`args` 为 `{}` 表示无参数；「必填」列中标 `?` 的为可选。

### 7.1 读取类

| 工具 | 参数 | 说明 | 示例 args |
|---|---|---|---|
| `get_current_time` | — | 读取 ClassIsland 精确时间、日期、星期 | `{}` |
| `get_date_info` | `date?` | 某天的日期信息（星期、是否周末、距今天数），用于节日与调休判断；省略 `date` 表示今天 | `{"date":"2026-12-24"}` |
| `get_lesson_state` | — | 当前课表状态：上课/课间/放学、当前科目、剩余时间、下一节 | `{}` |
| `get_today_timetable` | — | 今天的完整课表（每节课与课间） | `{}` |
| `get_timetable` | `plan` | 指定课表的完整安排 | `{"plan":"周三课表"}` |
| `list_class_plans` | — | 所有课表及其是否为当前课表 | `{}` |
| `list_subjects` | — | 所有科目与任课教师 | `{}` |
| `get_reminder_settings` | — | 下课/放学提醒的当前配置 | `{}` |
| `list_settings` | `keyword?` | ClassIsland 的全部设置项（名称 / 类型 / 当前值 / 是否可写），可按关键字过滤 | `{"keyword":"语音"}` |
| `list_schedules` | — | 全部定时任务（含 AI 指令任务、直接运行 SAI 项目的任务与 CASL 脚本任务） | `{}` |
| `memory_list` | `query?` | 已记住的内容，可按关键字过滤 | `{"query":"作业"}` |
| `list_profiles` | — | 列出可用课表档案与当前档案 | `{}` |
| `get_profile` | `profile?` | 读取任意档案的摘要：Id、课表群、时间表、课表、科目、预定课表；省略 `profile` 为当前档案 | `{"profile":"Default.json"}` |
| `list_time_layouts` | `profile?` | 列出指定档案的时间表及被哪些课表使用 | `{"profile":"Default.json"}` |
| `get_time_layout` | `profile?`、`layout` | 查看时间表每个时间点（起止、类型、隐藏、默认科目、课间名） | `{"profile":"Default.json","layout":"日常时间"}` |
| `get_class_plan` | `profile?`、`plan` | 查看课表的名称、时间表、时间规则、课表群、各节科目与展开时间段 | `{"profile":"Default.json","plan":"周一"}` |
| `list_component_configs` | — | 列出可用主界面组件配置方案与当前方案 | `{}` |
| `sai_list_projects` | — | 列出 SuperAutoIsland 项目（id、名称、类型、是否可调度） | `{}` |
| `list_classisland_actions` | `query?` | 列出 ClassIsland / 插件注册的自动化行动 id 与名称，可过滤（注册行动全集，不含 Blockly 规则/数据）；`query:"SystemTools"` 查已安装 SystemTools 的系统控制 | `{"query":"提醒"}` |
| `describe_classisland_action` | `id` | 查看注册自动化行动的 settings 字段、类型、默认值和枚举格式；字段名即 CASL action 的键，SystemTools 多为 camelCase | `{"id":"classisland.showNotification"}` |
| `sai_list_blocks` | `category?`、`kind?`、`query?` | 列出 SuperAutoIsland Blockly 积木：不传分类时返回类别及数量；否则返回 ClassIsland / ExtraIsland / SuperAutoIsland 等类别下的 action / rule / data 积木 | `{"category":"ClassIsland"}` |
| `sai_describe_block` | `id`、`kind?` | 查看 Blockly 积木的类别、调用方式和 settings 字段/默认值/枚举/动态选项 | `{"id":"classisland.lessons.nextSubject"}` |
| `list_classisland_triggers` | — | 列出 ClassIsland / ExtraIsland / AIIsland Agent / SystemTools 等插件注册的自动化触发器及其 settings 字段；AIIsland 的 AI 判断触发器是 `aiisland.trigger.aiDecision`（`Topic`、`ExpectYes`） | `{}` |
| `list_sai_automation_tasks` | — | 列出由 SAI 项目驱动的全部定时任务，返回 `engine`（`aiisland_agent` / `classisland_automation`）、id、规则与项目；CASL 任务用 `casl_list_tasks` | `{}` |
| `casl_validate` | `source` | 校验 CASL 脚本语法，不执行；返回语句数或带行列号的语法错误 | `{"source":"let x = 1; log(x);"}` |
| `casl_list_tasks` | `include_source?` | 列出 CASL 时间任务（`agent_scheduler`）与 ClassIsland 触发器任务（`classisland_automation`），含状态、触发器、是否混合工作流（`is_mixed`）和源码预览；同时返回 `casl_enabled`；`include_source=true` 返回完整源码 | `{"include_source":false}` |
| `list_classisland_rules` | `query?` | 列出 ClassIsland / ExtraIsland / SAI 等注册规则（id、名称、类别），可按关键字过滤 | `{"query":"下节"}` |
| `describe_classisland_rule` | `id` | 查看注册规则的 settings 字段、类型、默认值、枚举与动态选项；规则不是行动 | `{"id":"classisland.lessons.nextSubject"}` |

### 7.2 操作类

| 工具 | 参数 | 说明 | 示例 args |
|---|---|---|---|
| `send_notification` | `title?`、`body`、`speak?` | 用 ClassIsland 原生提醒弹出（遮罩 + 浮层），`speak` 为 true 时同时朗读 | `{"title":"作业提醒","body":"下课后请把作业交到讲台","speak":false}` |
| `speak` | `text` | 语音播报，进入 ClassIsland 语音队列 | `{"text":"同学们，请勿在走廊追逐打闹"}` |
| `navigate` | `url` | 打开 `classisland://` 应用内页面 | `{"url":"classisland://..."}` |
| `switch_temp_class_plan` | `name` | 临时换课（套用某个课表） | `{"name":"周五课表"}` |
| `restore_class_plan` | — | 清除临时课表，恢复档案原本课表 | `{}` |
| `create_profile` | `name`、`copy_from?` | 新建档案；`copy_from` 指定则复制该档案（保留 Id/内容），否则创建含当前科目与课表群的空白档案 | `{"name":"新档案","copy_from":"Default.json"}` |
| `update_profile` | `profile?`、`name?`、`selected_group?` | 修改档案显示名、当前选中的课表群 | `{"profile":"Default.json","selected_group":"默认"}` |
| `rename_profile` | `name`、`new_name` | 重命名档案文件；当前档案会同步设置 | `{"name":"旧档案","new_name":"新档案"}` |
| `delete_profile` | `name`、`confirm` | 删除档案文件（需 `confirm:true`）；禁止删除当前档案 | `{"name":"旧档案","confirm":true}` |
| `create_time_layout` | `profile?`、`name`、`items?` | 新建时间表；`items` 为 `{start,end,type,hidden?,default_subject?,break_name?}` 数组，type 0 上课 / 1 课间 / 2 分割线 / 3 行动 | `{"profile":"","name":"新时间表","items":[{"start":"07:30","end":"08:10","type":0},{"start":"08:10","end":"08:20","type":1}]}` |
| `update_time_layout` | `profile?`、`layout`、`new_name?`、`items?` | 重命名/整体替换时间表时间点；替换会同步所有引用该时间表的课表节数与科目 | `{"profile":"","layout":"新时间表","items":[{"start":"07:30","end":"08:10","type":0}]}` |
| `delete_time_layout` | `profile?`、`layout`、`confirm` | 删除未被课表引用的时间表（需 `confirm:true`） | `{"profile":"","layout":"新时间表","confirm":true}` |
| `create_class_plan` | `profile?`、`name`、`time_layout`、`week_day`、`classes?`、`week_count_div?`、`week_count_div_total?`、`group?`、`enabled?` | 新建课表；`week_day` 支持 0–6 或 周日..周六 / sun..sat；`classes` 长度须等于时间表上课节数 | `{"name":"新课表","time_layout":"日常时间","week_day":"周一"}` |
| `create_weekly_timetable` | `profile?`、`layout_name`、`items`、`days`、`create_missing_subjects?`、`group?`、`enabled?` | **按图片/整张表格新建整套课表的首选**：一次新建 1 个时间表、每个上课日 1 张课表（同一时间表）并自动补建缺少的科目。`items` 为时间点 `{start,end,type,break_name?}`（type 0 上课、1 课间/大课间/午休，升序且相邻首尾相接）；`days` 每项 `{week_day,name,classes}`，`classes` 按 type0 顺序逐节给科目名，长度必须等于 type0 数量，空课 `""`；`create_missing_subjects` 默认 true（同名科目复用、缺失自动新建）。同名时间表/课表会拒绝覆盖 | `{"layout_name":"新作息时间表","items":[{"start":"08:00","end":"08:40","type":0},{"start":"08:40","end":"08:50","type":1,"break_name":"课间"},{"start":"08:50","end":"09:30","type":0}],"days":[{"week_day":"周一","name":"周一课表","classes":["语文","数学"]},{"week_day":"周二","name":"周二课表","classes":["数学","英语"]}]}` |
| `update_class_plan` | `profile?`、`plan`、`name?`、`time_layout?`、`week_day?`、`classes?`、`week_count_div?`、`week_count_div_total?`、`group?`、`enabled?` | 修改课表名称、时间表、时间规则、课表群、启停或整表科目 | `{"plan":"周一","week_day":1,"enabled":false}` |
| `delete_class_plan` | `profile?`、`plan`、`confirm` | 删除课表（需 `confirm:true`）；被预定/临时层/当前使用时会拒绝 | `{"plan":"新课表","confirm":true}` |
| `create_subject` | `profile?`、`name`、`initial?`、`teacher_name?`、`is_outdoor?` | 新建科目 | `{"name":"体育","initial":"体","is_outdoor":true}` |
| `update_subject` | `profile?`、`subject`、`name?`、`initial?`、`teacher_name?`、`is_outdoor?` | 修改科目 | `{"subject":"体育","teacher_name":"王老师"}` |
| `delete_subject` | `profile?`、`subject`、`confirm` | 删除未被课表/时间表引用的科目（需 `confirm:true`） | `{"subject":"体育","confirm":true}` |
| `create_class_plan_group` | `profile?`、`name`、`select?` | 新建课表群；`select:true` 时设为当前选中群 | `{"name":"新群"}` |
| `update_class_plan_group` | `profile?`、`group`、`name` | 重命名课表群 | `{"group":"新群","name":"新群2"}` |
| `delete_class_plan_group` | `profile?`、`group`、`confirm` | 删除未被课表使用、非默认/全局/当前选中的课表群 | `{"group":"新群2","confirm":true}` |
| `set_ordered_class_plan` | `profile?`、`date`、`plan` | 为某天预定课表（写入 `OrderedSchedules`） | `{"date":"2026-12-18","plan":"周五课表"}` |
| `remove_ordered_class_plan` | `profile?`、`date` | 移除某天的预定课表 | `{"date":"2026-12-18"}` |
| `set_lesson_subject` | `plan`、`period`、`subject` | 修改某课表第 N 节课的科目，`period` 从 1 开始；`subject` 写「空」表示留空 | `{"plan":"周三课表","period":3,"subject":"语文"}` |
| `swap_lessons` | `plan`、`period_a`、`period_b` | 调换某课表两节课 | `{"plan":"周三课表","period_a":2,"period_b":5}` |
| `configure_break_reminder` | `overlay_text?`、`mask_text?`、`speech_enabled?`、`enabled?` | 定制下课提醒 | `{"overlay_text":"下课啦","speech_enabled":true}` |
| `configure_after_school_reminder` | `message?`、`enabled?` | 定制放学提醒 | `{"message":"放学了，路上注意安全","enabled":true}` |
| `set_setting` | `name`、`value` | 修改 ClassIsland 任意可写设置；**必须先 `list_settings` 查名字与类型** | `{"name":"IsSpeechEnabled","value":false}` |
| `add_schedule` | `name`、`when`、`instruction`、`speak?` | 新增定时任务 | `{"name":"作业提醒","when":"weekdays 16:20","instruction":"提醒同学们收拾好书包，别落下东西","speak":true}` |
| `remove_schedule` | `name` | 删除定时任务（也接受任务 id） | `{"name":"作业提醒"}` |
| `set_schedule_enabled` | `name`、`enabled` | 启用/停用定时任务 | `{"name":"作业提醒","enabled":false}` |
| `casl_run` | `source` | 立即解释执行 CASL 脚本，可调用真实行动/规则/内置函数（含 `ai_judge`）；不创建任务，单次约 120 秒超时 | `{"source":"notify(\"测试\", \"CASL 运行成功\");"}` |
| `casl_create_task` | `name`、`source`、`when?` / `cron?` / `trigger_id?`（三选一）、`trigger_settings?` | 保存 CASL 脚本并创建自动化任务：`when` 由 AIIsland Agent 调度器解释执行；`cron` / `trigger_id` 创建 ClassIsland 自动化工作流并挂载内部行动 `aiisland.automation.casl`；`trigger_id=aiisland.trigger.aiDecision` 可订阅 AI 判断结果 | `{"name":"课间按科目切布局","source":"...","trigger_id":"classisland.lessons.onBreakingTime"}` |
| `casl_remove_task` | `id` | 按 id 删除 CASL 自动化任务（时间任务或仅由 CASL 行动构成的 ClassIsland 工作流）；不会删除 SAI 项目 | `{"id":"..."}` |
| `memory_save` | `text`、`kind?` | 记住用户信息，`kind` 见下 | `{"text":"提醒语气轻松一点","kind":"preference"}` |
| `memory_delete` | `id?` 或 `text?` | 忘掉某条记忆 | `{"text":"提醒语气轻松一点"}` |
| `memory_export_json` | `path?` | 把全部长期记忆导出为可迁移 JSON 文件并返回路径；不传 `path` 时保存到「文档\AIIsland Agent」 | `{"path":"D:\\备份\\班级记忆.json"}` |
| `memory_import_json` | `json` | 导入可迁移记忆 JSON，与现有记忆合并、去重，不删除现有记忆；也兼容旧版 `memory.json` 数组 | `{"json":"{\"format\":\"aiisland-agent-memory\",\"version\":1,\"items\":[{\"kind\":\"fact\",\"text\":\"班级在 302 教室\"}]}"}` |
| `switch_profile` | `name` | 切换到已存在的课表档案（不会改档案内容） | `{"name":"Default.json"}` |
| `switch_component_config` | `name` | 切换主界面组件配置方案（只影响组件布局，不动课表） | `{"name":"Default"}` |
| `sai_create_javascript_project` | `name`、`code` | 在 SuperAutoIsland 中创建 JavaScript 驱动的行动项目（旧版 SAI 用 Blockly 项目承载 JS；只保存不运行） | `{"name":"课前提醒","code":"await callAction(\"classisland.showNotification\", {Mask:\"提醒\",Content:\"马上上课\"});"}` |
| `run_sai_project` | `project_id` | 立即运行一次指定的 SAI 项目（立即触发一次 Blockly/JS 自动化），不创建定时任务 | `{"project_id":"..."}` |
| `create_sai_automation_task` | `name`、`project_id`、`when?` / `cron?` / `trigger_id?`（三选一）、`trigger_settings?` | **仅明确要求 SAI/Blockly/JS 项目时使用**；创建由 SAI 项目驱动的任务：`when` 由 AIIsland Agent 调度器直接运行（一次性/每天/工作日/每周）；`cron` 交给 ClassIsland 自动化循环运行；`trigger_id` 创建课间/上课/间隔等事件型 ClassIsland 自动化。普通自动化用 `casl_create_task` | `{"name":"课间切布局","project_id":"...","trigger_id":"classisland.lessons.onBreakingTime","trigger_settings":{}}` |
| `remove_sai_automation_task` | `id` | 删除由 SAI 项目驱动的自动化任务（不删除 SAI 项目） | `{"id":"..."}` |

### 7.3 参数约定

- **参数类型**：布尔写 `true`/`false`（不是字符串），数字写 JSON number，空参数写 `{}`。
- **`kind` 枚举**：`fact`（客观事实）、`preference`（偏好）、`event`（一次性事件）、`request`（长期要求）；缺省为 `fact`。
- **`period`**：从 1 开始的正整数，对应课表里的第几节课。
- **档案编辑工具**（`get_profile` / `create_profile` / `*_time_layout` / `*_class_plan` / `*_subject` / `*_class_plan_group` / `*_ordered_class_plan`）：
  - `profile` 可选，缺省为当前档案；可写档案文件名（带或不带 `.json`）或名称。`switch_profile` 仍负责切换当前档案。
  - `week_day` 支持数字 `0`–`6`（0=周日，1=周一…6=周六）或 `周日/周一…周六`、`sun/mon…sat`。
  - 时间表 `items` 的元素字段：`start`、`end`（`HH:mm` 或 `HH:mm:ss`）、`type`（0 上课、1 课间、2 分割线、3 行动，也接受 class/break/split/action 或中文）、`hidden`（可选）、`default_subject`（可选，科目名或 ID）、`break_name`（可选）、`action_set`（仅 type=3，原样 JSON 对象）。替换是**整体替换**；数组按开始时间非递减。
  - 课表 `classes` 是科目名或 ID 数组，空字符串/`null`/`空`/`空课`/`无` 表示空课；如果提供，长度必须等于目标时间表上课节数（TimeType==0 的数量），否则失败；省略时保留现有（新建则用时间表默认科目/空课）。
  - `create_weekly_timetable` 的 `days[].classes` 不允许省略，必须与 `items` 的 `type:0` 数量严格相等（空课写 `""`）；`week_day` 在同一批内不可重复。工具会先完成全部校验再写入；同名时间表或课表已存在会返回失败，不覆盖旧对象。实现分两步：`TryBuildWeeklyTimetableDraft` 生成并校验草稿（不改档案），`ApplyWeeklyTimetableDraft` 一次写入新科目/时间表/课表；保存失败时用 `RemoveWeeklyTimetableDraft` 回滚。
  - `delete_*` 工具（及删除档案）需要 `confirm:true`；若对象被引用（课表正在使用、科目被课程/时间点引用、时间表被课表引用、课表群被课表使用等）会拒绝并返回引用，必须先处理引用。
  - 写操作会直接保存对应档案；当前档案在内存中修改并调用 ClassIsland 的保存接口，其它档案从文件读取后保存。ClassIsland 会保留 `.bak`，但删除/整体替换仍应先确认。
- **`when` 格式**（`add_schedule`、`casl_create_task` 与 `create_sai_automation_task` 共用的四种写法）：

  | 写法 | 含义 | 示例 |
  |---|---|---|
  | `once <yyyy-MM-dd HH:mm>` | 一次性，到点执行一次后自动停用 | `once 2026-12-20 08:00` |
  | `daily HH:mm` | 每天 | `daily 07:20` |
  | `weekdays HH:mm` | 周一到周五 | `weekdays 07:20` |
  | `weekly <mon..sun> HH:mm` | 每周固定一天 | `weekly mon 16:30` |

  以本地时间解释；`mon/tue/wed/thu/fri/sat/sun` 大小写不敏感；`once` 的时间必须在未来。
  解析器可以容忍「周一」这类中文星期与全角空格（容错，不属于契约）。
- **`instruction`**：`add_schedule` 创建的 AI 指令任务在触发时独立执行的中文指令，**不能依赖创建时的对话上下文**。
  反例：`提醒他们交作业`；正例：`提醒同学们下课后把作业交到讲台`。
- **记忆可迁移 JSON**：`memory_export_json` 生成的顶层字段为 `format`（固定 `aiisland-agent-memory`）、`version`（当前 1）、`exportedAt`、`count`、`items`；每个 item 含 `kind`、`text`、`createdAt`，不含内部 ID、对话历史、课程或密钥。`memory_import_json` 只合并去重，不会清空原有记忆。
- **`navigate` 的 `url`**：必须以 `classisland://` 开头，具体页面路径由 ClassIsland 的 URI 导航服务决定；模型不确定时应询问用户，而不是拼一个假路径。
- **`set_setting` 的 `value`**：类型跟随设置项（布尔/数字/字符串/枚举/日期），写入前先用 `list_settings` 确认存在、可写且类型匹配。`SelectedProfile`、`CurrentComponentConfig`、`CurrentAutomationConfig` 受保护，不能直接用 `set_setting` 修改（前两者请用 `switch_profile` / `switch_component_config`；自动化配置请在 ClassIsland 里切换）。
- **CASL 自动化**：普通逻辑自动化默认使用 CASL。`casl_validate` 只做语法校验；`casl_run` 立即解释执行（会真实调用行动/提醒，最长约 120 秒），`casl_create_task` 保存脚本并创建任务，`casl_list_tasks` / `casl_remove_task` 管理任务。`casl_create_task` 的 `when`、`cron`、`trigger_id` 必须且只能提供一个：
  - `when`：由 AIIsland Agent 调度器解释执行，支持一次性与常见循环，不依赖自动化总开关；
  - `cron`：5 段（分 时 日 月 周，本地时间，0/7=周日、1=周一），由 ClassIsland 自动化循环执行，需要总开关开启；
  - `trigger_id`：创建任意已注册触发器的事件型工作流，`trigger_settings` 为对应设置对象，需要总开关开启。`cron` / `trigger_id` 工作流挂载内部行动 `aiisland.automation.casl`，该行动不会出现在 `list_classisland_actions` 的模型可见列表中。
  - 脚本源码快照保存在 `schedules.json`（`CaslSource`）或工作流的行动设置里；`casl_remove_task` 只删除时间任务或仅由 CASL 行动构成的工作流，遇到混合工作流会拒绝并提示手动处理。
  - CASL 脚本限制：最多 200,000 字符、200,000 个执行步骤、100,000 次循环；`await` 可省略，`const` / `var` 等同于 `let`。
- CASL 有用户手动控制的全局开关 `EnableCasl`（「AI 组件设置」卡片 / 对话框顶部 / 「AI 对话」右侧 CASL 入口，持久化在 `agent-settings.json`）。关闭时 `casl_run`、`casl_create_task` 返回禁用提示，`AgentService` 会通过实时上下文消息注入“CASL 自动化：用户已手动关闭”，调度器与 `CaslRunAction` 跳过执行；`casl_list_tasks` 返回 `casl_enabled=false`，仍可查看/删除。关闭期间错过的 `when` 一次性任务不会补跑。
- **AI 判断与系统控制（1.23.0.0）**：CASL 内置 `await ai_judge(问题, 图片?, 主题?)` 返回 `true`/`false`；图片可为路径、最多 4 个路径的列表或目录（取最新图），单张 ≤10MB。它调用一次无历史的二分类模型请求，不带聊天上下文、不执行工具；只有明确的 yes/no 才成功，错误或含糊会抛出脚本错误并中止后续动作。第三个参数非空时才向 `AiJudgmentHub` 发布事件，订阅者为 `aiisland.trigger.aiDecision`（设置 `{Topic, ExpectYes}`）。`aiisland.automation.aiJudge` 行动是同一能力的非 CASL 入口（`{Question, ImagePaths, Topic}`），设置界面可见。完整说明参见 `skills/classisland-automation.md`。`ai_judge` 每次调用都会真实计费但不计入聊天气泡统计。SystemTools 的 `SystemTools.*` 行动（如 `SystemTools.SetVolume` → `{volumePercent:...}`、`SystemTools.ScreenShot` → `{saveFolder:"..."}`）通过通用的 `action(id, settings)` 调用；字段名以 `describe_classisland_action` 为准，多为 camelCase。真实事件触发器需要 ClassIsland 自动化总开关开启，行动由 CASL 运行时执行时还需 CASL 总开关开启。
- **SAI 自动化（仅明确要求 SAI/Blockly/JS 时）**：立即执行一次用 `run_sai_project`，不创建任务。`create_sai_automation_task` 的 `when`、`cron`、`trigger_id` 必须且只能提供一个：`when` 由 AIIsland Agent 调度器直接运行项目，支持一次性与常见循环，不依赖 ClassIsland 自动化总开关；`cron` 为 5 段（分 时 日 月 周，本地时间，0/7=周日、1=周一），由 ClassIsland 自动化循环运行；`trigger_id` 创建任意已注册触发器的事件型工作流，`trigger_settings` 为对应设置对象，`cron` 与 `trigger_id` 方式都需要总开关开启。三者都不会立即执行。
- **Blockly 积木**：`sai_list_blocks` 的 `category` 对应 Blockly 工具箱类别（ClassIsland、ExtraIsland、SuperAutoIsland）；`kind` 为 action / rule / data，分别通过 `callAction` / `getRuleState` / `getData` 在 SAI JavaScript 中调用。ClassIsland 类别中的 `classisland.settings.*` 是 Blockly 伪行动（例如 `classisland.settings.currentComponentConfig` 切组件配置），可通过 `callAction` 使用。写 SAI JavaScript 前先用 `sai_list_blocks` 和 `sai_describe_block` 查 id、字段、枚举与动态选项来源，枚举按返回的 `enumFormat` 传数字或字符串，不能凭印象编造。
- **`configure_*`**：只传需要修改的字段，未传字段保持现有值。

---

## 8. 示例

### 8.1 多动作一次完成

```
用户：提醒大家交作业，再用语音说别在走廊跑。

第 1 轮 模型输出：
{"thought":"两件事一次做完","actions":[{"tool":"send_notification","args":{"title":"作业提醒","body":"下课后请把作业交到讲台","speak":false}},{"tool":"speak","args":{"text":"同学们，请勿在走廊追逐打闹"}}],"reply":"已经提醒交作业，也喊过大家别在走廊跑了。"}

插件：依次执行 2 个动作 → 本轮出现 reply → 结束并展示 reply。
```

### 8.2 观察结果驱动多轮

```
用户：今天还剩几节课？

第 1 轮 {"thought":"先读当前状态","actions":[{"tool":"get_lesson_state","args":{}}]}
      观察结果：上课中，当前科目数学，本节 08:55-09:40，下一节英语。
第 2 轮 {"thought":"再看今天完整课表","actions":[{"tool":"get_today_timetable","args":{}}]}
      观察结果：今天共 8 节，已上 2 节，剩余 6 节。
第 3 轮 {"reply":"今天还有 6 节课，下一节是英语。"}
```

### 8.3 ask 确认流程

```
用户：把周三第三节课改成语文。

第 1 轮 {"ask":"你是要把周三课表第 3 节改成语文，确认后我就改。"}
      插件：立即结束，等待用户回答。
用户：对，把周三第三节课改成语文。

第 1 轮 {"thought":"确认课表存在再改","actions":[{"tool":"get_timetable","args":{"plan":"周三课表"}}]}
      观察结果：周三课表第 3 节原为「历史」。
第 2 轮 {"actions":[{"tool":"set_lesson_subject","args":{"plan":"周三课表","period":3,"subject":"语文"}}],"reply":"改好了，周三第 3 节现在是语文。"}
```

注意：`ask` 结束的是**当前请求**，用户的回答会作为下一条指令进入新的请求。因此 `ask` 里必须把关键信息说完整（谁、哪节课、改成什么），并让用户的回答本身带上足够信息（例如「对，把周三第三节课改成语文」），不要设计成只有模型才懂的暗号式确认。

### 8.4 失败与重试

```
用户：把语音关掉。

第 1 轮 {"actions":[{"tool":"set_setting","args":{"name":"语音","value":false}}]}
      观察结果：没有找到名为「语音」的设置项。请先调用 list_settings 查看可修改的设置名。
第 2 轮 {"thought":"先查白名单","actions":[{"tool":"list_settings","args":{"keyword":"语音"}}]}
      观察结果：[{"name":"IsSpeechEnabled","type":"bool","meaning":"是否启用语音"}]
第 3 轮 {"actions":[{"tool":"set_setting","args":{"name":"IsSpeechEnabled","value":false}}],"reply":"语音已经关掉了。"}
```

要点：失败后换方法，不要原样重复 `set_setting`；也不要对用户说「我查了设置白名单」。

### 8.5 轮次用尽

```
（MAX_ROUNDS = 30，模型连续 30 轮只查不答）
插件输出：已达到最大执行轮次（30 轮），请把指令拆得更具体一些。
```

模型应在轮次将尽时用已有信息回答，而不是继续查。

### 8.6 不合规输出与插件处理

| 模型输出 | 插件处理 |
|---|---|
| `下节课是数学，08:55 开始。`（纯自然语言） | 追加纠正消息重试；连续 2 次失败后结束为失败（不展示为操作结果） |
| ` ```json\n{"reply":"..."}\n``` `（代码块） | 宽容剥离围栏后按 `reply` 处理；仍属违规，不应依赖 |
| `{"actions":[...]}\n{"reply":"..."}`（两个 JSON） | 取第一个合法对象，第二个丢弃；本轮可能因此缺少 reply 而进入下一轮 |
| `{"actions":[]}` | 无效轮次，回传格式错误观察 |
| `{"reply":""}` | `reply` 视为未提供；若无其他字段则回传格式错误观察 |
| `{"reply":"a","ask":"b"}` | `ask` 优先，展示 `b`，丢弃 `a`，记录警告 |

---

## 9. 与旧版 v1 协议的差异

早期版本使用「单工具」协议，v2 改为动作数组 + 三种终止方式：

| 用途 | v1 | v2 |
|---|---|---|
| 调用一个工具 | `{"tool":"get_lesson_state","arguments":{}}` | `{"actions":[{"tool":"get_lesson_state","args":{}}]}` |
| 多个工具 | 需要多轮，每轮一个 | 同一 `actions` 数组一次多个，串行执行 |
| 最终回答 | `{"final":"..."}` | `{"reply":"..."}` |
| 追问用户 | 无 | `{"ask":"..."}` |
| 过程说明 | 无 | `{"thought":"..."}` |

v2 还引入了长期记忆（`memory_*`）与定时任务（`*_schedule`）工具。`final`、`answer`、`arguments` 等旧字段不再属于协议。

---

## 10. 维护须知

1. **同源**：工具清单由插件注册表生成并填入 `{{TOOLS}}`；本文档 §7 必须与注册表保持一致，新增工具时同时更新两处。
2. **同步**：修改协议时，`prompts/system-prompt.md` 与本文档必须一起改，并检查插件解析器、示例、工具说明。
3. **上限**：解析器对 `actions` 数量、`MAX_ROUNDS`、记忆条数等都要有硬上限，防止模型输出失控拖垮一体机。
4. **安全**：结构校验通过前不执行任何工具；写操作不需要额外开关（均已允许），但模型仍应先确认再执行危险操作。
5. **日志**：解析失败、校验失败、未知工具都应记录日志，便于用真实模型输出迭代提示词。
