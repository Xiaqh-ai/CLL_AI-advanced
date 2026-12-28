# CLL AI Advanced · ClassIsland 智能进阶套件

> **AI 判断 · 课堂人脸监控 · CASL 自动化 · Pico 2 W 教学安全按钮**  
> 一套面向班级多媒体电脑（ClassIsland + Windows）的实战型「AI + 自动化」组合：让 ClassIsland 不止能打铃、放音乐、切布局，还能看、能判断、能联动，以及用一块**不联网的实体按钮**在需要时结束或启动它。

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4)](https://dotnet.microsoft.com/)
[![ClassIsland 2.1.0.1](https://img.shields.io/badge/ClassIsland-2.1.0.1-4B8BBE)](https://github.com/ClassIsland/ClassIsland)
[![MicroPython 1.28.0](https://img.shields.io/badge/MicroPython-1.28.0-2B2728)](https://micropython.org/)
[![Raspberry Pi Pico 2 W](https://img.shields.io/badge/Pico-2%20W-C51A4A)](https://www.raspberrypi.com/products/raspberry-pi-pico-2/)

> 本项目是**基于上游开源项目的学校实际部署修改版**，不是 ClassIsland / AIIsland / SystemTools 官方仓库。上游致谢与许可详见 [ACKNOWLEDGEMENTS.md](ACKNOWLEDGEMENTS.md)、[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

> **ClassIsland 插件市场**：`AIIsland.Agent` 已按官方发布文档提交审核（PluginIndex PR #270，等待维护者审核）；通过后可在 ClassIsland 插件市场搜索 **AIIsland Agent** 安装。插件主页已设为本仓库；正式插件包见 [Release 1.23.0.0](https://github.com/Xiaqh-ai/CLL_AI-advanced/releases/tag/1.23.0.0)。

---

## ✨ 这套东西能做什么

### 1. 🤖 AIIsland Agent 1.23.0.0 — 会写课表、会定时、会判断的 ClassIsland 助理

`plugins/aiisland-agent/` 是 AIIsland Agent 的增强分支：

- **OpenAI 兼容 API / 视觉模型**：在 ClassIsland 中直接和 AI 对话，让 AI 调用 ClassIsland 的工具（改课表、创建定时任务、设置提醒、切换布局等）。
- **AI 是 / 否判断**：`ai_judge("图中是否有人？", "图片路径", "可选主题")` 严格输出 yes/no；带主题时发布 `aiisland.trigger.aiDecision` 触发器事件，可由工作流订阅。
- **`ai_judge_all("问题", "文件夹")`（本项目新增）**：遍历目标文件夹**所有**图片，一张一次请求、一张一次判断，成功后立即删除该图；识别结束文件夹清空。适合「人脸监控输出一批整帧 → AI 逐张判断 → 清空」的循环。
- **CASL 自动化脚本**：内置 `ai_judge`、`ai_judge_all`、`face_monitor_start`、`face_monitor_stop` 等，让脚本直接控制 SystemTools 摄像头监控。
- **文件与日志工具（1.23.0.0 新增）**：模型可调用 `write_log`（追加带时间戳日志）、`file_read`、`file_write`、`file_list`、`file_delete`、`file_move`、`file_copy`（共 80 个工具）。默认工作区为插件配置目录下的 `workspace`；覆盖已有文件、移动、删除都需要 `confirm:true`，Windows/Program Files 等系统目录受保护。详见 [AIIsland README](plugins/aiisland-agent/README.md) 的「文件与日志工具」。
- **后台多脸监控联动**：`face_monitor_start({ deviceName, faceOutputFolder, fps, ... })` / `face_monitor_stop()` 调用 SystemTools 的本地监控，不占用 CASL 任务。

### 2. 👁 SystemTools 2.5.1.0 — 本地人脸捕捉 + 整帧输出

`plugins/systemtools/` 是 SystemTools 的定制分支，新增了**低帧率本地人脸捕捉**：

- **只做本地捕捉，不调用线上 AI**：YOLO 人脸检测 +（可用时）Dlib 特征去重；检测到**新脸**时把**整帧**直接保存到 `faceOutputFolder\face-yyyyMMdd-HHmmss-fff.png`。
- 同一张脸在一次监控会话只输出一次；多人同框只写一张整帧；无脸不输出。没有事件子目录 / session / events 文件，便于用 `ai_judge_all` 直接扫描。
- 人脸**表情识别/单次识别**保留了原有的 `FaceExpressionCapture` 行动与本地模型（详见 `plugins/systemtools/README.md`、`Assets/FacialExpression/NOTICE.md`）。
- 注意：模型资产来自 **AGPL-3.0** 上游，再分发/网络使用请遵守相应条款。

### 3. 🎮 Pico 2 W 教学安全模式按钮（本次新增）

`pico-safety-button/` 是一个**不依赖路由器/互联网**的实体按钮：

| 连按次数 | 效果 |
|---|---|
| **单击** | 强制结束电脑上**所有 ClassIsland 进程**（安全模式/紧急关闭） |
| **双击** | 只结束**前台 Edge 窗口**进程；无窗口的后台 Edge、WebView2、Edge 更新器不受影响 |
| **三击** | 启动 ClassIsland（若未运行） |

- 两块 Raspberry Pi Pico 2 W：一块插电脑当**接收端**（自建 WiFi AP + TCP + USB 串口桥），另一块独立供电当**按钮端**（开机自动连接收端，读取 BOOTSEL 按键 / 可选 GP15 外接按钮）。
- 双方每 2 秒 PING/PONG 心跳；接收端 6 秒无信号自动关闭旧连接、刷新 AP 与监听 socket，回到配对等待；按钮端断电重启后自动重连。接收端收到命令后**不关机、不重启**，恢复常亮继续等待下一次信号。
- 完整说明、接线、电脑端安装、恢复脚本见 [pico-safety-button/README.md](pico-safety-button/README.md)。

---

## 🧩 仓库结构

```
CLL_AI-advanced/
├─ README.md                     ← 你正在读的总览
├─ LICENSE                       ← GPL-3.0（除标注的第三方/AGPL 资产）
├─ ACKNOWLEDGEMENTS.md           ← 致谢与上游作者
├─ THIRD_PARTY_NOTICES.md        ← 第三方许可清单
├─ CHANGELOG.md                  ← 版本与改动记录（本次「进阶套件」）
├─ SECURITY.md / CONTRIBUTING.md ← 安全披露 / 参与开发
├─ docs/
│  ├─ BUILD.md                   ← 从源码构建、测试、发布
│  ├─ ARCHITECTURE.md            ← 数据流 / 模块关系 / 时序
│  ├─ PRIVACY-AND-SECURITY.md    ← API Key、照片、课堂隐私、按钮权限
│  ├─ INSTALL-face-monitor.md    ← 插件安装步骤（face monitor 发布包）
│  └─ VERIFICATION-face-monitor.md
├─ plugins/
│  ├─ aiisland-agent/            ← AIIsland Agent 1.23.0.0 源码
│  └─ systemtools/               ← SystemTools 2.5.1.0 源码（含模型资产与 AGPL 声明）
├─ pico-safety-button/
│  ├─ firmware/                  ← receiver_main.py / remote_main.py / MicroPython UF2
│  ├─ pc/                        ← safety_listener.ps1 / safety_control.ps1 / 安装与恢复脚本
│  └─ docs/                      ← VERIFICATION.md / verification.log
├─ examples/                     ← CASL 示例 JSON（face monitor / ai_judge_all）
└─ releases/
   ├─ CLL-AI-Advanced-plugins-2.5.1.0-1.23.0.0.zip  ← 可直接安装的插件完整包
   └─ PicoSafetyButton.zip                           ← 按钮项目打包（固件+脚本+文档）
```

**哪些依赖没有放进仓库？**

- **ClassIsland 2.1.0.1** 本体（GPL-3.0，上游发布）：请从 [ClassIsland Releases](https://github.com/ClassIsland/ClassIsland/releases) 下载安装；本仓库只包含两个插件与文档。
- **.NET 8 SDK**、NuGet 包、Python / `mpremote` / `picotool` 等开发工具不在仓库内，获取方式见 [docs/BUILD.md](docs/BUILD.md)。
- 可选生态插件 **SuperAutoIsland** 等未修改、未打包；AIIsland 的 README 提到它是可选联动对象。
- 模型文件（`plugins/systemtools/Assets/FacialExpression/*.onnx`，约 16 MB）**已随源码**放在 `plugins/systemtools`；完整安装包 `releases/*plugins*.zip` 也包含运行所需运行时 `cache/`。

---

## 🚀 快速开始

> 目标环境：Windows 10/11 x64；ClassIsland **2.1.0.1**；.NET 8（仅开发/构建需要）；管理员权限（安装插件、注册安全按钮计划任务需要）。

### A. 安装插件（推荐直接用发布包）

1. 退出 ClassIsland。
2. **备份** `ClassIsland 数据目录\Plugins\SystemTools` 与 `...\AIIsland.Agent`（若已存在）。
3. 解压 [`releases/CLL-AI-Advanced-plugins-2.5.1.0-1.23.0.0.zip`](releases/CLL-AI-Advanced-plugins-2.5.1.0-1.23.0.0.zip)：
   - 把包里的 `systemtools/` 复制为 `数据目录\Plugins\SystemTools`；
   - 把包里的 `aiisland/AIIsland.Agent/` 复制为 `数据目录\Plugins\AIIsland.Agent`；
   - `cache/` 是 SystemTools 的 ONNX Runtime 本地推理缓存，复制到 `数据目录\Cache\SystemTools`（或参照包内 `INSTALL.md` 的说明）。
4. 启动 ClassIsland。在「AIIsland Agent 设置」里**填入你自己的 API Key**（不建议使用共享 Key；本仓库不含 Key、不代替你付 API 费用）。
5. 打开 ClassIsland 自动化总开关（如果要用事件触发器）。CASL/AI 判断示例见 [examples/](examples/)，详细字段见 [AIIsland README](plugins/aiisland-agent/README.md) 与 [SystemTools README](plugins/systemtools/README.md)。

> 更细的安装/验证步骤见 [`docs/INSTALL-face-monitor.md`](docs/INSTALL-face-monitor.md) 与 [`docs/VERIFICATION-face-monitor.md`](docs/VERIFICATION-face-monitor.md)。

### B. 部署 Pico 2 W 按钮

见 [pico-safety-button/README.md](pico-safety-button/README.md)。最短路径：

1. 两块 Pico 2 W 刷 `pico-safety-button/firmware/RPI_PICO2_W-v1.28.0.uf2`；
2. 用 `mpremote` 写入接收端/按钮端 `main.py`；
3. 电脑上以管理员身份运行 `pc/install_listener_task.ps1`；
4. 按钮端接独立 USB 电源，短按 BOOTSEL 单击/双击/三击即可控制。

### C. 典型联动：人脸监控 → 批量 AI 判断 → 清空

```javascript
// CASL（由 ClassIsland / AIIsland 定时触发）
await face_monitor_start({
  deviceName: "F2 CAM",
  faceOutputFolder: "C:\\CLL-Shots\\FaceFrames",
  fps: 1,
  faceConfidence: 0.5,
  maxFaces: 12
});

await sleep(10);              // 等监控捕捉；正式使用可用两个定时任务分别 start/stop
await face_monitor_stop();

// 遍历整个文件夹的所有图片，每张一次 AI；成功后立即删除；全部结束即清空
const anyAlert = await ai_judge_all(
  "逐张判断整帧中是否有学生正在走神或睡觉？只回答 yes 或 no。",
  "C:\\CLL-Shots\\FaceFrames"
);

if (anyAlert) {
  notify("人脸判断", "这一批整帧中检测到需要关注的情况");
}
```

- `ai_judge` 保持旧行为：目录模式只取**最新一张**、不清理；
- `ai_judge_all` 是新增的**全量遍历 + 清理**版本；失败时保留失败/未处理图片，已处理的已删除；
- `face_monitor_start` 只做本地捕捉，**不调用线上 AI**；`ai_judge_all` 才产生模型费用。图片会发送给你配置的 AI 服务，请先在 [PRIVACY-AND-SECURITY.md](docs/PRIVACY-AND-SECURITY.md) 确认合规。

---

## 🛠 从源码构建

完整步骤、依赖包与验证命令见 [docs/BUILD.md](docs/BUILD.md)。概览：

```powershell
# SystemTools（需要 .NET 8 SDK；NuGet 会还原依赖）
dotnet build .\plugins\systemtools\SystemTools.csproj -c Release

# AIIsland.Agent（先安装 ClassIsland 2.1.0.1；修改 ClassIslandDir 为你的安装路径）
.\plugins\aiisland-agent\build.ps1 -Configuration Release `
  -ClassIslandDir "C:\Program Files\ClassIsland\app-2.1.0.1-0" `
  -DistDir ".\dist\aiisland"
```

- **构建环境**：Windows x64、.NET 8 SDK、ClassIsland 2.1.0.1（AIIsland 编译引用其 DLL）；SystemTools 的模型文件已随仓库提供。
- 修改后的系统工具 DLL 与 AIIsland Agent 版本仍沿用 `1.23.0.0` / `2.5.1.0` 以匹配原插件清单；请以本仓库的 `CHANGELOG.md` 与 git 记录区分构建。

---

## ✅ 验证状态（截至 2026-12-24）

| 验证项 | 结果 |
|---|---|
| AIIsland `ai_judge_all`：3 张图片逐张 AI → 文件夹清空 | 通过（真实 API，3 次 `AI 判断 ... yes`；测试任务成功；空目录/失败保留均有单测） |
| 人脸监控：本地捕捉、无人脸不输出、多脸一帧一张整帧、去重 | 通过（见 `docs/VERIFICATION-face-monitor.md`） |
| 安全按钮：单击杀 ClassIsland / 双击只关前台 Edge / 三击启动 / 连续接收 / 心跳超时重配对 / 断电自动重连 | 通过（见 `pico-safety-button/docs/VERIFICATION.md` 与 `verification.log`） |
| 计划任务最高权限启动、日志与失败重试 | 通过 |
| 隐私：仓库不含 API Key、个人配置、学生图像、运行日志 | 已检查（见 [PRIVACY-AND-SECURITY.md](docs/PRIVACY-AND-SECURITY.md)） |

> 未做/需注意：本仓库的修改不改变上游插件的全部既有功能；AIIsland 的工具列表、SystemTools 原有行动均沿用上游文档。不同 ClassIsland 版本/机器上的 UI 与摄像头设备名可能不同，请按本机调整。测试环境与具体命令见各验证文档。

---

## 🧭 设计与目录导读

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)：从「一句话/一张图」到 ClassIsland 动作、以及安全按钮的串口→进程路径。
- [docs/BUILD.md](docs/BUILD.md)：SDK/NuGet/构建/本地验证/发布包生成。
- [pico-safety-button/README.md](pico-safety-button/README.md)：Pico 固件、按键规则、WiFi/串口协议、计划任务与恢复。
- [plugins/aiisland-agent/README.md](plugins/aiisland-agent/README.md)：AIIsland 的 AI 判断、CASL、工具与设置。
- [plugins/systemtools/README.md](plugins/systemtools/README.md)：SystemTools 的功能、人脸监控字段与模型说明。

---

## 🔐 隐私与安全（请先读）

- **不包含 API Key**。`agent-settings.json`、ClassIsland 个人配置、课表、聊天/记忆、定时任务、学生照片、运行日志均未进入仓库；`pico-safety-button/docs/verification.log` 是清理了用户路径的测试日志。
- **AI 判断会把图片发给你配置的模型服务**（例如 DeepSeek 视觉模型）；不要把真实学生面部/课堂画面用于未经许可的测试或公开传播。仓库里的测试使用公开合成人脸图。
- **`face_monitor_start` 不调用线上 AI**，但会持续使用摄像头并本地推理；请仅在合法、必要、已告知的课堂场景使用，并设置合理 `fps`/`maxFaces`。
- **Pico 按钮监听器以最高权限运行**，可结束 ClassIsland、关闭前台 Edge、启动 ClassIsland。请只在可信电脑上安装；默认 WiFi 密码是公开示例，使用前请修改。
- **模型资产为 AGPL-3.0**：见 `plugins/systemtools/Assets/FacialExpression/NOTICE.md`、`LICENSE-AGPL-3.0.txt`。再分发包含模型的安装包时请遵守 AGPL-3.0 的源码提供与网络使用条款。
- **`ai_judge_all` 会删除已成功判断的图片**：请只把它指向专用输出文件夹；不要指向包含原始素材/重要图片的目录。

详见 [docs/PRIVACY-AND-SECURITY.md](docs/PRIVACY-AND-SECURITY.md) 与 [SECURITY.md](SECURITY.md)。

---

## 🙏 致谢

本项目站在许多优秀开源项目的肩膀上，完整清单与许可证见 [ACKNOWLEDGEMENTS.md](ACKNOWLEDGEMENTS.md)。特别感谢：

- **ClassIsland**（HelloWRC 与贡献者）— 让班级多媒体大屏可编程、可定制的核心平台。
- **AIIsland**（qbw）— 为 ClassIsland 带来 AI 助理与智能自动化；本仓库的 `plugins/aiisland-agent` 是在其 1.23.0.0 基础上修改的版本。
- **SystemTools**（Programmer-MrWang）— 丰富的 ClassIsland 行动/组件/系统工具；本仓库的 `plugins/systemtools` 是在其 2.5.1.0 基础上修改的版本。
- **Facial-Expression-Recognition**（AND-Q）与 **Ultralytics YOLO** — 人脸检测/表情识别模型与方案（AGPL-3.0）。
- **Raspberry Pi / MicroPython / picotool / pico-sdk** — Pico 2 W 硬件、MicroPython v1.28.0、刷写与恢复工具。
- **Dlib / DlibDotNet / OpenCvSharp / ONNX Runtime / .NET / PowerShell / pyserial / mpremote** 等所有依赖的作者与维护者。

---

## 📄 License

除另有说明的第三方文件外，本仓库的原创修改与整合文档采用 **GNU General Public License v3.0（GPL-3.0）**，见 [LICENSE](LICENSE)。  
其中：

- `plugins/systemtools` 继承上游 **GPL-3.0**；
- `plugins/aiisland-agent` 继承上游 **GPL-3.0**；
- `plugins/systemtools/Assets/FacialExpression` 下的模型与识别方案来自 **AGPL-3.0** 上游，适用其单独的 AGPL-3.0 条款；再分发请同时遵守 GPL-3.0 与 AGPL-3.0；
- MicroPython UF2 为 **MIT**；其余第三方组件见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

如果你只需要其中某个插件，请同时保留其上游 LICENSE 与 NOTICE，不要移除版权声明。

---

## 🤝 参与/反馈

- 发现 bug / 有改进：请阅读 [CONTRIBUTING.md](CONTRIBUTING.md) 后提交 Issue / Pull Request。
- 安全问题（特别是 API Key、模型资产许可、按钮权限、隐私）：请按 [SECURITY.md](SECURITY.md) 私下报告，不要公开贴出密钥或学生照片。
- 本项目主要面向作者自己学校的实际部署；欢迎 fork 成适合你学校版本，但请保留上游署名与许可证。

---

*Last updated: 2026-12-24 · 维护者：Xiaqh-ai · 仅作为个人/学校项目分享，与 ClassIsland、AIIsland、SystemTools 上游无隶属关系。*
