# 第三方组件与许可 · Third-Party Notices

本文件列出本仓库中**随仓库分发**或**用于构建/运行**的主要第三方作品。具体许可证文本以各项目仓库为准；此处仅作归属说明，不构成法律意见。

> 如果你是版权人并认为署名/许可说明不准确，请按 [SECURITY.md](SECURITY.md) 或仓库 Issue 联系我们更正。

## 1. 随仓库源码分发的上游项目

| 组件 | 位置 | 上游 / 作者 | 许可 | 备注 |
|---|---|---|---|---|
| **AIIsland**（AIIsland Agent 1.23.0.0 基线） | `plugins/aiisland-agent/` | [qbw101/AIIsland](https://github.com/qbw101/AIIsland)，作者 qbw | **GPL-3.0** | 修改分支；`plugins/aiisland-agent/LICENSE` 为 GPL-3.0 文本；本仓库改动见 CHANGELOG 与 git 历史 |
| **SystemTools**（2.5.1.0 基线） | `plugins/systemtools/` | [Programmer-MrWang/SystemTools](https://github.com/Programmer-MrWang/SystemTools)，作者 Programmer-MrWang | **GPL-3.0** | 修改分支；原 `LICENSE` 保留；新增 face monitor 服务/设置/行动/文档 |
| **Facial-Expression-Recognition 模型/方案** | `plugins/systemtools/Assets/FacialExpression/` | [AND-Q/Facial-Expression-Recognition](https://github.com/AND-Q/Facial-Expression-Recognition)，作者 AND-Q | **AGPL-3.0** | `yolov11n-face.onnx`、`fer2013_plus_best.onnx`、`labels.json`；见同目录 `NOTICE.md` 与 `LICENSE-AGPL-3.0.txt` |
| **Ultralytics YOLO**（模型训练/导出基础） | 同上模型来源 | [Ultralytics](https://github.com/ultralytics/ultralytics) | **AGPL-3.0** | 上游 Facial-Expression-Recognition 项目使用的 YOLO11；再分发模型需遵守 AGPL-3.0 |
| **MicroPython Pico 2 W 固件** | `pico-safety-button/firmware/RPI_PICO2_W-v1.28.0.uf2` | [MicroPython](https://github.com/micropython/micropython)，Raspberry Pi Pico 2 W port；构建日期 2026-04-06 | **MIT** | 来自官方 [RPI_PICO2_W v1.28.0](https://micropython.org/download/RPI_PICO2_W/)；未修改固件二进制 |
| **ClassIsland 插件图标/文档中的引用** | 各插件目录 | [ClassIsland](https://github.com/ClassIsland/ClassIsland) 等 | GPL-3.0 / 各作者 | ClassIsland 本体**未**导入仓库；插件图标来自 AIIsland / SystemTools 上游；保留原文件 |

## 2. 构建 / 运行时依赖（不随源码直接提供）

以下包由 NuGet 还原或由系统提供；许可证以其包元数据/上游为准。

| 依赖 | 用途 | 许可（上游声明，供参考） |
|---|---|---|
| ClassIsland 2.1.0.1 / `ClassIsland.Core` / `ClassIsland.Shared` / `ClassIsland.Shared.IPC` / `ClassIsland.PluginSDK` 2.0.0.1 | 插件运行平台/编译引用 | **GPL-3.0**（ClassIsland） |
| DlibDotNet 19.21.0.20220724 | Dlib 的 .NET 绑定（SystemTools） | MIT（DlibDotNet）；Dlib 本身为 Boost Software License |
| Microsoft.ML.OnnxRuntime 1.20.1 | ONNX 本地推理 | MIT |
| OpenCvSharp4 / OpenCvSharp4.Extensions / OpenCvSharp4.runtime.win 4.9.0 | OpenCV .NET 封装与运行时 | Apache-2.0（OpenCvSharp）；OpenCV 本身 Apache-2.0 |
| System.Drawing.Common 8.0.0 | 图像处理 | MIT |
| Microsoft.Windows.CsWin32 0.3.269 | P/Invoke 源生成 | MIT |
| Microsoft.Extensions.DependencyInjection 8.0.0 | 依赖注入 | MIT |
| System.Management 11.0.0-preview.1.26104.118 | 系统管理 | MIT |
| .NET 8 / Windows Desktop Runtime | 运行时与 SDK | MIT |
| FFmpeg（SystemTools 既有依赖） | 摄像头帧采集 / 音频等 | FFmpeg 自身许可（LGPL/GPL，视构建而定）；由用户的 SystemTools 环境提供 |
| Python / pyserial / mpremote | 刷写与辅助脚本（开发机） | PSF / BSD-3-Clause / MIT |

> 以上包版本来自 `plugins/systemtools/SystemTools.csproj`、`plugins/aiisland-agent/AIIsland.Agent.csproj` 和上游清单；不同 ClassIsland 版本可能引用不同补丁版本。请以实际还原的包为准。

## 3. AGPL-3.0 特别提示（模型资产）

`plugins/systemtools/Assets/FacialExpression` 下的 **模型文件、来源说明和识别方案** 来自 AGPL-3.0 上游：

- 再分发本仓库源码或安装包（尤其包含 `.onnx` 模型、运行时与文档）时，请遵守 **AGPL-3.0** 的源码提供、版权声明、许可传递以及**网络使用**条款。
- 如果你不希望承担 AGPL-3.0 义务，请从你的部署/再分发中**移除**该目录模型及依赖它们的 `FaceExpressionRecognizer`/表情识别功能，并替换为许可兼容的模型；仅保留本项目原创的 Pico 按钮、AI 判断、监控框架等仍需遵守仓库整体 GPL-3.0。
- 完整 AGPL-3.0 文本见 [`plugins/systemtools/Assets/FacialExpression/LICENSE-AGPL-3.0.txt`](plugins/systemtools/Assets/FacialExpression/LICENSE-AGPL-3.0.txt)，来源说明见 `NOTICE.md`。

## 4. 免责声明

- 本仓库按“现状”提供，不附带任何明示或暗示担保；因使用本仓库造成的数据丢失、课程中断、设备损坏、账号/API 费用或合规问题，由使用者自行承担。
- 涉及学生/课堂视频、人脸、AI 判断和自动结束进程的功能，请确保获得学校/家长/学生必要授权并符合当地法规与学校制度。
- `ai_judge` / `ai_judge_all` 的结果可能出错，不应作为学生评价、纪律处分或安全关键决策的唯一依据。
