# 隐私与课堂安全 · Privacy & Security

本项目涉及**人脸、课堂画面、AI 云服务和强制结束桌面进程**，请在部署前读完本页。它不是法律意见；请同时遵守你所在学校制度与当地法律（如《个人信息保护法》《网络安全法》等）。

## 1. 本仓库不包含什么

以下内容**没有**进入仓库、发布包或文档：

- API Key / token / Cookie / 密码（`agent-settings.json` 不在仓库）；
- 个人 ClassIsland 配置（课表、考试、提醒、记忆、聊天记录）；
- 学生/教师照片、课堂截图、真实摄像头视频；
- 运行期日志、插件备份、个人日程任务（`schedules.json`）；
- 本机用户名绝对路径（仓库文档中的 Windows 路径使用 `C:\CLL` 示例；验证日志已去敏）。

> 说明：`releases/` 中的预编译 DLL 保留了 .NET 编译器的调试目录字符串，可能包含构建机的通用路径 `C:\Users\Administrator\Documents\...`（`Administrator` 为 Windows 内置管理员账户名，不是凭据）；PDB 已从发布包移除。源码、文档与日志不含该路径；如需完全去除，请按 [BUILD.md](BUILD.md) 从源码重建并自行验证。

> 注意：`pico-safety-button/docs/verification.log` 是测试记录，含本地 IP（`192.168.4.x`）、进程名/PID、Windows 片段与时间，但不含用户名、密钥、学生照片。如你所在环境认为这些也属敏感，可在 fork 中删除。

## 2. 会收集/发送哪些数据

| 功能 | 本地数据 | 是否发往线上 |
|---|---|---|
| `face_monitor_start` | 摄像头帧仅内存处理；新脸整帧 PNG 写到 `faceOutputFolder`；统计写 ClassIsland 日志 | **否**（不读取 API Key、不调用 AI） |
| `ai_judge` / `ai_judge_all` | 读取指定图片（整帧或你传入的其他图）；结果/依据写入 ClassIsland 日志 | **是**：图片与问题发送到你配置的 OpenAI 兼容 API（如 DeepSeek 视觉模型）；会产生费用 |
| 人脸特征去重（Dlib） | 128 维特征仅会话内存 | 否 |
| Pico 安全按钮 | 按键次数/命令经本地 AP TCP + USB 串口；电脑监听器写 `safety_listener.log` | 否（无互联网连接） |

- 线上模型服务的数据留存/训练策略取决于你使用的服务商与账户设置；不要把真实学生人脸发给未获许可/不可信的服务。
- 测试/开发时使用公开合成人脸图；真实课堂部署应事先告知并获得必要授权，尽量最小化图片范围、保留时间与访问权限。
- `faceOutputFolder` 中整帧 PNG 包含课堂画面；`ai_judge_all` 成功判断后会删除文件，但**磁盘/备份/日志可能仍有残留**；请设置合理权限并定期清理。

## 3. 权限与进程控制（安全按钮）

- 电脑监听器由计划任务以**最高权限、隐藏窗口**运行，读取接收端 USB 串口。
- 支持的精确命令：
  - `SAFETY_KILL` → 强制结束所有 `ClassIsland*` 进程（无提示，可能丢失未保存数据）；
  - `SAFETY_EDGE_OFF` → 强制结束 `MainWindowHandle != 0` 的 `msedge` / `MicrosoftEdge`（只前台窗口，不主动杀后台）；
  - `SAFETY_START_CLASSISLAND` → 启动配置的 ClassIsland（如未运行）。
- 保护措施：
  - 只匹配三类精确行；不执行任意命令、不接收文件/脚本；
  - 接收端只接受本地 AP + TCP 上的 `PING` / 三类命令；按钮端须在本地 WiFi 范围内；
  - 日志记录每次动作与残留验证；`-DryRun` 可先演练；
  - `safety_control.ps1 disable` / 拔接收端可立即停用；`Stop-ScheduledTask` 可阻止登录自启。
- 风险：
  - 任何能连接到 `PicoSafety-Rx` 热点（默认密码公开）并发送协议的人都能发命令；**部署前修改 WiFi 密码**，按钮端/接收端不要暴露给不受信任者。
  - 拿到接收端 USB 或按钮端的人也可以触发结束进程；请物理保管。
  - 监听器不会阻止 ClassIsland 自动重启（如果系统/用户配置了自动启动）；如需要持续禁用，请同时关闭其开机自启。
  - 监听器不区分按按钮的人；按钮端放在教师可控处。

## 4. API Key 与凭据

- 将 API Key 填在 **ClassIsland → AIIsland Agent 设置**中，保存在本机插件配置；本项目不自动上传 Key 到本仓库/GitHub。
- 不要在截图、日志、Issue、PR、模型提示词中暴露 Key。若怀疑泄露：立即到服务商控制台撤销并换新。
- 本仓库构建/发布流程不要求也不保存任何 API Key；`releases/` 中的包是干净构建。
- 供开发者参考：`agent-settings.json` 含 Key，已加入 `.gitignore`；任何 `data/`、`Config/`、`schedules.json` 请勿提交。

## 5. 模型与学生数据合规

- `plugins/systemtools/Assets/FacialExpression` 的模型为 **AGPL-3.0**；网络使用/再分发需履行 AGPL 的源码与许可义务（见 `THIRD_PARTY_NOTICES.md`）。
- 人脸/表情相关处理在课堂场景可能构成敏感个人信息处理；请评估必要性、告知与同意、最小化、存储期限、访问控制、删除机制，必要时做个人信息保护影响评估。
- AI 判断结果可能不准确/有偏差；不要作为纪律处分、成绩评价、学生画像或安全关键决策的唯一依据。需要时由教师人工复核。
- `ai_judge_all` 会删除已判断文件；不要把原始照片、作业素材放在 `faceOutputFolder`；只指向监控生成的专用目录。

## 6. 安全披露

见 [SECURITY.md](../SECURITY.md)。不要在公开 Issue 中粘贴 API Key、学生图片、带用户名的日志或可被利用的凭据。维护者会尽力修复本仓库修改部分的问题；上游 ClassIsland/AIIsland/SystemTools 自身的问题请同时反馈上游。

## 7. 发布前自检（维护者）

```powershell
# 示例（在仓库根目录）：
git grep -n -I -E "sk-[A-Za-z0-9]{16,}|github_pat_|ghp_[A-Za-z0-9]{20,}|C:\\\\Users\\\\[^\\\\]+"
# 检查 API key 配置文件是否未跟踪
git status --ignored
# 检查 releases 包内是否含 agent-settings.json / schedules.json / 图片 / 日志
```

- 已清理的个人路径：`C:\Users\<用户名>\...` → 文档用 `C:\CLL` 示例；`safety_listener.log` 去掉用户名路径。
- 本仓库不包含任何真实学生图像；验证文档中只有公开合成人脸图测试记录（未附图片）。
- 如果新增截图/演示视频：务必先遮挡姓名、头像、学号、聊天与密钥。
