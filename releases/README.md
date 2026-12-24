# Releases

本目录保存可直接使用的构建产物；源码在 `plugins/` 与 `pico-safety-button/`。

| 文件 | 说明 |
|---|---|
| `CLL-AI-Advanced-plugins-2.5.1.0-1.23.0.0.zip` | **ClassIsland 插件完整包**：`systemtools/`（SystemTools 2.5.1.0 定制分支）+ `aiisland/AIIsland.Agent/`（AIIsland Agent 1.23.0.0 定制分支）+ `cache/`（ONNX Runtime 1.20.1 等本地推理运行时）+ `INSTALL.md` / `VERIFICATION.md` / CASL 示例。不含 API Key、个人配置、日志、学生图像。 |
| `PicoSafetyButton.zip` | **Pico 安全按钮项目包**：两块 Pico 的 MicroPython 固件（含 `RPI_PICO2_W-v1.28.0.uf2`）、电脑端监听器/控制/安装/恢复脚本、README 与验证记录。 |
| `SHA256SUMS.txt` | 上述发布包的 SHA-256 校验值。 |

## 安装插件（简明）

1. 安装 **ClassIsland 2.1.0.1**，退出 ClassIsland；备份 `数据目录\Plugins\SystemTools` 与 `AIIsland.Agent`。
2. 解压 `CLL-AI-Advanced-plugins-2.5.1.0-1.23.0.0.zip`：
   - `systemtools\` → `数据目录\Plugins\SystemTools\`
   - `aiisland\AIIsland.Agent\` → `数据目录\Plugins\AIIsland.Agent\`
   - `cache\` → 合并到 `数据目录\Cache\SystemTools\`
3. 启动 ClassIsland，在 AIIsland 设置中填入**你自己**的 API Key；打开所需自动化/CASL 总开关。
4. 详见包内 `INSTALL.md`、根目录 [`docs/INSTALL-face-monitor.md`](../docs/INSTALL-face-monitor.md) 与 [`docs/BUILD.md`](../docs/BUILD.md)。

> 完整包中的 `cache/` 与 `systemtools/Assets/FacialExpression` 模型为 AGPL-3.0 上游资产；再分发请遵守 AGPL-3.0（见根 `THIRD_PARTY_NOTICES.md`）。
> 发布包中已移除 PDB；预编译 DLL 仍可能含编译机调试路径字符串（不含密钥/个人数据）。

## Pico 包

解压后把 `firmware\receiver_main.py` / `remote_main.py` 写入两块 Pico，`pc\` 脚本复制到电脑固定目录，使用 `pc\install_listener_task.ps1` 注册计划任务。详细步骤见根 [`pico-safety-button/README.md`](../pico-safety-button/README.md)。

## 校验

```powershell
Get-FileHash .\CLL-AI-Advanced-plugins-2.5.1.0-1.23.0.0.zip, .\PicoSafetyButton.zip -Algorithm SHA256
Get-Content .\SHA256SUMS.txt
```
