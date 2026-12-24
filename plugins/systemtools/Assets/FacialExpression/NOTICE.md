# Facial Expression Recognition 模型来源与许可

本目录中的模型与识别方案来自：

- 上游项目：`AND-Q/Facial-Expression-Recognition`
- 项目地址：https://github.com/AND-Q/Facial-Expression-Recognition
- 模型发布：https://github.com/AND-Q/Facial-Expression-Recognition/releases/tag/v1.0.0
- 上游许可：GNU Affero General Public License v3.0（AGPL-3.0，见上游仓库 LICENSE；其 `ultralytics` 部分同样为 AGPL-3.0）

本插件中使用的文件：

| 文件 | 上游来源 | 说明 |
|---|---|---|
| `yolov11n-face.onnx` | `yolov11n-face.pt` | YOLOv11n 人脸检测；导出 ONNX（opset 12，960×960，用于课堂远景小脸） |
| `fer2013_plus_best.onnx` | `fer2013_plus_best.pt` | YOLOv11n-cls 表情分类；导出 ONNX（opset 12，224×224），6 类：anger / disgust / happiness / neutral / sad / surprise |
| `labels.json` | 由模型类别顺序整理 | 表情英文与中文显示名 |

本插件的 `Services/FacialExpressionRecognizer.cs` 复现了上游 `yolo_face_detection.py` 的主要推理流程：
检测框向外扩展 20%，裁剪区域转为灰度三通道后送入表情模型。
为适应教室摄像头画面，默认人脸检测置信度从上游示例的 0.8 调整为 0.5，输入从 640 调整为 960（详见 README）。
预处理（letterbox、缩放、灰度、0–1 归一化）为 C# 实现，不依赖 Python / PyTorch / Ultralytics 运行时。

**发布注意**：上游为 AGPL-3.0。若再分发本插件（尤其是包含这些模型的版本），请遵守 AGPL-3.0 的源码提供、许可声明与网络使用条款；如不愿承担 AGPL 义务，请移除本目录的模型并自行替换为许可兼容的模型。
