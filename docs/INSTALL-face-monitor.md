# 后台低帧率人脸捕捉 — 安装与使用

本包对应 2026-12-23 早间的最终调整：**监控只做本地人脸捕捉，不调用任何线上大模型**。
每次捕捉到新的脸，把**整帧 PNG 直接平铺输出到 CASL 指定的 `faceOutputFolder`**；
没有 `event-0001` 等子目录，也没有 `session.json/events.jsonl`。AI 判断交给 CASL 的 `ai_judge` 读取该文件夹最新整帧完成。

## 包含内容

- `systemtools\`：SystemTools 2.5.1.0（`SystemTools.FaceExpressionMonitorStart` / `Stop` 后台捕捉服务；原单次抓拍 `SystemTools.FaceExpressionCapture` 保留）。
- `aiisland\AIIsland.Agent\`：AIIsland Agent 1.23.0.0 更新版（CASL 控制型语句 `face_monitor_start`、`face_monitor_stop`，skill/README/prompt 已说明“监控不调用 AI、由 CASL 的 ai_judge 判断”）。
- `cache\`：ONNX Runtime 1.20.1（应合并到 `Cache\SystemTools\`；已有 OpenCvSharp/Dlib 模型请保留）。
- `CASL-face-monitor-start-example.json` / `stop-example.json`：开始/停止任务示例。
- `VERIFICATION.md`：本次安装与实测记录。

## 手动安装（本机已自动安装）

1. 退出 ClassIsland。
2. 备份并替换：
   - `data\Plugins\SystemTools\` ← `systemtools\`
   - `data\Plugins\AIIsland.Agent\` ← `aiisland\AIIsland.Agent\`
   - 保留 `data\Config\Plugins\SystemTools\`、`data\Config\Plugins\AIIsland.Agent\` 下的配置（API Key、定时任务等）。
3. 把 `cache\` 合并到 `data\Cache\SystemTools\`。
4. 启动 ClassIsland，确认 SystemTools 的 FFmpeg 功能与 AIIsland 的 CASL 总开关开启。

## CASL 用法

开始捕捉（`faceOutputFolder` 是 CASL 要读取的文件夹；监控不接收 `aiPrompt`）：

```javascript
await face_monitor_start({
  deviceName: "F2 CAM",
  faceOutputFolder: "C:\\AIIsland-Shots\\FaceFrames",
  fps: 1,
  faceConfidence: 0.5,
  maxFaces: 12
});
```

CASL 的批量 AI 判断遍历该文件夹所有整帧（每张一次 AI 请求），识别结束后清空已处理图片：

```javascript
const anyFace = await ai_judge_all(
  "逐张判断这些整帧图片里是否有人脸？只回答 yes 或 no。",
  "C:\\AIIsland-Shots\\FaceFrames"
);
if (anyFace) {
  notify("人脸判断", "这一批整帧中检测到人脸");
}
```

停止：

```javascript
await face_monitor_stop();
```

## 行为要点

- 本地只运行 YOLO 人脸检测 +（可用时）Dlib 人脸特征去重；不加载/运行本地表情模型；**不调用线上 AI、不读取 API Key**。
- 无脸帧不输出图片；捕捉到新脸时，把整帧（640×480 PNG，不是裁剪图）直接写到 `faceOutputFolder\face-yyyyMMdd-HHmmss-fff.png`；先写临时文件再原子改名，避免 CASL 读到半个文件。
- 同一张脸在本次监控会话只捕捉一次（IoU 轨迹 + Dlib 特征；Dlib 不可用/失败时退化为轨迹去重，离开约 5 秒后再出现会再次捕捉）。一帧多个新脸只写一张整帧。
- 没有 `events\event-XXXX\`、`session.json`、`events.jsonl`；监控统计写在 ClassIsland 日志「人脸监控已停止…」。
- `ai_judge_all(问题, 文件夹)` 遍历文件夹顶层所有图片，逐张各发一次 AI（严格 yes/no）；每张成功后立即删除该图片，全部成功时文件夹清空；返回 true 表示至少一张 yes。失败时中止，已处理图片已删除、失败/未处理图片保留供重试；不支持主题参数。`ai_judge` 的目录模式仍只取最新一张且不清理（旧任务兼容）。
- 同一时间只允许一个监控；重复 `face_monitor_start` 报错；ClassIsland 退出时自动停止；监控不会自己结束，必须由 CASL 安排 `face_monitor_stop()`。
- `casl_run` 约 120 秒、定时任务约 3 分钟上限；正式使用请用开始/停止两个 CASL 任务。`imagePath` 可用静态测试图循环（不打开摄像头）。
- 是否把整帧发给 AI、何时发、发几次由 CASL 的 `ai_judge` 决定；`ai_judge` 每次调用都会真实计费，请勿无意义地高频循环。
- 旧监控字段 `saveFolder`、`enableAiRecognition`、`aiPrompt`、`aiSettingsPath` 已移除；`faceOutputFolder` 为必填。

详细说明见 `systemtools\README.md` 的「后台低帧率人脸监控」与 AIIsland skill。
