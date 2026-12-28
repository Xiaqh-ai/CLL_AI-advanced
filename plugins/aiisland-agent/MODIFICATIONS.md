# Modifications to AIIsland Agent

- **Upstream**: [qbw101/AIIsland](https://github.com/qbw101/AIIsland)
- **Base version**: AIIsland Agent 1.23.0.0, `manifest.yml` / `AIIsland.Agent.csproj`
- **Upstream license**: GPL-3.0 (`LICENSE` added from the GPL-3.0 text; upstream repository declares GPL-3.0)
- **Modification date**: 2026-12-21 ～ 2026-12-24 (Asia/Shanghai)
- **Modifier**: Xiaqh-ai / CLL AI Advanced repository

This directory is a **modified version** of AIIsland Agent. All upstream code remains under GPL-3.0.

## Modified files

| File | Changes |
|---|---|
| `src/Automation/AiJudgeService.cs` | Added `EnumerateFolderImages(folder)` (top-level supported images sorted by LastWriteTimeUtc then filename) for batch judging |
| `src/Automation/CaslInterpreter.cs` | Added CASL built-in `ai_judge_all(question, folder)`; added `face_monitor_start` / `face_monitor_stop` built-ins; added `ai_judge_all` to `BuiltinNames`; per-image logs, cleanup, failure handling; root-path guard |
| `skills/classisland-automation.md` | Documented `ai_judge_all`, its cleanup/failure semantics, face monitor batch workflow, `face_monitor_start` / `stop`, and AI judge topic behavior |
| `prompts/system-prompt.md` | Updated face-monitor guidance to use `ai_judge_all(question, faceOutputFolder)` and clarified `ai_judge` vs `ai_judge_all` |
| `README.md` | Added `ai_judge_all` section and updated monitor/face capture instructions; added file/log tools section (1.23.0.0, 2026-12-25) |

## 2026-12-25 新增：文件与日志工具

| File | Changes |
|---|---|
| `src/Agent/ToolCatalog.Files.cs` | **New**: 7 tools — `write_log`, `file_read`, `file_write`, `file_list`, `file_delete`, `file_move`, `file_copy`; default workspace = plugin config folder `workspace`; env override `AIISLAND_AGENT_WORKSPACE`; protected system paths; confirm checks |
| `src/Agent/ToolCatalog.cs` | Registers `AddFileTools(tools)` (73 → 80 tools) |
| `skills/file-and-logs.md` | **New** skill injected into the system prompt: workspace, tool usage, safety/confirmation, examples |
| `prompts/system-prompt.md` | Tool strategy + safety rules for file/log operations and confirmation |
| `README.md` | Tool table updated to 80 tools; new "文件与日志工具" section |

### File/log tools behavior

- `write_log`: append timestamped log line; default workspace `logs\agent-YYYYMMDD.log`; level INFO/WARNING/ERROR/SUCCESS; never overwrites.
- `file_read`: UTF-8/UTF-16 BOM text; `offset`/`limit`; 5MB limit; ~24000 returned chars.
- `file_write`: UTF-8 no-BOM text; create/overwrite (`mode=overwrite`) or append; auto parent dirs; overwriting an existing file requires `confirm:true`.
- `file_list`: directory listing with pattern/recursive/limit; default workspace returned as `path`.
- `file_delete` / `file_move`: require `confirm:true`; delete only files; move handles files/folders; protected system dirs rejected.
- `file_copy`: copies files/folders; existing destination file needs `overwrite:true` **and** `confirm:true`; destination folder must not exist.
- Protected roots: drive root, Windows, Program Files, Program Files (x86), System32; read/list remain allowed.
- Workspace resolution: `AIISLAND_AGENT_WORKSPACE` env → plugin `Paths.ConfigFolder\workspace` → `%LOCALAPPDATA%\AIIsland Agent\workspace` → `%USERPROFILE%\AIIsland Agent\workspace`.
- All handlers are offline local file operations; no network/AI calls; no API key access required.

The exact per-file diff relative to upstream 1.23.0.0 is not bundled as a patch because this repository starts from the development snapshot; the upstream project is linked above for comparison. New files (if any) are listed by git history / this document.

## New CASL behavior

### `ai_judge_all("问题", "文件夹")`

- Enumerates **all top-level** PNG/JPEG/GIF/WebP/BMP files in the folder; sorts oldest → newest.
- Calls `ICaslHost.JudgeAiAsync` once per image with a single `ImagePaths=[file]`, `Topic=""`, `Source="casl"`.
- Strict yes/no; any failure/ambiguous answer throws `CaslRuntimeException` and stops.
- After each successful judgment, deletes the image immediately. All success → folder's images are gone.
- Returns `true` if at least one answer is yes; `false` if all no or folder empty.
- On failure: already-processed images were deleted; failed and not-yet-processed images remain for retry.
- No topic parameter; no `AiJudgmentHub` event publication for batch. Use return value in CASL: `if (anyAlert) { ... }`.
- New files arriving during the snapshot loop are not deleted; they remain for the next call.
- Empty folder: returns false, no AI call; missing folder/invalid path/root directory: raises error.
- `ai_judge` directory mode remains **newest only, no cleanup** for backward compatibility with existing tasks (e.g. task `111` on a shared screenshots folder).

### `face_monitor_start(settings)` / `face_monitor_stop()`

- Control-type CASL built-ins mapping to SystemTools actions `SystemTools.FaceExpressionMonitorStart` / `FaceExpressionMonitorStop`.
- Settings: `deviceName`, `faceOutputFolder` (required), `fps` (1–5), `faceConfidence`, `maxFaces`, optional `imagePath` for static test input.
- They start/stop the SystemTools background capture service; the monitor itself does **not** call online AI.

## Verification notes

- Real API test: 3 synthetic images (2 prefilled + 1 monitor-written full frame) → 3 `AI 判断（casl，主题 ）：yes` logs → folder empty → CASL task success. See root `docs/VERIFICATION-face-monitor.md`.
- Fake-host unit tests covered mixed yes/no (3 requests, folder empty), all-no, empty folder, and failure retention; those temp test projects were not included in the repository.
- No API keys or user configuration are included in this directory; API key settings live only in the user's ClassIsland data directory.
