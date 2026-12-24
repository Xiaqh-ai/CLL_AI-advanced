# AIIsland Agent 1.23.0.0 · 迁移开发与发布包

发布日期：2026-12-21 · 目标平台：Windows · ClassIsland 2.1.0.1（基线）

这个压缩包是 AIIsland Agent 的**完整源码开发发布包**：既带有可直接安装的 1.23.0.0 插件快照，也带有全部 C# 源码、提示词、技能、文档、构建脚本和无窗口烟测。解压后复制到另一台 Windows 电脑即可继续开发、构建与验证。

> 本包不包含任何真实 API Key、聊天记录、长期记忆、定时任务、插件运行配置、日志或开发机备份。新电脑上的 API Key 需要自行在 ClassIsland 设置页重新填写。

---

## 包内有什么

| 路径 | 内容 |
|---|---|
| [`AIIsland.Agent/`](AIIsland.Agent/) | 完整插件源码、项目文件、图标、提示词、技能、文档和 `build.ps1` |
| [`AIIsland.Agent/README.md`](AIIsland.Agent/README.md) | **完整功能说明**：全部功能、工具清单、安装、API 设置、CASL、AI 判断触发器、SystemTools、已知限制与故障排查 |
| [`AIIsland.Agent/docs/protocol.md`](AIIsland.Agent/docs/protocol.md) | 与模型交互的回复协议、73 个工具的参数约定、实时上下文与错误/重试语义 |
| [`AIIsland.Agent/docs/casl.md`](AIIsland.Agent/docs/casl.md) | CASL 语言实现、宿主、触发器、1.23.0.0 AI 判断与 SystemTools 联调细节 |
| [`AIIsland.Agent/docs/superautoisland.md`](AIIsland.Agent/docs/superautoisland.md) | 可选 SuperAutoIsland 集成 |
| [`AIIsland.Agent/docs/api-notes.md`](AIIsland.Agent/docs/api-notes.md) | ClassIsland 2.1 API 调研与开发参考 |
| [`dev/`](dev/) | 64 项无窗口烟测；见 [`dev/README.md`](dev/README.md) |
| [`dist/AIIsland.Agent.zip`](dist/AIIsland.Agent.zip) | **预编译的 1.23.0.0 安装快照**：zip 根目录就是插件文件，不含 PDB/调试路径 |
| [`DEVELOPMENT.md`](DEVELOPMENT.md) | 迁移到新电脑后的环境准备、构建、测试、代码地图、调试与发布流程 |
| [`RELEASE-NOTES.md`](RELEASE-NOTES.md) | 本次发布说明、功能亮点、兼容性与验证记录 |
| `SHA256SUMS.txt` | 初始发布内容的 SHA-256 校验值（解压后可在根目录校验） |
| `.gitignore` | 排除 `bin/`、`obj/`、运行数据、密钥、日志、打包产物 |

---

## 功能总览

完整操作说明见 [`AIIsland.Agent/README.md`](AIIsland.Agent/README.md)，这里只做索引：

### AI 对话与模型

- 直接调用 OpenAI 兼容的 `/chat/completions`，设置页可填接口地址、API Key、主模型与视觉模型、温度、深度思考、语气、轮次/动作上限、超时等。
- 标准 `messages` 多轮上下文；聊天记录、长期记忆、可迁移记忆 JSON；携带上下文开关与 0–60 条长度范围。
- 支持最多 4 张图片、单张 10MB，原图字节发送、`image_url.detail="high"`；已知 DeepSeek 文字模型带图时自动改用视觉模型（`VisionModelSupport`）。
- 前缀缓存与 DeepSeek 官方 API 费用估算：显示缓存命中率与每次约合人民币费用；价格快照 2026-12-18，内置 2026/2027 节假日。
- 模型按要求输出 JSON 协议，插件解析 `actions`（工具调用）、`reply`、`ask`，支持协议纠正、空回复和 `finish_reason=length` 重试与 `max_tokens` 扩展。

### ClassIsland 集成与 73 个工具

- 读取当前时间、课程状态、课表、科目、ClassIsland 设置等。
- 课表与档案管理：切换/创建/更新档案、时间表、课表、科目、课表群、预定课表、临时课表；改单节、对调课程、恢复原课表；按图片一次创建整套周课表与时间表（默认技能 `classisland-timetable-from-image.md`）。
- 提醒与语音：发送通知、朗读、定制课间/放学提醒；导航到 `classisland://` 页面。
- 组件配置/主界面布局切换；应用的公开设置项查询与修改。
- 长期记忆与可迁移 JSON；Agent 定时任务（`add_schedule` 等）。
- 完整的 73 个工具表、参数契约与安全确认规则见功能 README 和协议文档。

### 自动化

- **CASL（ClassIsland Automation Script Language）**：自研解释器，不依赖 Jint；支持变量、条件、循环、列表/映射、`action(id, settings)`、`rule(id, settings)`、`notify`、`speak`、`switch_layout`、`subject_id`、`get_setting`、`sleep`、`now`、`today`、`len`、`contains`、`log`、`assert` 等。
- CASL 任务支持 `when`（once/daily/weekdays/weekly，由插件调度器执行）、`cron`（5 段，ClassIsland 原生）和任意已注册事件 `trigger_id`；总开关、单任务开关、任务对话框、删除/核对均有工具。
- **1.23.0.0 新增 `ai_judge(问题, 图片?, 主题?)`**：调用已配置模型做一次严格 yes/no 判断，返回 `true`/`false`，直接用于 `if` 分支；支持文件、最多 4 张的列表或目录自动取最新图片；失败/模糊回答抛错并中止，不当成 `false`；不携带对话历史。
- **1.23.0.0 新增真正的 ClassIsland 触发器 `aiisland.trigger.aiDecision`**（“AIIsland · AI 判断结果”）：设置 `Topic`、`ExpectYes`，按非空主题接收 `ai_judge` 判断事件并触发工作流；同时提供可在自动化编辑器里直接选用的行动 `aiisland.automation.aiJudge`（`Question`、`ImagePaths`、`Topic`）。
- **SystemTools 联动**：通过通用 `action(id, settings)` 调用已安装的 SystemTools 2.5.1.0 行动，例如 `SystemTools.SetVolume`、`SystemTools.AdjustScreenBrightness`、`SystemTools.ScreenShot`、`SystemTools.LockScreen`、`SystemTools.ToggleWorkflow`；以 `list_classisland_actions` / `describe_classisland_action` 的实时结果为准，不修改 SystemTools 源码或 DLL。事件触发器需要 ClassIsland 自动化总开关；CASL 直接 `if` 分支不受它影响。
- 可选 **SuperAutoIsland** 集成：列项目、Blockly/JS 积木查询、创建项目与定时/事件任务；未安装时不影响其余功能。

### 界面与发布

- 「AI 对话」与「AI 组件设置」两个页面；独立精简聊天窗口（`classisland://plugins/aiagent/compact`，桌面快捷方式）；Skills/定时任务/CASL 任务对话框。
- 1.22.0.0 起采用新图标：ClassIsland 风格等距叠层卡片 + DeepSeek 蓝渐变白鲸徽标；提供 256px PNG、多尺寸 ICO 与可编辑 SVG。
- 当前版本 **1.23.0.0**；清单和程序集版本一致。

---

## 快速开始

### 环境要求

| 依赖 | 版本 / 说明 |
|---|---|
| Windows | 10/11 x64（插件为 `net8.0`，ClassIsland 基线 2.1.0.1） |
| .NET 8 SDK | **编译和运行烟测必需**，`dotnet --list-sdks` 应显示 `8.0.x`；本包不附 SDK/运行库 |
| ClassIsland | 2.1.0.1 已安装并可提供 `ClassIsland.Core.dll` 等程序集；本包不分发 ClassIsland |
| SystemTools（可选） | 用于 CASL 的实际系统控制联动；已按 2.5.1.0 联调，未安装时 AIIsland 其余功能照常 |
| SuperAutoIsland（可选） | 仅 SAI 集成相关功能；未安装时对应工具返回清晰错误 |
| 大模型 API Key | 不随包携带；在新电脑的 ClassIsland 设置页手工填写 |

### 在新电脑上安装预编译版本

1. 完全退出 ClassIsland，备份目标机原有的 `<ClassIsland 数据目录>\Plugins\AIIsland.Agent\`（如有）。
2. 把 [`dist/AIIsland.Agent.zip`](dist/AIIsland.Agent.zip) 解压到 `<ClassIsland 数据目录>\Plugins\AIIsland.Agent\`，确保该目录直接包含 `AIIsland.Agent.dll`、`AIIsland.Agent.deps.json`、`manifest.yml`。
3. 启动 ClassIsland，在日志确认加载 `AIIsland Agent(AIIsland.Agent,1.23.0.0)`；如旧目录遗留 `.disabled` 按 README 的故障排查处理。
4. 打开「设置 → AI 组件设置」填 API 地址/模型/API Key；打开「设置 → AI 对话」开始使用。
5. 如果要用 1.23.0.0 的事件触发器（`aiisland.trigger.aiDecision`），打开 ClassIsland 的**自动化总开关**；如果要用 SystemTools 系统行动，另外安装/启用 SystemTools 并确认所选功能启用（以列表查询结果为准）。

> 插件版本目录和运行配置目录是分开的：升级只替换 `Plugins\AIIsland.Agent\`，不要覆盖或带走 `Config\Plugins\AIIsland.Agent\` 里的个人配置。预编译发布包**不含**任何个人配置。

### 在新电脑上继续开发

```powershell
# 在解压出的包根目录执行（示例：ClassIsland 便携版目录）
cd .\AIIsland.Agent
.\build.ps1 -ClassIslandDir "D:\ClassIsland\app-2.1.0.1-0"

# 回到包根目录，运行无窗口烟测（会构建并刷新 dist）
cd ..
powershell -ExecutionPolicy Bypass -File .\dev\run-smoke.ps1 -ClassIslandDir "D:\ClassIsland\app-2.1.0.1-0"
```

更详细的 SDK 配置、构建参数、项目结构、调试和发布步骤见 [`DEVELOPMENT.md`](DEVELOPMENT.md)。

---

## 隐私、安全与迁移注意

- 压缩包不含 `agent-settings.json`、`conversation.json`、`memory.json`、`schedules.json`、日志、旧备份或开发机私有工具目录，也不含任何真实 API Key。烟测只访问本机 `127.0.0.1` 的 mock 服务器，使用 `test-key`/假数据。
- 预编译的 [`dist/AIIsland.Agent.zip`](dist/AIIsland.Agent.zip) 采用干净的 Release 构建（无 PDB、无调试符号、DLL 不含开发机的绝对源码路径）。源码重新构建后会按常规生成 PDB，这是开发目录的正常产物，不属于发布基线校验范围。
- 发布副本的文档已去除带用户名的开发机绝对路径；示例中的 `C:\Program Files\...`、`<ClassIsland 程序目录>` 等是占位/常见默认路径。清单 `manifest.yml` 保留原上游项目的 `author` 与 `url` 元数据。
- 新电脑第一次使用时需要重新填写 API Key；若要处理个人课表/聊天/记忆，请从旧电脑的 `Config\Plugins\AIIsland.Agent\` **自行按需迁移**，不要把其中含密钥的配置文件提交到公开仓库或公共压缩包。
- 插件会把你提供的对话内容/原图发送到你配置的 API 服务；`ai_judge` 每次调用是一次真实模型请求并可能计费。图片/触发事件与费用会计的细节见功能 README。
- 本包未附带或更改开源许可证；如需公开发布或再分发，请先核对上游署名与许可证要求。

---

## 校验

发布包的 SHA-256 位于压缩包旁的 `.sha256` 文件；解压后可在根目录执行：

```powershell
# 校验全部初始文件（PowerShell 7 示例）
Get-Content .\SHA256SUMS.txt | ForEach-Object {
    $hash, $rel = $_ -split '  ', 2
    if ((Get-FileHash -LiteralPath $rel -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hash) { Write-Error "Mismatch: $rel" }
}
"校验完成"
```

`SHA256SUMS.txt` 覆盖初始分发内容；运行 `build.ps1`/烟测后新生成的 `bin/`、`obj/`、`dist/AIIsland.Agent/` 和更新后的 `dist/AIIsland.Agent.zip` 不在基线内。验证记录见 [`RELEASE-NOTES.md`](RELEASE-NOTES.md)。
