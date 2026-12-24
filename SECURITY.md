# 安全策略 · Security Policy

## 报告安全问题

请**不要**在公开 Issue 中粘贴以下内容：

- API Key、访问令牌、Cookie、密码；
- 真实学生/课堂照片、视频、姓名、学号、成绩等个人数据；
- 含个人信息或 API Key 的日志/配置文件。

如果发现以下问题，请通过 GitHub 仓库的 **Security → Report a vulnerability** 私下联系维护者，或先通过 Issue 只说明问题类别（不要附敏感数据）：

- 安全按钮监听器权限提升 / 任意进程结束风险；
- `ai_judge_all` 删除范围异常（可能删除无关文件）；
- 面板/插件泄露 API Key 或本地数据；
- 模型/许可证合规问题。

## 支持范围

本项目是**个人/学校部署修改版**，不是 ClassIsland、AIIsland 或 SystemTools 官方项目。仅本仓库新增/修改的代码（Pico 按钮、`ai_judge_all`、`face_monitor_*`、监控服务）由维护者尽力支持；上游插件本身的问题请同时反馈给对应上游项目。

## 使用者安全责任

1. **Pico 按钮具有高权限操作**：监听器以最高权限运行，可以结束 ClassIsland、关闭前台 Edge、启动 ClassIsland。请仅安装在受信任的讲台电脑上；不要让不受信任的人访问接收端 USB 或 WiFi。
2. **WiFi 默认密码** `PicoSafety2026` 是公开示例。部署前请同时修改 `receiver_main.py` 与 `remote_main.py` 的 `SSID` / `KEY`，重新写入两块 Pico 并复位。
3. **按钮端与接收端物理安全**：把按钮端放在教师可控制的位置；不要把接收端插在无人看管的公共 USB 上。
4. **`ai_judge_all` 会删除已成功判断的图片**：只指向专用输出目录；不要指向含原始照片/作业素材的文件夹。程序拒绝磁盘根目录，但普通目录仍按设计清理，请自担风险。
5. **API Key**：只保存在 ClassIsland 的本地插件配置中，不要提交到 git，不要截图分享；定期轮换。模型调用会产生费用。
6. **学生隐私**：摄像头画面、人脸特征与发给 AI 的图片可能属于个人敏感信息。请确认学校/家长/学生授权，遵守《个人信息保护法》等适用法规；不要在未授权场景测试真实学生人脸；测试请用公开合成图片或书面同意的志愿者。
7. **模型许可**：`Assets/FacialExpression` 为 AGPL-3.0；包含模型的再分发/网络使用需履行 AGPL 义务，见 `THIRD_PARTY_NOTICES.md`。
8. **按钮故障**：心跳超时/重连需要数秒到数十秒；若按钮失灵，立即通过 `safety_control.ps1 disable` 停用监听器，或直接拔掉接收端 Pico。

## 隐私化发布检查（维护者）

发布前请确认：

- `git status` 不包含 `agent-settings.json`、`schedules.json`、`data/`、`Logs/`、`PluginBackup/`、`Temp/`；
- 不包含真实学生照片、课堂截图、个人聊天/记忆；
- 文本中不含 API Key、token、Cookie、用户名绝对路径（`C:\Users\<name>`）或内网账号；
- `pico-safety-button/docs/verification.log` 仅含去敏测试日志；
- 发布包 zip 解压后再扫描一次（二进制/文档都可能带路径）。

## 已知非安全问题

- **按钮端/接收端偶发 WiFi 重连慢**：由 2.4 GHz 信号、AP 重启与 MicroPython 重关联时间决定，不能保证瞬时恢复；请等待 `SAFETY_RX_WAITING`。
- **双击结束前台 Edge 时，子进程随 Edge 自行退出**：监听器只选择有窗口的进程；纯后台 Edge 不会被结束。
- **AIIsland AI 判断可能出错**：严格 yes/no 解析不代表事实正确；不要将其作为安全/成绩/纪律唯一依据。
