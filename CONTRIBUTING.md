# 参与贡献 · Contributing

感谢愿意改进这套课堂 AI/自动化工具！这是一个以**学校实际部署**为出发点的个人项目；欢迎修复 bug、改进文档、适配新版本 ClassIsland/硬件，但请先读下面的约定。

## 上游优先

本仓库的三个主要部分都是上游的修改版：

| 模块 | 上游 | 上游问题/PR |
|---|---|---|
| AIIsland Agent | [qbw101/AIIsland](https://github.com/qbw101/AIIsland) | 通用 AI 助理/CASL 特性请优先上游 |
| SystemTools | [Programmer-MrWang/SystemTools](https://github.com/Programmer-MrWang/SystemTools) | 通用系统行动/组件请优先上游 |
| Pico 安全按钮 | 本项目原创 | 在本仓库提交 Issue/PR |
| 模型/识别方案 | [AND-Q/Facial-Expression-Recognition](https://github.com/AND-Q/Facial-Expression-Recognition) | 模型训练/许可问题找上游 |

## 提交 Issue 前

- 搜索已有 Issue；说明 ClassIsland、插件、Windows 版本与具体复现步骤。
- 附日志时**先去掉** API Key、学生照片、姓名、用户名路径等敏感信息。
- 安全按钮问题请说明：接收端/按钮端 COM 口、是否有 `SAFETY_RX_WAITING`、`safety_listener.log` 相关行（去敏后）、是否独立供电。
- 隐私/许可问题不要公开附密钥或真实学生图片。

## 开发约定

- **不要提交**：API Key、`agent-settings.json`、个人课表/配置、聊天记录、学生图片、运行日志、编译产物（`bin/`、`obj/`、`releases/` 中除非有意更新发布包）。
- 改动分层清晰：
  - Pico 固件 `pico-safety-button/firmware/` 与电脑监听器 `pico-safety-button/pc/` 的协议需要同步（`KILL` / `EDGE_OFF` / `START_CLASSISLAND` / `PING` / `PONG` / `OK`）；
  - AIIsland 的 CASL 内置函数应在 `src/Automation/CaslInterpreter.cs`、README、`skills/classisland-automation.md`、`prompts/system-prompt.md` 同步更新；
  - SystemTools 监控改动注意保持 `faceOutputFolder` 平铺整帧输出与 capture-only 约定，不要在监控服务里偷偷调用线上 AI。
- 保留上游 LICENSE、NOTICE 与版权声明；修改 AIIsland / SystemTools 时请在 [CHANGELOG.md](CHANGELOG.md) 记录。
- 按钮相关改动请测试：
  - 1/2/3 击与 700 ms 窗口；4 击忽略；
  - 后台-only Edge 不被双击结束；有窗口时只目标窗口进程；
  - 接收端连续多次命令不重启；按钮端断电后自动重连；
  - 键盘/鼠标/DSH 等其他进程不受影响。
- 构建/验证步骤见 [docs/BUILD.md](docs/BUILD.md)；实际测试记录见 `docs/VERIFICATION*.md` 与 `pico-safety-button/docs/VERIFICATION.md`。

## Pull Request 检查清单

- [ ] 改动范围明确，未夹带个人配置/密钥/图片/日志；
- [ ] 更新了对应 README/CHANGELOG（如行为变更）；
- [ ] 未移除上游署名/许可证；
- [ ] 已做无窗口测试（课堂时段禁止前台 UI 冒烟测试；遵守学校课表约束）；
- [ ] 对安全/删除类行为有明确边界与失败处理说明。

## 许可

提交 PR 即表示你同意以本仓库的 **GPL-3.0**（以及相关 AGPL-3.0 资产的相应条款）贡献你的修改，并确认你有权这样贡献。请勿提交来自未授权来源的代码、模型或图片。
