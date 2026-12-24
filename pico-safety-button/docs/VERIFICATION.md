# Pico 安全按钮验证记录

日期：2026-12-23 ～ 2026-12-24（Asia/Shanghai）。  
完整日志见 [`verification.log`](verification.log)（已把本机用户名路径清理为 `C:\CLL` / `<workspace>`；原始日志未入库）。

## 硬件 / 固件

- 两块 Raspberry Pi Pico 2 W（RP2350，CYW43439），MicroPython `v1.28.0`（`RPI_PICO2_W`，2026-04-06）。
- 接收端：插电脑 USB，USB 序列号 `ACA1C19C88A473BD`，使用 `firmware/receiver_main.py`。
- 按钮端：独立供电，USB 序列号 `87EF7AA8504783ED`，使用 `firmware/remote_main.py`。
- 接收端 AP：`PicoSafety-Rx` @ 2.4 GHz，IP `192.168.4.1`；TCP `5000`；按钮端 DHCP 得到 `192.168.4.16`。

## 测试结果

| 项目 | 结果 | 关键日志/证据 |
|---|---|---|
| WiFi AP + STA 连接 | 通过 | 接收端 `SAFETY_RX_READY` + `SAFETY_RX_ACCEPT ('192.168.4.16', ...)`；按钮端 `SAFETY_REMOTE_WIFI` / `SAFETY_REMOTE_CONNECTED` |
| 单击结束 ClassIsland | 通过 | `KILLED ClassIsland.Desktop:8968` → `KILL_VERIFIED_NONE`；以后多轮 `KILLED ...` 均验证无残留 |
| 接收一次后继续等待 | 通过 | 同一 TCP 连接连续两次 `KILL`；每次 `SAFETY_KILL` → `SAFETY_RX_WAITING`；期间没有 `SAFETY_RX_CLOSED` / `PORT_OPEN` / `SAFETY_RX_READY` |
| 接收端不关机/不重启 | 通过 | 连续接收、接收端 COM5 保持；LED 闪 3 下后恢复常亮 |
| 按钮端断电自动重连 | 通过 | 15:32:45.723 `SAFETY_RX_HEARTBEAT_TIMEOUT no_signal_ms=6000` → 15:32:46.441 `SAFETY_RX_PAIRING` → 15:33:32.591 `SAFETY_RX_ACCEPT` → `SAFETY_RX_WAITING` |
| 静默心跳超时 | 通过 | 静默 TCP 客户端：15:31:40.036 accept → 15:31:46.042 timeout（6 s）→ closed → 15:31:46.762 `SAFETY_RX_PAIRING after_heartbeat_timeout` |
| 双击只关前台 Edge | 通过 | 后台-only：`NO_FOREGROUND_EDGE_PROCESS`（后台进程保留）；打开 Edge 窗口后：`EDGE_FOREGROUND_KILLED msedge:9856[about:blank - ...]` → `EDGE_FOREGROUND_VERIFIED_NONE`；ClassIsland 保持运行 |
| 三击启动 ClassIsland | 通过 | `CLASSISLAND_START_REQUESTED ...` → `CLASSISLAND_STARTED ClassIsland.Desktop:2308`；已运行时记录 `CLASSISLAND_ALREADY_RUNNING` |
| 多击计数/700 ms 窗口 | 通过 | `trigger_now=2/3` 注入模拟点击（真实计数与窗口）：`SAFETY_REMOTE_CLICKS 2 -> EDGE_OFF` / `3 -> START_CLASSISLAND`；4 次以上忽略 |
| 单键物理按压 | 通过（用户实际按键） | 2026-12-23 12:10:55 用户短按：`KILLED ClassIsland.Desktop:8968` → `KILL_VERIFIED_NONE`；2026-12-24 又多次物理按键成功 |
| 计划任务/最高权限 | 通过 | 任务 `PicoSafetyButtonListener` 运行；监听器 PID 由任务启动，实际结束 ClassIsland / 启动 ClassIsland 成功 |
| 接收端 BOOTSEL 擦除恢复 | 通过 | 早期旧固件阻塞导致 COM5 无法进 REPL；BOOTSEL 擦除 Flash 后重刷 MicroPython 与 `receiver_main.py`，恢复正常（2026-12-23 15:30；2026-12-24 再次验证） |

## 说明 / 限制

- 多击计数通过按钮端 `trigger_now` 注入点击（复用真实 `press_count` + 700 ms 窗口）验证；物理双击/三击的最终手感与间隔由用户现场确认。单键物理按压已验证。
- 关闭有可见窗口的 Edge 浏览器进程后，同实例的 `msedge` 子进程/后台进程可能随 Edge 自身退出；监听器的目标集合仅包含 `MainWindowHandle != 0` 的窗口进程。纯后台（无窗口）时不会结束它们。
- 心跳超时 → 按钮端自动重连通常需要数秒到数十秒（30–40 s 的个例见日志，取决于 WiFi 重关联速度）；期间按键可能被忽略。
- 本项目在 Windows 10 LTSC 2021、ClassIsland 2.1.0.1、SystemTools 2.5.1.0、AIIsland Agent 1.23.0.0 环境验证；其他系统/版本需自行适配。
- 测试未使用真实学生照片；AI 判断相关测试见根目录 `docs/VERIFICATION-face-monitor.md`。

## 测试钩子清理

- 按钮端 flash 中 `trigger_now` 测试文件已删除。
- 测试用的临时文件夹、定时任务均清理；ClassIsland 已重新启动。
