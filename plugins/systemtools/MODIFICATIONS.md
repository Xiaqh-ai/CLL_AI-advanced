# Modifications to SystemTools

- **Upstream**: [Programmer-MrWang/SystemTools](https://github.com/Programmer-MrWang/SystemTools)
- **Base version**: SystemTools 2.5.1.0, `manifest.yml` / `version.json`
- **Upstream license**: GPL-3.0 (original `LICENSE` retained)
- **Modification date**: 2026-12-21 ～ 2026-12-23 (Asia/Shanghai)
- **Modifier**: Xiaqh-ai / CLL AI Advanced repository

This directory is a **modified version** of upstream SystemTools. All upstream code remains under GPL-3.0; the added model assets are subject to AGPL-3.0 (see `Assets/FacialExpression/NOTICE.md`).

## Added files (background low-fps face capture)

| File | Purpose |
|---|---|
| `Services/FaceExpressionMonitorService.cs` | Background capture service: RawCameraStream → YOLO face detect → Dlib/IoU dedupe → full-frame PNG flat output; start/stop lifecycle; stats logs; no online AI |
| `Services/RawCameraStream.cs` | Persistent FFmpeg rawvideo (640×480 bgr24, 1–5 fps), including `-re -loop 1 -framerate` image input for tests |
| `Settings/FaceExpressionMonitorSettings.cs` | Settings model: `deviceName`, `faceOutputFolder` (required), `imagePath` (test), `fps`, `faceConfidence`, `maxFaces`; removed old AI/event fields |
| `Controls/FaceExpressionMonitorSettingsControl.cs` | Settings UI control |
| `Actions/FaceExpressionMonitorStartAction.cs` | Action `SystemTools.FaceExpressionMonitorStart` |
| `Actions/FaceExpressionMonitorStopAction.cs` | Action `SystemTools.FaceExpressionMonitorStop` |

## Modified files

- `Plugin.cs` — register monitor service, settings, actions, stop-for-shutdown.
- `README.md` — new "后台低帧率人脸监控" section, usage, fields, behavior, limits, AGPL notice.
- `SystemTools.csproj` / project references if needed for new files (no new package beyond upstream's ONNX Runtime/Dlib/OpenCV).
- Other files adjusted during compilation for the new action/service wiring (see git history if initialized from original; this repository starts as a snapshot).

## Behavior changes vs upstream

- New `Actions/FaceExpressionMonitorStartAction` / `Stop` and `Services/FaceExpressionMonitorService`.
- The monitor **only captures locally**; it never calls a remote AI or reads an API key.
- New face → **one full frame PNG** at `faceOutputFolder\face-yyyyMMdd-HHmmss-fff.png`; first `.png.tmp` then atomic rename.
- Same face once per session (Dlib encoding distance < 0.5; falls back to IoU tracking when Dlib unavailable/encoding fails; ~5 s absence before recapture).
- Multiple new faces in one frame → one full-frame PNG; no-face frames are not written.
- No `events\event-XXXX`, `session.json`, or `events.jsonl` output from the monitor.
- Existing one-shot `SystemTools.FaceExpressionCapture` and its local emotion recognition behavior are retained (not changed to capture-only monitor).
- Removed monitor fields `saveFolder`, `enableAiRecognition`, `aiPrompt`, `aiSettingsPath`; added `faceOutputFolder` (required).

## Model assets / AGPL-3.0

- `Assets/FacialExpression/yolov11n-face.onnx`, `fer2013_plus_best.onnx`, `labels.json` and the recognizer approach come from **AND-Q/Facial-Expression-Recognition** (AGPL-3.0).
- See `Assets/FacialExpression/NOTICE.md` and `LICENSE-AGPL-3.0.txt`.
- `Microsoft.ML.OnnxRuntime` 1.20.1 runtime files are shipped in the release bundle's `cache\` (also available from NuGet); Dlib models/runtime are provided by the user's existing SystemTools cache (`data\Cache\SystemTools`).

## Build / verification

- Build: `dotnet build SystemTools.csproj -c Release` (.NET 8 SDK, Windows x64).
- Hardware/camera tests and AI batch verification are recorded in repository root `docs/VERIFICATION-face-monitor.md` and the offline/local evidence notes. Tests used synthetic/public face images only; no real student data was added to the repository.
