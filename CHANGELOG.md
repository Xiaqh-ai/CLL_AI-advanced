# Changelog

本仓库将作者在 2026-12-21 ～ 2026-12-24 期间对 ClassIsland AI 套件的修改整合为一个可复现的仓库。日期为 Asia/Shanghai。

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
