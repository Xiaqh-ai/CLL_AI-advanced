# Changelog

本仓库将作者在 2026-12-21 ～ 2026-12-24 期间对 ClassIsland AI 套件的修改整合为一个可复现的仓库。日期为 Asia/Shanghai。

## 2026-12-28 — AIIsland Agent 提交 ClassIsland 插件市场

- `plugins/aiisland-agent/manifest.yml`：插件主页 `url` 改为 `https://github.com/Xiaqh-ai/CLL_AI-advanced`，`author` 改为 `Xiaqh-ai`，描述补充「基于 qbw101/AIIsland 的 CLL AI Advanced 增强分支」；README 顶部增加项目主页 / Releases 链接。
- 按 ClassIsland「发布插件」文档创建正式插件 Release **`1.23.0.0`**（tag 严格为 `a.b.c.d`）：https://github.com/Xiaqh-ai/CLL_AI-advanced/releases/tag/1.23.0.0
  - 附件 `AIIsland.Agent.cipx`：584,626 字节，MD5 `7E90EBB103871DCDE5BFB8566D573ED5`，SHA-256 `87FC615AC0951B3F42CA1E89CD56049AB01457CEE3A5E32A5AC545975781CBC6`。
  - 发行日志包含 `<!-- CLASSISLAND_PKG_MD5 {"AIIsland.Agent.cipx":"7E90EBB103871DCDE5BFB8566D573ED5"} -->`；匿名下载核对 MD5 一致。
- 新增 PluginIndex 清单 `AIIsland.Agent.yml`（`repoOwner: Xiaqh-ai`、`repoName: CLL_AI-advanced`、`assetsRoot: main/plugins/aiisland-agent`、`artifactName: AIIsland.Agent.cipx`），向上游 `ClassIsland/PluginIndex` 发起 PR **#270**：https://github.com/ClassIsland/PluginIndex/pull/270
  - 已用官方 `ClassIsland.PluginIndexGenerator` 本地校验通过：成功添加插件 `AIIsland.Agent`（version `1.23.0.0`，MD5 与 Release 一致，readme/icon 地址指向本仓库）。
  - 市场已有上游 AIIsland（`ClassIsland.AISmartClass`，qbw101/AIIsland）；我们的 `AIIsland.Agent` 作为独立插件条目提交，未改上游条目，可共存。
  - PR 当前 `open`，等待维护者审核/批准首次贡献者工作流；通过后进入 2.x 插件市场。
- 说明：上一版 `v1.0.0` Release 保留；新增 `1.23.0.0` 为符合索引生成器版本格式的插件发布。同时已把 12/25 的文件/日志工具源码、提示词、技能与文档同步到公开仓库 `plugins/aiisland-agent/`，保证公开源码与 Release `1.23.0.0` 安装包一致。

## 2026-12-25 — AIIsland Agent 新增文件与日志工具（73 → 80）

- 新增 `src/Agent/ToolCatalog.Files.cs`：`write_log`、`file_read`、`file_write`、`file_list`、`file_delete`、`file_move`、`file_copy`；`ToolCatalog.cs` 注册 `AddFileTools`。
- `write_log`：追加 `[yyyy-MM-dd HH:mm:ss] [LEVEL] message` 到默认工作区 `logs\agent-YYYYMMDD.log`（或自定义 `file`）；不会覆盖。
- 默认工作区：`AIISLAND_AGENT_WORKSPACE` 环境变量 → 插件配置目录 `workspace`（`ClassIsland数据目录\Config\Plugins\AIIsland.Agent\workspace`）→ `%LOCALAPPDATA%\AIIsland Agent\workspace` → `%USERPROFILE%\AIIsland Agent\workspace`；支持绝对路径。
- 安全：覆盖已有文件、删除、移动、覆盖复制均需 `confirm:true`；拒绝磁盘根目录与 Windows/Program Files/System32 等系统目录；`file_read` 5MB 上限、分页、约 24000 字符返回上限；`file_list` 默认 200 条、最大 1000；文本读取/写入 UTF-8，复制/移动支持二进制。
- 新增默认技能 `skills/file-and-logs.md`；更新 `prompts/system-prompt.md`（工具策略、安全与确认）、`README.md`（80 个工具 + 文件/日志章节）与 `MODIFICATIONS.md`。
- 17 项无窗口 handler 测试全部通过（写日志追加、时间戳、新建/覆盖/追加、确认保护、分页读取、列目录、复制/移动/删除、系统目录拒绝、默认工作区等）；已重新构建并安装到本机 ClassIsland 的 AIIsland Agent 1.23.0.0。
- 同步重新打包：`releases/AIIsland.Agent.cipx`（583,604 B，SHA-256 `7627d90c86f10d16e986443167c3810a20ca8a9260611e3c10107ce4c15bb9fb`）与插件完整包（20,867,730 B，SHA-256 `2ce143a040408b306983450767a080069fbaf1f1988ffda5aa247c6d107c50d3`，内含新版 `.cipx` 与 `aiisland/AIIsland.Agent/`）。

## 2026-12-25 — Release 补入 ClassIsland `.cipx` 插件包

- 将桌面上的 `AIIsland.Agent.cipx`（ClassIsland 打包的 AIIsland Agent 1.23.0.0 插件，566,799 B，SHA-256 `646a2118aa3a9f2e9fc6a3d1ab7b7e9b9d93a05aa5c9d4eb4d359af88518b845`）加入 `releases/AIIsland.Agent.cipx`；
- 重新打包 `releases/CLL-AI-Advanced-plugins-2.5.1.0-1.23.0.0.zip`：在根目录补入 `AIIsland.Agent.cipx`（与旧的 `archive/legacy-2026-12-18/AIIsland.Agent.cipx` 字节相同，该包已包含 `ai_judge_all` / `face_monitor_start`）；
- GitHub Release `v1.0.0` 的插件完整包已替换为包含 `.cipx` 的新版，并单独提供 `AIIsland.Agent.cipx` 下载；`SHA256SUMS.txt` 同步更新。
- 不含新增密钥/个人数据；`.cipx` 内为编译插件 DLL、说明/技能/提示词与图标，未含 API Key。

## 2026-12-24 — Pico 安全按钮多击 & 仓库整理

### Pico 2 W 教学安全按钮
- **新增多击状态机**（按钮端 `remote_main.py`）：
  - 700 ms 窗口内计数；窗口结束后 `1 → KILL`、`2 → EDGE_OFF`、`3 → START_CLASSISLAND`，4 次及以上忽略；
  - 单击现在延迟约 0.7 秒执行；收集点击期间暂停心跳，避免阻塞吞掉后续按键；
  - 每按一次按钮端 LED 闪一下，按几次闪几次。
- **双击只结束前台 Edge**：监听器只选择 `msedge` / `MicrosoftEdge` 且 `MainWindowHandle != 0` 的窗口进程；无窗口的后台 Edge、WebView2、更新器不被主动结束。实测后台-only 时保留、有窗口时只杀窗口 PID。
- **三击启动 ClassIsland**：未运行时启动配置的 `ClassIsland.Desktop.exe` 并验证进程出现；已运行则记录 `CLASSISLAND_ALREADY_RUNNING`。
- 接收端新增 `EDGE_OFF` → `SAFETY_EDGE_OFF`、`START_CLASSISLAND` → `SAFETY_START_CLASSISLAND`；处理后同样恢复常亮 + `SAFETY_RX_WAITING`。
- 监听器新增 `install_listener_task.ps1`、`-ClassIslandExe` 参数；`-DryRun` 覆盖三类动作。
- 测试钩子 `trigger_now` 支持 `2`/`3` 注入模拟点击（真实计数/窗口）以及直接命令；测试后已清除。

### 仓库
- 建立 `CLL_AI-advanced` 统一仓库：Pico 按钮 + AIIsland Agent 1.23.0.0 源码 + SystemTools 2.5.1.0 源码 + 发布包 + 总 README / 致谢 / 第三方许可 / 构建 / 架构 / 隐私与安全文档。
- 清理本机用户路径；移除测试图片、个人数据与运行日志；保留去敏的按钮验证日志。

## 2026-12-23 — 心跳超时重新配对、批量 AI 判断、人脸监控定型

### Pico 安全按钮
- **心跳 + 超时重新配对**：
  - 按钮端每 2 秒 `PING` / 接收端回 `PONG`；按钮端命令必须收到 `OK` 才算成功；
  - 接收端 6 秒无任何数据 → `SAFETY_RX_HEARTBEAT_TIMEOUT` → 关闭旧连接 → 刷新 AP + 重建监听 socket → `SAFETY_RX_PAIRING`（LED 慢闪）→ 等待按钮端自动重连；
  - 修复“发送端断电后接收端卡死在旧 TCP 连接、不再 accept 新连接”的问题。
- **接收一次后恢复等待**：接收端不关机/不重启；LED 闪后恢复常亮并记录 `SAFETY_RX_WAITING`；同一连接可连续处理多次 `KILL`。
- 按钮端自动重连：收不到 `PONG` 或 `OK` 时关闭旧连接、强制重关联 WiFi；修复发送端重启后卡在旧连接的问题。
- 接收端固件恢复流程：BOOTSEL → 擦除 Flash（MicroPython UF2 不擦文件系统，旧阻塞 `main.py` 会再次运行）→ 刷 MicroPython v1.28.0 → 写新 `receiver_main.py`；提供 `recover_receiver.ps1`。
- 电脑监听器：计划任务 `PicoSafetyButtonListener`（登录启动、最高权限、隐藏窗口）；`safety_control.ps1` 支持 status/disable/enable。

### AIIsland Agent 1.23.0.0
- 新增 CASL **`ai_judge_all(问题, 文件夹)`**：枚举目录顶层所有受支持图片，逐张各请求一次 AI；每张成功后立即删除；返回 true 表示至少一张 yes；全部 no/空目录返回 false；失败/含糊立即中止，保留失败与未处理图片。
- 修复/加固：目录模式 `ai_judge` 仍只取最新一张且不清理（保持旧任务 `111` 兼容）；新增 `AiJudgeService.EnumerateFolderImages` 按修改时间排序；`ai_judge_all` 拒绝磁盘根目录；每张结果记录日志。
- CASL 新增 `face_monitor_start` / `face_monitor_stop`，联动 SystemTools 后台人脸捕捉；更新 skill / system prompt / README。
- 保留并文档化 `ai_judge` 的主题触发器行为（`aiisland.trigger.aiDecision`）；`ai_judge_all` 不支持主题，需分支时使用返回值。

### SystemTools 2.5.1.0
- **人脸监控定型为 capture-only**（不调用线上 AI、不读取 API Key）：
  - 本地 YOLO 人脸检测 + Dlib 去重（不可用时退化为 IoU 轨迹）；
  - 新脸出现时把**整帧**（640×480 PNG）直接输出到 `faceOutputFolder\face-yyyyMMdd-HHmmss-fff.png`；
  - 同一张脸一次会话只输出一次；无脸不输出；多人同框一张整帧；无事件子目录/session/events 文件；
  - 先写 `.tmp` 再原子改名为 `.png`；
  - `faceOutputFolder` 必填；移除旧监控字段 `saveFolder`、`enableAiRecognition`、`aiPrompt`、`aiSettingsPath`；
  - 保留单次 `FaceExpressionCapture` 与表情识别功能。
- 新增 `RawCameraStream`（FFmpeg rawvideo 长期流，640×480 bgr24，1–5 fps）、`FaceExpressionMonitorService` / Settings / SettingsControl / Start/Stop Actions。
- 文档：SystemTools README 人脸监控章节；与 `ai_judge_all` 的配合说明。

### 验证
- `ai_judge_all`：fake host 单测覆盖混合 yes/no、全 no、空目录、失败保留；安装后真实 CASL 任务 3 张图 → 3 次 AI 判断 yes → 文件夹 0 项；任务成功。
- 按钮：真实按键结束 ClassIsland；双/三击通过点击注入 + 真实逻辑验证；后台/前台 Edge 区分实测；接收端重启自动重连与按钮端断电重连实测。详见 `pico-safety-button/docs/VERIFICATION.md`。

## 2026-12-22 — SystemTools 人脸监控与表情能力

- 早期迭代：YOLO 人脸/表情模型（`yolov11n-face.onnx`、`fer2013_plus_best.onnx`）本地推理、ONNX Runtime 1.20.1、Dlib 去重、FFmpeg 摄像头采集；
- 实现单次多脸 `FaceExpressionCapture`、设置页、事件输出等；后被 2026-12-23 的「capture-only + 整帧 + 平铺输出」监控方案替代部分行为；
- 模型许可与来源说明加入 `Assets/FacialExpression/NOTICE.md`（AGPL-3.0）。

## 2026-12-21 — AIIsland Agent 1.23.0.0 开发基线

- AI 是/否判断（`ai_judge`、视觉模型自动路由、严格 JSON 解析、失败报错）；
- AIIsland 触发器 `aiisland.trigger.aiDecision` 与相关行动/设置；
- CASL 自动化脚本、技能、工具与 SystemTools 联动；
- 1.23.0.0 开发发布包与隐私审计（原发布记录；本仓库的源码以 2026-12-24 整理版为准）。

## 2026-12-18 及以前（继承自上游工作）

- AIIsland Agent 1.16.0.0 及此前版本、ClassIsland 智能助理、AI 课表/提醒、工具调用、长期记忆等来自 qbw101/AIIsland 上游。
- SystemTools 2.5.1.0 的原有行动/组件/触发器来自 Programmer-MrWang/SystemTools 上游。
- 更早的 ClassIsland 插件生态（AISmartClass、Liquid Glass 设置、SuperAutoIsland 等）为作者此前/本机使用项目，**未**包含在本仓库；详见致谢中的上游链接。
