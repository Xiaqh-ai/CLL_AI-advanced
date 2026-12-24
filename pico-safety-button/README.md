# Pico 2 W 教学安全模式按钮

两块 Raspberry Pi Pico 2 W 通过自带 WiFi 组成一个**无需路由器、无需互联网**的点对点课堂控制按钮：

- **单击**：强制结束所有 ClassIsland 进程（安全模式 / 紧急关闭）。
- **双击**：只关闭**前台 Edge 窗口**进程（不主动结束后台 Edge / WebView2 / 更新器）。
- **三击**：启动 ClassIsland（未运行时）；已在运行则不重复启动。

> 本项目最初用于 IT 课堂：教师不在教室时，用一块独立供电的 Pico 远程控制讲台电脑上的 ClassIsland / Edge。

## 目录

- `firmware/receiver_main.py` — 接收端固件（插在讲台电脑 USB，开 WiFi AP + TCP 服务器 + USB 串口桥）。
- `firmware/remote_main.py` — 按钮端固件（独立供电，连接接收端 AP，读取 BOOTSEL 按键并发送命令）。
- `firmware/RPI_PICO2_W-v1.28.0.uf2` — 本项目的 MicroPython 固件（Pico 2 W，v1.28.0，2026-04-06）。
- `pc/safety_listener.ps1` — 电脑端串口监听器（读接收端串口、执行动作）。
- `pc/safety_control.ps1` — 查看 / 停用 / 启用监听器。
- `pc/install_listener_task.ps1` — 注册登录启动计划任务。
- `pc/recover_receiver.ps1` — 接收端卡死时的 BOOTSEL 恢复脚本。
- `docs/verification.log` — 真实测试日志（已清理本机用户名路径）。
- `docs/VERIFICATION.md` — 验证摘要与设计说明。

## 按键与执行规则

按钮端在 **700 ms** 窗口内累计按下次数；最后一次按下后等待 700 ms 无新按键，再执行对应命令：

| 连按次数 | 命令 | 电脑端动作 |
|---|---|---|
| 1 | `KILL` | 强制结束所有进程名匹配 `^ClassIsland($\|\.)` 的进程 |
| 2 | `EDGE_OFF` | 只结束拥有可见顶层窗口（`MainWindowHandle != 0`）的 `msedge` / `MicrosoftEdge` 进程 |
| 3 | `START_CLASSISLAND` | 若 ClassIsland 未运行则启动配置的 `ClassIsland.Desktop.exe`；已运行则记录 `CLASSISLAND_ALREADY_RUNNING` |
| ≥4 | — | 忽略并记录 `SAFETY_REMOTE_CLICKS n -> IGNORED` |

注意：

- 因为要区分单/双/三击，**单击会延迟约 0.7 秒执行**；按下时按钮端 LED 会闪一下，按几次闪几次。
- 双击/三击**不会**先执行单击的“结束 ClassIsland”。
- Edge 的“前台”判定是**有可见顶层窗口**的浏览器主进程。后台无窗口的 `msedge`、`msedgewebview2`、Edge 更新器都不是目标。关闭有窗口的浏览器进程后，同一 Edge 实例的子进程会随 Edge 自身一起退出；纯后台时双击只记录 `NO_FOREGROUND_EDGE_PROCESS`，不会杀后台。
- 监听器只处理 `SAFETY_KILL` / `SAFETY_EDGE_OFF` / `SAFETY_START_CLASSISLAND` 三条精确串口信号，其他串口输出忽略。

## 架构

```
按钮端 Pico 2 W（独立 USB 电源）
  BOOTSEL / GP15 按钮
        │  WiFi STA  192.168.4.16（DHCP）
        ▼
接收端 Pico 2 W（插电脑 USB，COM5）
  WiFi AP: PicoSafety-Rx / PicoSafety2026
  TCP 192.168.4.1:5000  ← 远程 PING/KILL/EDGE_OFF/START_CLASSISLAND
  USB CDC 115200        → "SAFETY_..." 行
        │  USB
        ▼
电脑 safety_listener.ps1（计划任务，最高权限，隐藏窗口）
  SAFETY_KILL              → Stop-Process 所有 ClassIsland*
  SAFETY_EDGE_OFF          → Stop-Process 仅 MainWindowHandle≠0 的 msedge/MicrosoftEdge
  SAFETY_START_CLASSISLAND → 启动 ClassIsland.Desktop.exe（如未运行）
```

### 通信协议

- 按钮端每 **2 秒**发送 `PING\n`，接收端回 `PONG\n`（心跳）。
- 接收端若 **6 秒**没有收到任何数据（`PING` 或命令），认为旧连接失效：
  1. 打印 `SAFETY_RX_HEARTBEAT_TIMEOUT no_signal_ms=6000`；
  2. 关闭旧 TCP 连接；
  3. 刷新 AP、重建监听 socket；
  4. 打印 `SAFETY_RX_PAIRING`，LED 慢闪，等待按钮端重新连接。
- 按钮端收到不到 `PONG`、或命令没有收到 `OK`，会关闭旧连接、强制重新关联 WiFi 并重连。
- 按钮端**断电/重启后自动重连**：接收端 6 秒无心跳 → `SAFETY_RX_HEARTBEAT_TIMEOUT` → `SAFETY_RX_PAIRING` → 按钮端重新上电后 `SAFETY_RX_ACCEPT` + `SAFETY_RX_WAITING`。实测接收端无需重启，COM5 不掉。
- 接收端一次命令执行完不会关机/重启；LED 闪对应次数（单 3 下、双击 2 下、三击 1 下）后恢复常亮，打印 `SAFETY_RX_WAITING`，继续等待下一次命令。

### 状态灯

| 设备 | LED 状态 |
|---|---|
| 接收端 | 配对等待（无连接）慢闪；已连接/等待命令常亮；收到命令闪 1–3 下后恢复常亮 |
| 按钮端 | 空闲灭；开机连接闪 2 下；每次按下闪 1 下 |

## 准备硬件

1. **接收端**：一块 Pico 2 W，插在电脑 USB（既是数据也是供电）。
2. **按钮端**：另一块 Pico 2 W，正式使用请接**独立 USB 电源/充电器或充电宝**，不要接电脑（电脑只插接收端）。
3. 两块板刷同一版本 MicroPython v1.28.0（`firmware/RPI_PICO2_W-v1.28.0.uf2`）。
   - 首次刷写：拔下 USB，按住板载 **BOOTSEL**，插回 USB，出现 `RP2350` 磁盘后松手，把 UF2 复制进去，等待自动重启。
4. 用 `mpremote`（`pip install mpremote`）写入固件：

```powershell
# 接收端（假设 COM5）
mpremote connect COM5 fs cp .\firmware\receiver_main.py :main.py
mpremote connect COM5 reset

# 按钮端（假设 COM4）
mpremote connect COM4 fs cp .\firmware\remote_main.py :main.py
mpremote connect COM4 reset
```

5. 默认 WiFi：SSID `PicoSafety-Rx`，密码 `PicoSafety2026`，接收端 IP `192.168.4.1:5000`。  
   **请修改为自己环境的密码**：同时改两个固件顶部的 `SSID` / `KEY`，重新写入并复位。

> 接收端 COM 口通常为 `COM5`（USB 序列号 `ACA1C19C88A473BD`）；按钮端调试时为 `COM4`。如果电脑上 COM 号不同，请用设备管理器确认，并在计划任务参数里调整 `-Port`。

## 电脑端安装

1. 将 `pc\` 下的脚本复制到一个固定目录，例如 `C:\CLL\SafetyButton\pc\`。
2. 确认 ClassIsland 路径（默认 `C:\CLL\app-2.1.0.1-0\ClassIsland.Desktop.exe`）；不同则修改计划任务参数 `-ClassIslandExe`。
3. **以管理员身份**打开 PowerShell，注册并启动计划任务：

```powershell
powershell -ExecutionPolicy Bypass -File .\pc\install_listener_task.ps1 `
  -Port COM5 `
  -ClassIslandExe "C:\CLL\app-2.1.0.1-0\ClassIsland.Desktop.exe"
```

  该任务 `PicoSafetyButtonListener` 在用户登录时以**最高权限、隐藏窗口**启动监听器，运行期间持续读取接收端串口。

4. 查看 / 停用 / 启用：

```powershell
powershell -ExecutionPolicy Bypass -File .\pc\safety_control.ps1 status
powershell -ExecutionPolicy Bypass -File .\pc\safety_control.ps1 disable
powershell -ExecutionPolicy Bypass -File .\pc\safety_control.ps1 enable
```

> `disable` 会停止计划任务并结束监听器，但**不会**结束 ClassIsland；出问题时可立即用它终止安全按钮功能。直接拔掉接收端 Pico 也能让按钮失效。

日志：`pc\safety_listener.log`（与监听器脚本同目录）。  
`-DryRun` 模式只记录将执行的动作，不杀进程、不启动应用：

```powershell
powershell -ExecutionPolicy Bypass -File .\pc\safety_listener.ps1 -Port COM5 -DryRun
```

## 验证摘要（2026-12-23 ~ 12-24 实测）

完整日志见 [docs/verification.log](docs/verification.log)；摘要见 [docs/VERIFICATION.md](docs/VERIFICATION.md)。

- 单击：`KILLED ClassIsland.Desktop:...` → `KILL_VERIFIED_NONE`，所有 ClassIsland 进程退出。
- 双击（仅后台 Edge）：`NO_FOREGROUND_EDGE_PROCESS`，后台 `msedge` 全部保留。
- 双击（打开一个 Edge 窗口后）：`EDGE_FOREGROUND_KILLED msedge:9856[...]` → `EDGE_FOREGROUND_VERIFIED_NONE`，且 ClassIsland 保持运行。
- 三击（ClassIsland 未运行）：`CLASSISLAND_START_REQUESTED` → `CLASSISLAND_STARTED ClassIsland.Desktop:2308`。
- 接收端连续接收两次：两次 `KILL` 均在同一 TCP 连接处理，各自回到 `SAFETY_RX_WAITING`，接收端未重启、COM5 未掉线。
- 心跳超时：静默客户端 6 秒后 `SAFETY_RX_HEARTBEAT_TIMEOUT no_signal_ms=6000` → `SAFETY_RX_PAIRING after_heartbeat_timeout` → 重连 `SAFETY_RX_ACCEPT`。
- 按钮端实际断电：15:32:45 超时 → 15:32:46 重新配对 → 15:33:32 自动重连；重连后按键 `KILLED ClassIsland.Desktop:4668` 成功。
- 多击逻辑通过按钮端 `trigger_now` 测试钩子注入点击（走真实点击计数和 700 ms 窗口）；物理单键、双击/三击的硬件时序可由现场再次确认。

## 故障排查 / 恢复

### 接收端旧固件卡死、COM5 不响应（mpremote 报 `could not enter raw repl`）

如果接收端在运行中按了 BOOTSEL，或旧固件在半开连接上阻塞，可能出现"能枚举但无串口响应"。短时间拔插或只重刷 MicroPython UF2 **不会清除文件系统**，旧 `main.py` 会再次运行并阻塞。需在 BOOTSEL 下擦除 Flash 并重写：

```powershell
# 1. 管理员 PowerShell 先停止监听器（释放 COM5）
powershell -ExecutionPolicy Bypass -File .\pc\safety_control.ps1 disable

# 2. 让接收端进入 BOOTSEL（拔下 → 按住 BOOTSEL → 插回 → 出现 RP2350 磁盘后松手）
# 3. 运行恢复脚本（需 picotool 与 mpremote 在 PATH 中）
powershell -ExecutionPolicy Bypass -File .\pc\recover_receiver.ps1 -Port COM5
```

`recover_receiver.ps1` 会擦除接收端全部 Flash、刷入 `firmware/RPI_PICO2_W-v1.28.0.uf2`、写入新的 `receiver_main.py` 并尝试重启计划任务。**擦除会删除接收端上旧项目文件。**

### 其他

- `WAITING_RECEIVER_PORT`：接收端未插好 / COM 口号不对。检查 USB 与 `-Port`。
- `NO_FOREGROUND_EDGE_PROCESS`：当前只有后台 Edge，没有窗口；这是预期行为。
- `CLASSISLAND_START_FAILED exe_not_found=...`：计划任务里的 `-ClassIslandExe` 路径不对。
- 接收端心跳超时后约 10–40 秒按钮端自动重连（取决于 WiFi 重新关联速度）；期间按键可能被忽略，等待 `SAFETY_RX_WAITING` 后再按。
- 不要把按钮端插在电脑上当作"不接电脑"；独立供电后开机自动连接。

## 测试钩子（仅调试）

按钮端 `firmware/remote_main.py` 连上接收端后若发现 flash 中有 `trigger_now` 文件：

- 内容 `2` / `3`：注入 2/3 次模拟点击（走真实点击计数与 700 ms 窗口）；
- 内容 `EDGE_OFF` / `START_CLASSISLAND` / `KILL`：直接发送对应命令；
- 其他/空：发送一次 `KILL`。

正常使用不要创建此文件；仓库中不包含它。

## 安全与隐私

- 本仓库**不包含** API Key、ClassIsland 配置、课表、学生照片或运行日志；`docs/verification.log` 是去除了用户名路径的测试记录。
- 按钮端与接收端 WiFi 是本地 2.4 GHz 自建 AP，**不连接互联网**；建议修改默认 WiFi 密码。
- 监听器以最高权限运行，能结束 ClassIsland/前台 Edge 并启动 ClassIsland；请只把它放到你信任的电脑和 USB 设备上。
- 默认 `KILL` 仅结束 `ClassIsland*` 进程；`EDGE_OFF` 仅结束有可见窗口的 Edge 进程；不会碰 DSH、AIIsland 独立进程或其他应用。
- 请勿将真实学生照片/视频用于开发测试；本项目的模型测试使用公开合成图片。

## 许可与致谢

本项目使用 GPL-3.0；其中涉及的第三方组件与模型许可见仓库根 [ACKNOWLEDGEMENTS.md](../ACKNOWLEDGEMENTS.md)、[THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md) 与 `plugins/systemtools/Assets/FacialExpression/NOTICE.md`。MicroPython v1.28.0（MIT）来自 Raspberry Pi / MicroPython 官方 Pico 2 W 构建；`picotool` 属于 Raspberry Pi pico-sdk-tools（BSD-3-Clause）。感谢 Raspberry Pi、MicroPython、ClassIsland 社区以及所有上游作者。
