# 构建、测试与发布 · Build Guide

本仓库包含两个 .NET 插件源码与一个 MicroPython/PC 脚本项目。**普通使用者不需要构建**，直接使用 `releases/` 中的包即可；本页面向二次开发与复现构建。

## 1. 环境

| 组件 | 需要 |
|---|---|
| 操作系统 | Windows 10/11 x64（SystemTools 目标 `net8.0-windows10.0.17763.0`） |
| .NET | **.NET 8 SDK**（构建）+ 运行时（ClassIsland 自带/系统安装） |
| ClassIsland | **2.1.0.1**（编译 AIIsland 时引用其安装目录中的 DLL） |
| PowerShell | Windows PowerShell 5.1 或 PowerShell 7（脚本） |
| Pico 工具 | `mpremote`（`pip install mpremote`）、`picotool`（[pico-sdk-tools](https://github.com/raspberrypi/pico-sdk-tools/releases)）、可选 `pyserial` |
| 其他 | Git；可选 Playwright/Selenium 仅用于开发期自动测试，不是运行时依赖 |

> 构建时 NuGet 会还原 `SystemTools.csproj` 中声明的包。若校园网络访问 NuGet 较慢，请配置自己的 NuGet 源/代理。仓库**不包含** SDK、ClassIsland 本体或 NuGet 缓存。

## 2. 构建 SystemTools 2.5.1.0

```powershell
cd plugins\systemtools
dotnet restore .\SystemTools.csproj
dotnet build .\SystemTools.csproj -c Release
```

产物在 `plugins\systemtools\bin\Release\net8.0-windows10.0.17763.0\`。安装时把以下运行所需内容复制到 `ClassIsland数据目录\Plugins\SystemTools\`：

- `SystemTools.dll`、`SystemTools.deps.json`、`manifest.yml`、`version.json`、`README*.md`、`icon.png` 等清单/资源；
- `Assets\FacialExpression\`（模型与 NOTICE）；
- 以及输出目录里系统工具原本需要的其他 DLL/依赖（不要只复制 SystemTools.dll）。

- 模型来自 `Assets/FacialExpression`（AGPL-3.0）；本地 ONNX Runtime 运行时/依赖来自 NuGet 与 `data\Cache\SystemTools`（参考 `releases` 包中 `cache/`）。
- 本项目修改的文件：`Services/FaceExpressionMonitorService.cs`、`Services/RawCameraStream.cs`、`Settings/FaceExpressionMonitorSettings.cs`、`Controls/FaceExpressionMonitorSettingsControl.cs`、`Actions/FaceExpressionMonitorStartAction.cs`、`Actions/FaceExpressionMonitorStopAction.cs`、`Plugin.cs`、`README.md` 等；人脸推理与原有功能来自上游。

## 3. 构建 AIIsland Agent 1.23.0.0

```powershell
cd plugins\aiisland-agent
.\build.ps1 -Configuration Release `
  -ClassIslandDir "C:\Program Files\ClassIsland\app-2.1.0.1-0" `
  -DistDir "C:\temp\aiisland-dist"
```

- `ClassIslandDir` 指向 **ClassIsland 2.1.0.1 安装目录**（内有 `ClassIsland.dll`、`ClassIsland.Core.dll`、`Avalonia.dll` 等）。本仓库不附带这些 DLL。
- 如果 ClassIsland 安装在 `C:\CLL\app-2.1.0.1-0` 等自定义目录，请相应替换。
- `build.ps1` 会自动定位/编译并打包到 `-DistDir\AIIsland.Agent\`；也可用 `dotnet build` 后手动按清单复制。
- 修改的主要文件：`src\Automation\AiJudgeService.cs`、`src\Automation\CaslInterpreter.cs`、`skills\classisland-automation.md`、`prompts\system-prompt.md`、`README.md`。
- 原 AIIsland 的 AI 工具、记忆与设置依赖用户自己的 OpenAI 兼容 API；本仓库不含 Key，也不含测试凭据。

### 安装到 ClassIsland

1. 退出 ClassIsland；
2. 备份并替换 `数据目录\Plugins\AIIsland.Agent\` 为构建输出/发布包中的 `AIIsland.Agent\`；
3. SystemTools 同理替换 `数据目录\Plugins\SystemTools\`；
4. `cache\`（ONNX Runtime + 原生库）合并到 `数据目录\Cache\SystemTools\`；
5. 启动 ClassIsland；在插件设置中填 API Key；打开 AIIsland CASL 总开关（事件触发器还需自动化总开关）。

> 完整安装包 `releases/CLL-AI-Advanced-plugins-2.5.1.0-1.23.0.0.zip` 的 `systemtools/` 与 `aiisland/AIIsland.Agent/` 已经是可直接复制的目录结构，`cache/` 也在包中。

## 4. Pico 安全按钮构建/刷写/测试

固件为 MicroPython 脚本，无需编译。

```powershell
# 1) 两块 Pico 2 W 首次刷 MicroPython（按 BOOTSEL 进 RP2350 盘）
#    把 firmware/RPI_PICO2_W-v1.28.0.uf2 复制到 RP2350 盘，等自动重启

# 2) 写入程序（端口按设备管理器调整；接收端通常 COM5，按钮端 COM4）
mpremote connect COM5 fs cp .\pico-safety-button\firmware\receiver_main.py :main.py
mpremote connect COM5 reset
mpremote connect COM4 fs cp .\pico-safety-button\firmware\remote_main.py :main.py
mpremote connect COM4 reset
```

**刷接收端前请先停监听器**（`safety_control.ps1 disable`），否则 COM5 被占用；写完后 `enable`。

本地/硬件验证建议：

1. 启动监听器 `-DryRun`，检查接收端 `SAFETY_RX_READY` → `SAFETY_RX_LISTENING` → `SAFETY_RX_ACCEPT` → `SAFETY_RX_WAITING`。
2. 测试 `trigger_now`（见 `pico-safety-button/README.md`）内容 `2`/`3` 注入点击；测试 `EDGE_OFF` 时先只开后台 Edge（应 `NO_FOREGROUND_EDGE_PROCESS`），再打开一个 Edge 窗口（应 `EDGE_FOREGROUND_KILLED` 且 `EDGE_FOREGROUND_VERIFIED_NONE`）。
3. 真实测试 1/2/3 击；按后等约 0.7 秒。
4. 仿真/实际拔掉按钮端电源 8–10 秒再上电：接收端应 `SAFETY_RX_HEARTBEAT_TIMEOUT` → `SAFETY_RX_PAIRING` → 按钮端重连 `SAFETY_RX_ACCEPT`。
5. 接收端异常不响应时，按 `pc/recover_receiver.ps1` 在 BOOTSEL 下擦除 Flash 重刷。

**课堂安全**：按仓库内 `AGENTS.md` 约定（作者工作区）：上课时间不要做会弹出前台窗口的 UI 冒烟测试；用 `-DryRun`、日志、无窗口验证；真实 Edge 窗口/ClassIsland 启动测试请安排课间或不影响课堂时进行。

## 5. 测试与验证记录

- `pico-safety-button/docs/VERIFICATION.md`、`pico-safety-button/docs/verification.log`：按钮项目实测（单击/双击/三击、后台/前台 Edge、连续接收、心跳超时、断电重连、计划任务）。
- `docs/VERIFICATION-face-monitor.md`：SystemTools + AIIsland 人脸监控/批量 AI 判断安装后的真实 CASL 验证。
- `docs/VERIFICATION-face-monitor.md` 中的测试使用公开合成人脸图；没有把真实学生人脸发给 AI。

## 6. 生成发布包（维护者）

1. 更新版本/CHANGELOG；确认编译输出无 PDB/本机路径（或按上游发布规则保留所需文件）。
2. 打包插件：

```powershell
# 示例：构建产物 + cache + 文档 → zip
Compress-Archive -Path .\dist\bundle\* -DestinationPath .\releases\CLL-AI-Advanced-plugins-2.5.1.0-1.23.0.0.zip
```

3. 打包 Pico 项目（只打干净文件，**不要**包含 `safety_listener.log` 中的本机路径、`trigger_now`、临时测试图片）：

```powershell
Compress-Archive -Path .\pico-safety-button\* -DestinationPath .\releases\PicoSafetyButton.zip
```

4. 发布前执行 [SECURITY.md](../SECURITY.md) 的隐私检查；确保没有 API Key、个人配置、学生图片、运行时日志。

## 7. 常见构建问题

| 问题 | 处理 |
|---|---|
| 找不到 `ClassIsland.Core.dll` / `Avalonia.dll` | `-ClassIslandDir` 必须指向实际 ClassIsland 2.1.0.1 目录；确认版本匹配 |
| SystemTools `net8.0-windows...` 无法在非 Windows 构建 | 使用 Windows x64 + .NET 8 SDK |
| NuGet 还原超时 | 配代理/NuGet 源；不要将 `obj/`/`bin/` 提交 |
| `mpremote` 报 `could not enter raw repl` | 可能旧固件阻塞在 socket 上；按 `recover_receiver.ps1` 进 BOOTSEL 擦除重刷（仅重插/重刷 UF2 不清 `main.py`） |
| 监听器 `PORT_OPEN` 后无 `READY` | 接收端未启动/AP 失败；检查 COM 口、重新复位、看 USB；必要时恢复脚本 |
| 按钮无反应 | 确认独立供电、`SAFETY_RX_WAITING` 存在、按后等待 0.7s；查看 `safety_listener.log` 是否有 `SAFETY_KILL`/`EDGE_OFF`/`START_CLASSISLAND` |
