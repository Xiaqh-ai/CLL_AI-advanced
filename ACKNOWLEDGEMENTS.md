# 致谢与上游项目 · Acknowledgements

CLL AI Advanced 不是一个从零开始的项目。它由作者在学校 ClassIsland 环境中的实际改造、排错和硬件实验组成，**核心平台与插件基础来自以下开源项目和社区**。没有他们的工作，就没有这个仓库。

如果你通过本项目受益，请优先给这些上游项目点 Star、报告问题或参与贡献。

## 核心上游

### ClassIsland

- 项目：[ClassIsland/ClassIsland](https://github.com/ClassIsland/ClassIsland)
- 作者：HelloWRC 与 ClassIsland 贡献者
- 许可：GPL-3.0
- 本项目使用：ClassIsland 2.1.0.1 平台、`ClassIsland.Core` / `ClassIsland.Shared` / `ClassIsland.PluginSDK`，以及 CASL/自动化、触发器、行动、设置、提醒等扩展点。
- 感谢 ClassIsland 让「课表/大屏」成为一个真正可编程的桌面平台；本项目所有插件与 CASL 脚本都运行在它的生态中。

### AIIsland / AIIsland Agent

- 项目：[qbw101/AIIsland](https://github.com/qbw101/AIIsland)
- 作者：qbw
- 许可：GPL-3.0
- 本仓库位置：[`plugins/aiisland-agent/`](plugins/aiisland-agent/)
- 本项目在 AIIsland Agent **1.23.0.0** 的基础上做的修改：
  - 新增 CASL 内置 `ai_judge_all(question, folder)`（全量逐张 AI 判断 + 成功后清理 + 失败保留）；
  - 新增 CASL 控制型语句 `face_monitor_start` / `face_monitor_stop`，供 SystemTools 后台人脸捕捉联动；
  - 更新默认技能 `skills/classisland-automation.md`、提示词与 README，说明 `ai_judge` 与 `ai_judge_all` 的区别、监控不调用线上 AI、心跳/错误边界；
  - 保持原有 `ai_judge` 的目录模式只取最新一张且不清理，以兼容已有任务。
- 感谢 qbw 把 AI 助理、工具调用、CASL、触发器与 ClassIsland 结合得如此完整；本项目的「AI 判断 → 自动化」完全建立在 AIIsland 的基础之上。

### SystemTools

- 项目：[Programmer-MrWang/SystemTools](https://github.com/Programmer-MrWang/SystemTools)
- 作者：Programmer-MrWang
- 许可：GPL-3.0
- 本仓库位置：[`plugins/systemtools/`](plugins/systemtools/)
- 本项目在 SystemTools **2.5.1.0** 的基础上做的修改：
  - 新增 **后台低帧率人脸捕捉**：`FaceExpressionMonitorStart` / `FaceExpressionMonitorStop` 行动与服务；`RawCameraStream` 持续 FFmpeg 原始帧流、YOLO 人脸检测、Dlib 去重、IoU 轨迹、整帧 PNG 平铺输出；
  - 设置页 `FaceExpressionMonitorSettingsControl` 与 `FaceExpressionMonitorSettings`；
  - 保留原有单次多脸 `FaceExpressionCapture`、表情识别与其他系统工具功能；
  - 新增/更新 README 中的人脸监控说明；
  - 配套的模型与识别方案来自下方 Facial-Expression-Recognition。
- 感谢 Programmer-MrWang 提供如此丰富的 ClassIsland 系统行动/组件工具箱；没有 SystemTools 的摄像头、FFmpeg、通知与系统行动，这套课堂自动化很难落地。

### Facial-Expression-Recognition 与 YOLO 模型

- 项目：[AND-Q/Facial-Expression-Recognition](https://github.com/AND-Q/Facial-Expression-Recognition)
- 作者：AND-Q 及上游贡献者
- 许可：**AGPL-3.0**（上游仓库 LICENSE；其中使用的 Ultralytics 部分同为 AGPL-3.0）
- 模型发布：[v1.0.0](https://github.com/AND-Q/Facial-Expression-Recognition/releases/tag/v1.0.0)
- 本仓库使用：
  - `yolov11n-face.onnx`（由 `yolov11n-face.pt` 导出，960×960，YOLOv11n 人脸检测）；
  - `fer2013_plus_best.onnx`（`fer2013_plus_best.pt` 导出，224×224，6 类表情分类）；
  - `labels.json` 及 `Services/FacialExpressionRecognizer.cs` 中的推理流程复现；
  - 详见 [`plugins/systemtools/Assets/FacialExpression/NOTICE.md`](plugins/systemtools/Assets/FacialExpression/NOTICE.md)。
- 感谢 AND-Q 提供可用的 YOLO 人脸/表情模型与流程图；也感谢 Ultralytics 在 YOLO 上的长期工作。**这些模型为 AGPL-3.0**，再分发/网络使用请遵守其许可。

### Raspberry Pi / Pico 2 W / MicroPython / picotool

- [Raspberry Pi Pico 2 W](https://www.raspberrypi.com/products/raspberry-pi-pico-2-w/) — 硬件、CYW43439 WiFi、RP2350。
- [MicroPython](https://micropython.org/) — Pico 2 W 固件 `RPI_PICO2_W-20260406-v1.28.0.uf2`（MIT），`rp2.bootsel_button()`、`network` AP/STA、`socket`、`machine.Pin("LED")`。
- [pico-sdk-tools / picotool](https://github.com/raspberrypi/pico-sdk-tools/releases) — 2.3.1，BOOTSEL 擦除/刷写/重启；硬件工具。
- 感谢 Raspberry Pi 基金会与 MicroPython 社区让两块十几美元的板子可以做成一个稳定、离线、可恢复的课堂安全按钮。

### 其他工具与库

- [Dlib](http://dlib.net/) / [DlibDotNet](https://github.com/takuya-takeuchi/DlibDotNet) — 人脸特征去重（模型见 `data/Cache/SystemTools/Models` 说明；随运行时下载/缓存）。
- [OpenCvSharp](https://github.com/shimat/opencvsharp) — OpenCV 的 .NET 封装。
- [ONNX Runtime](https://onnxruntime.ai/) — 本地 ONNX 模型推理。
- [.NET](https://dotnet.microsoft.com/) — C# / .NET 8 运行时与 SDK。
- [pyserial](https://github.com/pyserial/pyserial)、[mpremote](https://github.com/micropython/micropython/tree/master/tools/mpremote)、[Playwright](https://playwright.dev/) — 串口/固件刷写/自动化测试辅助。
- [PowerShell](https://github.com/PowerShell/PowerShell) — 电脑端监听器、安装与恢复脚本。
- 感谢 ClassIsland 社区中所有分享插件、脚本、排错经验的老师和同学；本仓库的许多细节来自真实课堂中的反复试错。

## 个人致谢

- 感谢使用并提出需求、一起实测按钮、断电恢复和 AI 判断的课堂/同事/同学。
- 感谢所有在 GitHub 上无私分享代码、模型、文档与问题解答的开发者。
- 特别感谢 **DeepSeek / AI 编码助手**在需求澄清、代码编写、构建、测试与文档整理上的辅助；最终代码、部署与课堂使用由维护者负责。

## 说明

- 本项目与上述上游作者/组织**没有隶属、赞助或官方认可关系**。
- 上游名称、Logo、模型和代码的版权归各自作者所有；本仓库的修改不改变其原始许可。
- 如果发现遗漏的署名或许可证信息，请提交 Issue，我们会尽快补充。
