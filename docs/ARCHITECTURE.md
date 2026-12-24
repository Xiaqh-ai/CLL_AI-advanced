# 架构与数据流 · Architecture

本仓库包含三条相对独立、可单独使用、也可组合的链路：

1. **AI 助理/判断**（AIIsland Agent）
2. **本地人脸捕捉 → 批量 AI 判断**（SystemTools + AIIsland）
3. **Pico 2 W 教学安全按钮**（两块 Pico + 电脑监听器）

三条链路都运行在/服务于 ClassIsland 2.1.0.1（Windows）。

---

## 1. 总体组件图

```
┌────────────────────────────── 讲台电脑（Windows） ──────────────────────────────┐
│                                                                                │
│  ClassIsland.Desktop.exe                                                       │
│   ├─ SystemTools 2.5.1.0 插件                                                  │
│   │   ├─ 原有系统行动/组件/触发器                                              │
│   │   ├─ FaceExpressionCapture（单次，原功能，本地表情识别）                     │
│   │   └─ FaceExpressionMonitorStart/Stop（新增后台低帧率人脸捕捉）              │
│   │        ├─ RawCameraStream (FFmpeg rawvideo 640×480 bgr24, 1–5 fps)        │
│   │        ├─ YOLO 人脸检测 (ONNX Runtime) + Dlib/IoU 去重                      │
│   │        └─ 新脸 → 整帧 PNG（平铺 faceOutputFolder）                         │
│   └─ AIIsland.Agent 1.23.0.0 插件                                              │
│       ├─ AI 助理 / 工具 / 记忆 / 触发器                                         │
│       ├─ CASL：action / rule / notify / ai_judge / ai_judge_all / face_monitor_*│
│       ├─ AiJudgeService（OpenAI 兼容 API，严格 yes/no）                        │
│       └─ AiJudgmentHub → aiisland.trigger.aiDecision                          │
│                                                                                │
│  safety_listener.ps1（计划任务，最高权限，隐藏）                               │
│   └─ 读 COM5 ← 接收端 Pico；匹配 SAFETY_* → 结束 ClassIsland / 前台 Edge / 启动 ClassIsland │
└────────────────────────────────────────────────────────────────────────────────┘
                 ▲ USB CDC 115200                        │ USB 供电/数据
                 │                                       ▼
        ┌────────┴─────────┐  WiFi AP 192.168.4.1   ┌──────────────┐
        │ 接收端 Pico 2 W   │◀──── 2.4GHz 自建 AP ───│ 按钮端 Pico 2 W│
        │ receiver_main.py  │      TCP 5000          │ remote_main.py │
        │ LED / AP / TCP    │─── PING/PONG/KILL ────▶│ BOOTSEL/GP15   │
        └──────────────────┘                        └──────────────┘
```

ClassIsland 本体、AIIsland 的 AI 工具实现、SystemTools 的原功能均属上游；本仓库重点是其上的修改与 Pico 按钮。

---

## 2. AI 判断与 CASL 流程

### `ai_judge(question, image(s), topic?)`

1. CASL `AiJudgeAsync` 校验问题/参数 → 调用 `ICaslHost.JudgeAiAsync` → `ClassIslandCaslHost` → `AiJudgeService.JudgeAsync`。
2. `LoadImagesAsync` 解析：
   - 省略/`null`：纯文字问题；
   - 单个路径：一张图；
   - 路径数组：最多 4 张；
   - 目录：**仅取最新一张**（`LastWriteTimeUtc` 排序）；
   - 支持 PNG/JPEG/GIF/WebP/BMP，单张 ≤ 10 MB，完整原图字节。
3. `VisionModelSupport.Resolve` 根据是否带图选择主模型/视觉模型路由；向 OpenAI 兼容接口发送严格 JSON 提示：
   `{"answer":"yes|no","reason":"..."}`。
4. 解析失败/含糊/网络错误 → `Success=false` → CASL 抛错中止，不冒充 `false`。
5. 严格 yes/no 成功且 `topic` 非空 → 发布 `aiisland.trigger.aiDecision`，订阅者按 `Topic`/`ExpectYes` 匹配触发；不持久化/不重放。

### `ai_judge_all(question, folder)`（新增）

1. `EnumerateFolderImages` 枚举**顶层**所有受支持图片，按 `LastWriteTimeUtc`、文件名排序。
2. 对每张图片各调用一次 `JudgeAiAsync`（`ImagePaths=[单张]`，`Topic=""`），一次只发一张，不复用 4 张合并请求。
3. 每张成功 → 追加日志 → `File.Delete(file)`；全部成功后文件夹图片清空。
4. 返回 `true` 表示**至少一张** yes；全部 no 或空目录 → `false`；单张失败/异常/含糊 → 抛 `CaslRuntimeException` 中止，已处理图片已删、失败与未处理图片保留。
5. 不发布主题事件；需要联动用返回值 `if (any) { ... }`。
6. 不递归子目录；清理期间新到达的图片不在本次快照内，不会被删除。

> 旧任务如 `111` 仍使用 `ai_judge` 目录模式取最新一张；改用 `ai_judge_all` 才会遍历+清理。

---

## 3. 人脸监控（SystemTools capture-only）

### 启动/停止

- CASL `face_monitor_start({...})` → `ICaslHost.InvokeActionAsync("SystemTools.FaceExpressionMonitorStart", settings)`。
- `face_monitor_stop()` → `SystemTools.FaceExpressionMonitorStop`。
- 监控在 SystemTools 服务中后台运行；`face_monitor_start` 立即返回，不占住 CASL 任务。

### 每帧处理

1. `RawCameraStream` 以固定分辨率/帧率（640×480 bgr24，1–5 fps）持续读 FFmpeg 原始帧；`imagePath` 用于静态图片循环测试。
2. YOLO 人脸检测（`FacialExpressionRecognizer(loadEmotionModel:false)`，只检测，不加载表情模型）。
3. **新脸判定**：
   - 与当前轨迹 IoU 匹配（阈值 0.25）；
   - Dlib 可用时按 128 维人脸特征距离 < 0.5 判断是否同一张脸（会话内去重）；
   - Dlib 不可用/提取失败时退化为 IoU 轨迹（离开约 5 秒后再出现可再次捕捉）。
4. 出现新脸 → 保存**整帧**：`faceOutputFolder\face-yyyyMMdd-HHmmss-fff.png`（先 `.tmp` 再原子改名）；一帧多个新脸只写一张整帧。
5. 无脸帧不输出；不写 event 子目录 / session / events；**不调用线上 AI、不读取 API Key**。
6. 停止日志记录：帧数、累计检测次数、新脸数、输出整帧数、去重次数、输出目录、未调用线上 AI。

### 与 AI 的配合

```
face_monitor_start → 等待 → face_monitor_stop → ai_judge_all(question, faceOutputFolder)
                                                        │
                                                        ├─ 逐张视觉判断
                                                        ├─ 每张成功后删除
                                                        └─ 返回 any-yes
```

建议正式使用时拆成**开始任务 / 停止+判断任务**两个 CASL 定时任务（单任务 3 分钟超时）；测试可 `sleep(10)` + stop + judge。先 stop 再判断可避免判断期间来新帧导致文件夹非空。

---

## 4. Pico 安全按钮链路

### 正常命令

```
BOOTSEL/GP15 按下 → 按钮端计数（700 ms 窗口）
  1 → KILL             2 → EDGE_OFF             3 → START_CLASSISLAND
  → TCP 192.168.4.1:5000
  → 接收端 SUCCESS? 回 "OK" + 串口打印
       SAFETY_KILL / SAFETY_EDGE_OFF / SAFETY_START_CLASSISLAND
  → 接收端 LED 闪 3/2/1 下 → 恢复常亮 → SAFETY_RX_WAITING
  → 电脑监听器 SAFETY_* → 执行 → 写 safety_listener.log
```

- `KILL`：`Get-Process | ? ProcessName -match '^ClassIsland($|\.)'` → `Stop-Process -Force` → 验证无残留（`KILL_VERIFIED_NONE`）。
- `EDGE_OFF`：`ProcessName -match '^(msedge|MicrosoftEdge)$' -and MainWindowHandle != 0` → `Stop-Process -Force` → 验证（`EDGE_FOREGROUND_VERIFIED_NONE`）；不匹配后台 `msedge`/`msedgewebview2`/`MicrosoftEdgeUpdate`。
- `START_CLASSISLAND`：若已有 ClassIsland 则不重复；否则 `Start-Process` 配置的 exe（默认 `C:\CLL\app-2.1.0.1-0\ClassIsland.Desktop.exe`），最多等 10 秒确认进程出现。

### 心跳、超时与重新配对

- 按钮端：每 2 秒 `PING`，接收端 `PONG`；命令须 `OK`；收集点击时暂缓心跳。
- 接收端：读取循环 `recv` 超时 1 秒，检查 `last_rx`；> 6 秒无任何数据 → 记 `SAFETY_RX_HEARTBEAT_TIMEOUT`，关闭旧连接，`refresh_ap()` + 重建监听 socket，`SAFETY_RX_PAIRING`，LED 慢闪等待连接。
- 按钮端：心跳失败/ACK 丢失 → 关闭连接、`STA.disconnect()`、重新关联 WiFi、`connect_server()` 重试；接收端重启后自动恢复。
- 接收端并发/容量：单客户端长连接；`listen(2)` 队列；远程重连时旧连接已被超时关闭（或 `PEER_CLOSED`）。
- 串口桥：接收端只把精确 `SAFETY_*` 行打到 USB CDC 115200；监听器只识别三类信号，忽略其他行。

### 为什么接收端曾"卡死"

早期接收端使用 `conn.settimeout(None)` 阻塞读旧连接；按钮端断电后旧 TCP 成为半开连接，接收端一直等不到数据，也不会 `accept()` 新连接；旧 `main.py` 连 USB REPL 的 Ctrl-C 都不能打断。修复：
- 接收端读超时 + 6 秒心跳超时 → 关闭旧连接/重新配对；
- 按钮端强制断线重连 + 命令 ACK；
- 如果旧固件已卡死且 REPL 无法进入：BOOTSEL 下擦除 Flash（仅重插/重刷 UF2 不清文件系统），再写入新 main.py（`recover_receiver.ps1`）。

---

## 5. 数据与隐私边界

- **本地磁盘**：仅 `faceOutputFolder` 的整帧 PNG（会被 `ai_judge_all` 删除）与 `safety_listener.log`；无学生身份数据库。
- **线上**：仅 `ai_judge` / `ai_judge_all` 调用时把对应图片发给用户配置的 OpenAI 兼容服务；监控与按钮链路本身不联网。
- **USB/WiFi**：接收端 AP 仅本地 2.4 GHz，无互联网出口；按钮端不保存图片/聊天。
- **进程权限**：监听器最高权限；只按精确串口信号动作；`KILL` 只匹配 `ClassIsland*`；`EDGE_OFF` 只匹配有窗口的 Edge。

---

## 6. 已知限制与取舍

- 人脸监控仅 1–5 fps；不是安防/考勤级系统；小脸/遮挡/侧脸可能漏检；Dlib 模型缺失时去重退化。
- `ai_judge_all` 顺序请求，图片多时耗时/费用线性增长；CASL 约 3 分钟上限，需分批。
- AI 判断仅严格 yes/no，不代表事实正确；请勿用于奖惩/成绩唯一依据。
- 按钮端 WiFi 重连时间取决于 AP/信号；期间按键可能被忽略。
- Edge 多进程架构：关闭有窗口的浏览器进程会带走同实例的渲染/GPU 子进程；后台-only 不会被双击结束。
- Pico 默认 WiFi 密码公开，部署前修改；按钮端必须独立供电；监听器为 Windows 专用。
- 模型为 AGPL-3.0；仓库整体 GPL-3.0；详见第三方许可。
