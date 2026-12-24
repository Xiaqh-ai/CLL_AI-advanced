<div align="center">

<img src="https://github.com/user-attachments/assets/d81127fb-1b17-412f-90ac-a3b008c11a5c" alt="SystemTools Logo" height="100">

# SystemTools

[![GitHub](https://img.shields.io/badge/GitHub-%23121011.svg?logo=github&logoColor=white)](https://github.com/Programmer-MrWang/SystemTools)
[![Gitee](https://img.shields.io/badge/Gitee-FC6D26?logo=gitee&logoColor=fff)](https://gitee.com/Programmer_Wang/SystemTools)

![GitHub Forks](https://img.shields.io/github/forks/Programmer-MrWang/SystemTools)
![GitHub Watchers](https://img.shields.io/github/watchers/Programmer-MrWang/SystemTools)
![GitHub Repo Stars](https://img.shields.io/github/stars/Programmer-MrWang/SystemTools)

**为 ClassIsland 提供多彩而丰富的更多 组件/行动/规则集/触发器/实用工具！**

![另类](https://repobeats.axiom.co/api/embed/d7ed2cf283c8ab3457f5a01ec214c458d0e34190.svg)

![GitHub License](https://img.shields.io/github/license/Programmer-MrWang/SystemTools)
![GitHub top language](https://img.shields.io/github/languages/top/Programmer-MrWang/SystemTools)
![GitHub Downloads (all assets, all releases)](https://img.shields.io/github/downloads/Programmer-MrWang/SystemTools/total)

![GitHub Release Date](https://img.shields.io/github/release-date-pre/Programmer-MrWang/SystemTools)
![GitHub Release](https://img.shields.io/github/v/release/Programmer-MrWang/SystemTools?include_prereleases)
![GitHub Repo Size](https://img.shields.io/github/repo-size/Programmer-MrWang/SystemTools)
[![Visitors](https://api.visitorbadge.io/api/visitors?path=https%3A%2F%2Fgithub.com%2FProgrammer-MrWang%2FSystemTools&countColor=%23263759&style=flat)](https://visitorbadge.io/status?path=https%3A%2F%2Fgithub.com%2FProgrammer-MrWang%2FSystemTools)
![GitHub Commit Activity](https://img.shields.io/github/commit-activity/t/Programmer-MrWang/SystemTools)
![GitHub Commits Since Latest Release](https://img.shields.io/github/commits-since/Programmer-MrWang/SystemTools/latest)
![GitHub Created At](https://img.shields.io/github/created-at/Programmer-MrWang/SystemTools)


</div>

- 本仓库已开启 Discussions 板块！欢迎您在其中提出疑问、展示您的使用、提出功能请求！

> [!WARNING]
> - 此插件目前仅适用于Windows平台。

> [!NOTE]
> - 由于开发者手头并没有更多的不同 Windows 版本供测试，部分功能在某些 Windows 版本可能上无法正常工作。如遇此情形请提交 issue 反馈，并注明日志和诊断信息。

> [!WARNING]
> **由 v2.4.2.0 及以下版本升级到 v2.5.0.0 版本，且启用和下载了需要安装依赖的功能及其模型的，需要重新下载和启用功能。**
> **其中注册了”人脸识别验证器“的，将在安装新版本插件后自动删除原注册的人脸数据，并自动取消该验证功能，需要您重新配置。**
>
> 未来升级时不再会有该问题。给您带来的不便，敬请谅解。

> [!IMPORTANT]
>
>  - 行动 **[禁用鼠标]、[启用鼠标]** 需在 *[ SystemTools 设置 > 主设置 ]* 中启用 **[实验性功能]** 才能使用
>
>  - 行动 **[摄像头抓拍]** 需在 *[ SystemTools 设置 > 主设置 ]* 中点击下载依赖并启用 **[启用需要添加依赖的功能]** 才能使用
>
>  - 行动 **[摄像头抓拍]** 打开摄像头后会等待自动对焦：默认约每秒采样 1 帧、共 4 帧（约 4 秒），再从这些帧中自动选择最清晰的一帧保存；可在行动设置中调整采样帧数（1–10）。等待期间摄像头指示灯会亮起。

## 目前实现的功能

<details  open>
<summary>设置页面：</summary>

- SystemTools 设置
    - 主设置
        - 实验性功能（启用后可使用“实验性功能”行动组中的行动）
        - 启用需要添加依赖的功能（启用后可使用需要添加依赖的行动，如“摄像头抓拍”）
    - 悬浮窗设置
        - 自定义悬浮窗按钮布局（支持设置悬浮窗按钮的显示/隐藏和顺序）
        - 设置悬浮窗层级（支持设置悬浮窗在所有窗口上方、仅在桌面上方、仅在其他窗口下方）
        - 自定义悬浮窗外观（支持自定义悬浮窗背景颜色、按钮颜色、文字颜色、透明度等）
    - 关于
        - 帮助（还没写完）
        - 插件介绍（点击查看插件介绍）
        - 更新日志（点击查看最近一次更新日志）
</details>

<details  open>
<summary>组件：</summary>

- 网络延迟检测（检测连接到指定网址的延迟）
- 音乐软件歌词显示（目前已适配网易云音乐/QQ音乐/酷狗音乐/汽水音乐/Lyricify Lite，支持设置歌词缩放和刷新率，部分提供桌面歌词强制置底功能 *实验性* ）
- 显示剪切板内容（实现在ClassIsland主界面实时显示您的剪切板内容）
- 本地一言（实现读取 txt 文本文件内容并轮播显示在组件中）
- 下节课是（实现在组件中显示下节课程及其时间、任教老师）
- 更好的轮播容器（支持自定义每个组件显示时长；提供更多的轮播动画选择；支持显示对应组件显示剩余时间进度条）
</details>

<details  open>
<summary>触发器：</summary>

- 从悬浮窗触发

  > 支持设置悬浮窗触发器，可根据需要自定义触发器图标和文字显示；
  >
  > 当“启用恢复”时支持再次点击按钮恢复、当按钮状态为“恢复”时支持右键按钮即刻退出恢复状态且不触发恢复；
  >
  > 支持在设置页面中深度自定义悬浮窗外观、设定悬浮窗层级、编辑悬浮窗按钮布局；
  >
  > 提供[行动] **显示悬浮窗** 支持通过行动调整悬浮窗显隐
- USB设备插入时（支持检查是否是U盘设备）
- 按下自定义热键时（可自定义热键组合，支持 *[Ctrl/Alt/Shift/Win+按键]* 或除功能键外 *[任何单独按键]*
  ，可在多个自动化中使用相同的热键触发器，触发时会执行所有包含相应热键触发器的自动化）
- 行动进行时（与“触发指定触发器”行动联动使用）
- 长时间未操作电脑时（支持在指定时长内未操作电脑时触发，在“启用恢复“后当再次操作电脑时可自动恢复）
</details>

<details  open>
<summary>规则集：</summary>

- 程序正在运行（支持判定指定进程是否正在运行）
- 正在使用某课程表
- 正在使用某时间表
- 是否在某时间段
- 正在播放媒体音乐

</details>

<details  open>
<summary>行动：</summary>

- 触发指定触发器（与”行动进行时“触发器联动使用） **（该行动在ClassIsland全局中只能使用一次）**

**模拟操作…**

- 常用模拟键
    - 按下 Alt+F4
    - 按下 Alt+Tab
    - 按下 Enter 键
    - 按下 Esc 键
    - 按下 F11 键
- 键入内容
- 模拟鼠标（左键/右键/拖动/滚轮）（支持运行期间禁用鼠标输入）
- 模拟键盘
- 窗口操作（最大化/最小化/向下还原/关闭窗口）

**显示设置…**

- 复制屏幕
- 扩展屏幕
- 仅电脑屏幕
- 仅第二屏幕
- 黑屏html
- 显示桌面
- 调整屏幕亮度

**电源选项…**

- 计时关机
- 取消关机计划
- 锁定屏幕
- 立即关机
- 立即重启
- 睡眠
- 高级计时关机（提供更直观、智能的计时关机独立显示UI，可操作延迟关机、取消关机、已阅并在屏幕显示悬浮窗提示关机倒计时）

  > 外观设计灵感来源：[GitHub项目”waity“](https://github.com/Xwei1645/waity)

**文件操作…**（支持文件/文件夹）

- 复制
- 移动
- 删除

**系统个性化…**

- 切换壁纸
- 切换主题色

**实用工具…**

- 退出进程
- 屏幕截图
- 拉起自定义Windows通知
- 禁用硬件设备
- 启用硬件设备

**媒体工具…**

- 后台播放音频
- 设置系统音量
- 摄像头抓拍
- 多脸表情识别（见下方「多脸表情识别」）

**ClassIsland…**

- 清除全部提醒（和ClassIsland托盘菜单中”清除全部提醒“功能相同）
- 重启应用为管理员身份
- 加载临时课表（支持恢复）
- 打开应用设置
- 打开档案编辑
- 打开换课窗口
- 开关自动化（支持恢复）

**其他工具…**

- 沉浸式时钟

**悬浮窗设置…**

- 显示悬浮窗（支持恢复）

**实验性功能…**

- 禁用鼠标
- 启用鼠标
</details>

## 多脸表情识别与逐脸 AI 识别（单次行动）

行动 **「多脸表情识别（单次）」**（`SystemTools.FaceExpressionCapture`）是一次性抓拍识别，集成了
[AND-Q/Facial-Expression-Recognition](https://github.com/AND-Q/Facial-Expression-Recognition) 的
YOLOv11 人脸检测模型与表情分类模型（已转为 ONNX，模型随插件放在 `Assets\FacialExpression\`）。

> 如果你要的是“CASL 触发后在后台持续低帧率看摄像头、发现有人才让线上大模型按 CASL 写的提示词判断、同一张脸只分析一次”，请直接用下方的 **后台低帧率人脸监控**。

每次执行会：

1. 调用摄像头抓拍（先约每秒采样 1 帧等待自动对焦，默认 4 帧，再选最清晰的一帧），或直接分析 `imagePath` 指定的本地图片；
2. 检测画面中的**多张人脸**，按上游做法把每个检测框向外扩展 20%，逐张裁剪为 `face-01.png`、`face-02.png`…；
3. 对每张人脸运行本地表情模型（愤怒/厌恶/高兴/中性/悲伤/惊讶），输出标注图 `annotated.png`；
4. 把**每一张单独裁剪的人脸分别发送给 AI**（使用 AIIsland Agent 已配置的 OpenAI 兼容视觉模型；每张人脸一次请求），保存为 `face-01.ai.txt`…；
5. 在 `result.json` 中记录人脸框、裁剪路径、本地表情与置信度、AI 回复/错误，并把结果目录写入日志。

结果保存在 `saveFolder\yyyy-MM-dd-HH-mm-ss\`，每张人脸独立裁剪、独立识别、独立保存。

### CASL 定时调用示例

CASL 脚本本身只写 `action(...)`；定时时间由 AIIsland 的 `casl_create_task` 的 `when` 参数（或 ClassIsland 的 cron/触发器）决定。脚本示例：

```javascript
await action("SystemTools.FaceExpressionCapture", {
  deviceName: "F2 CAM",
  saveFolder: "C:\\AIIsland-Shots\\Faces",
  autoFocusFrames: 4,
  faceConfidence: 0.5,
  maxFaces: 12,
  enableAiRecognition: true,
  aiPrompt: "请用中文简洁识别这张人脸的表情，并简要说明依据（不超过 150 字）。"
});
```

用 AIIsland 的 `casl_create_task` 创建每天定时任务时，把上面的脚本原文作为 `source`：

```json
{
  "name": "多脸表情识别",
  "when": "daily 07:30",
  "source": "await action(\"SystemTools.FaceExpressionCapture\", { deviceName: \"F2 CAM\", saveFolder: \"C:\\\\AIIsland-Shots\\\\Faces\", faceConfidence: 0.5, maxFaces: 12, enableAiRecognition: true });"
}
```

`when` 支持 `once` / `daily` / `weekdays` / `weekly`；也可以用 `cron` 或 `trigger_id`，或直接调用 `casl_run` 立即试运行。需要先启用 SystemTools 的「启用需要添加依赖的功能」（FFmpeg）以及 AIIsland 的 CASL 总开关。

字段说明（均为可选，未填时使用默认值）：

| 字段 | 默认 | 说明 |
|---|---|---|
| `deviceName` | 空 | 摄像头设备名（如 `F2 CAM`）；与「摄像头抓拍」一致 |
| `saveFolder` | 空（必填） | 结果根目录；每次运行在其下新建时间戳子目录 |
| `imagePath` | 空 | 填写本地图片路径时跳过摄像头，直接分析该图片（便于测试/CASL 处理已有图片） |
| `autoFocusFrames` | 4 | 自动对焦采样帧数 1–10（约等于等待秒数） |
| `faceConfidence` | 0.5 | 人脸检测置信度阈值 0.01–0.99。课堂远景小脸建议 0.4–0.6；近景可调高 |
| `maxFaces` | 12 | 一次最多分析的人脸数 1–20；每多一张脸就多一次本地推理和 AI 请求 |
| `enableAiRecognition` | true | 是否把每张人脸单独发送给 AI；关闭后只运行本地表情模型 |
| `aiPrompt` | 内置提示词 | 每次 AI 请求使用的问题；会附带“第 i/总 张单独人脸”的上下文 |
| `aiSettingsPath` | 空 | 留空自动读取同机 AIIsland Agent 的 `Config\Plugins\AIIsland.Agent\agent-settings.json`；也可指定自己的 AIIsland 配置路径 |

### 运行依赖与隐私

- **本地模型**：`yolov11n-face.onnx`、`fer2013_plus_best.onnx` 随插件放在 `Assets\FacialExpression\`；不需要安装 Python / PyTorch。
- **课堂场景调参**：上游示例用 640×640 输入、置信度 0.8，适合近距离单人自拍；本插件把检测模型导出为 960×960，并把默认置信度设为 0.5，以检出 640×480 教室抓拍里的多张远景小脸（实测上游 640 模型 + 0.8 在该教室画面检出 0 张；960 输入 + 0.5 检出 10–12 张）。若你的机位更远/脸更小，可把 `faceConfidence` 降到 0.4 或 0.35（误检也会增多）；若误检偏多，可升到 0.6–0.7。可先用 `imagePath` 指定一张抓拍图试跑再调。
- **ONNX Runtime**：需要 `Cache\SystemTools\Microsoft.ML.OnnxRuntime.dll`，以及 `Cache\SystemTools\runtimes\win-x64\native\onnxruntime.dll`（1.20.1，随本次安装部署）。Windows 自带的 `System32\onnxruntime.dll` 与 ONNX Runtime API 不兼容，插件代码会强制加载 Cache 中的正确版本。
- **AI**：直接读取 AIIsland Agent 的 API 配置（接口地址、Key、模型/视觉模型），**不复制、不记录 API Key**；每张人脸单独发起一次视觉模型请求，会产生额外 API 费用（默认最多 12 张即最多 12 次请求，建议按需调低 `maxFaces`）。若 AIIsland 未配置或不想调用 AI，把 `enableAiRecognition` 设为 `false`。
- **代理/网络**：AI 请求使用 .NET 默认的 HttpClient 代理设置。如果日志出现“由于目标计算机积极拒绝，无法连接 (127.0.0.1:xxxx)”，通常是 ClassIsland 进程继承了已失效的 `HTTP_PROXY`/`HTTPS_PROXY`，或系统代理没有运行。请从正常桌面快捷方式（干净环境）重启 ClassIsland，或先让代理可用；重试后 AI 可正常工作。
- 人脸裁剪图会发送到你自己配置的 AI 服务商；裁剪图、标注图和 AI 文本只保存在 `saveFolder` 本地。请根据学校/班级的隐私要求决定是否开启 AI、结果保留多久以及保存目录权限。
- 上游模型/代码为 **AGPL-3.0**，详见 `Assets\FacialExpression\NOTICE.md`；再分发包含这些模型的版本时请遵守相应许可。

## 后台低帧率人脸监控（CASL 控制型语句）

AIIsland Agent 的 CASL 提供了控制型语句 **`face_monitor_start({...})`** 与 **`face_monitor_stop()`**；它们分别调用 SystemTools 的 `SystemTools.FaceExpressionMonitorStart` / `SystemTools.FaceExpressionMonitorStop` 行动。监控只做**本地人脸捕捉**，**不调用任何线上大模型**：

- `face_monitor_start(...)` **立即返回**，监控循环在 SystemTools 后台服务中持续运行；
- 后台以 1–5 fps 低帧率读取常驻摄像头流（FFmpeg 只启动一次），本地只运行 YOLO 人脸检测 + Dlib 人脸特征去重；不加载/不运行本地表情分类模型；
- 没有检测到人脸时：**不输出任何图片**；
- 捕捉到**新的脸**时：把**整帧**（不是裁剪图）直接平铺输出到 CASL 指定的 **`faceOutputFolder`**，文件名 `face-yyyyMMdd-HHmmss-fff.png`；**不再创建 `events\event-XXXX\` 子目录，也没有 session/events 文件**；
- **同一张脸在本次监控会话中只捕捉一次**：先用 YOLO 人脸框 + IoU 轨迹跟踪，持续在画面中的同一张脸不重复输出；本机 Dlib 人脸识别模型可用时，再按 128 维人脸特征去重（欧氏距离 <0.5 视为同一张脸），离开后再出现也不会重复输出。Dlib 不可用或特征提取失败时退化为轨迹去重（离开约 5 秒后再出现会再次捕捉）。
- 一帧里同时出现多个新脸时，只输出一张整帧（不再按脸拆成多个文件/多个 event）；该帧只保存一次。
- 监控不会自己停止（ClassIsland 退出时自动停）；必须由 CASL 的 `face_monitor_stop()` 或「停止人脸监控」行动停止。
- **AI 判断交给 CASL**：监控不读取 API、不调用大模型、不产生 token 费用；CASL 用 **`ai_judge_all(问题, faceOutputFolder)`** 遍历该文件夹里的**所有整帧**、逐张各判断一次，并在每张成功后删除该图片（全部成功时文件夹清空）。

### CASL 示例

启动监控（可放在一个定时任务/课间触发任务里）：

```javascript
await face_monitor_start({
  deviceName: "F2 CAM",
  faceOutputFolder: "C:\\AIIsland-Shots\\FaceFrames",
  fps: 1,
  faceConfidence: 0.5,
  maxFaces: 12
});
```

让 CASL 的 AI 判断遍历整个文件夹所有整帧并清空已处理图片（`ai_judge_all`；先停止监控可避免判断期间继续写入新帧）：

```javascript
// 例：启动后稍等，停止监控，再逐张判断文件夹里的所有整帧
await sleep(10);
await face_monitor_stop();
const anyAlert = await ai_judge_all(
  "逐张判断整帧中是否有学生正在走神或睡觉？只回答 yes 或 no。",
  "C:\\AIIsland-Shots\\FaceFrames"
);
if (anyAlert) {
  notify("人脸判断", "检测到需要关注的情况");
}
```

停止监控（可放在另一个定时任务、下次上课/下课触发器，或同一脚本的 `sleep` 之后）：

```javascript
await face_monitor_stop();
```

立即联调/一次性验证（单次 `casl_run` 约 120 秒上限，所以不要直接把监控跑整节课）：

```javascript
await face_monitor_start({ deviceName: "F2 CAM", faceOutputFolder: "C:\\AIIsland-Shots\\FaceFrames", fps: 1 });
await sleep(10);
await face_monitor_stop();
```

`face_monitor_start` 字段（也可用 `SystemTools.FaceExpressionMonitorStart` 行动在界面中配置）：

| 字段 | 默认 | 说明 |
|---|---|---|
| `deviceName` | 空 | 摄像头设备名（如 `F2 CAM`）；与 `imagePath` 至少填一个 |
| `faceOutputFolder` | 空（必填） | **整帧输出文件夹，也就是 CASL 要读取的文件夹**；每次捕捉到新脸把整帧 PNG 直接写到此处（平铺，无子目录） |
| `imagePath` | 空 | 测试/联调用：循环读取该静态图片（约 1 fps），不打开摄像头；此时可省略 `deviceName` |
| `fps` | 1 | 后台检测帧率 1–5；1 fps 足够且省 CPU |
| `faceConfidence` | 0.5 | 人脸检测置信度 0.01–0.99；课堂远景建议 0.4–0.6 |
| `maxFaces` | 12 | 每帧最多检测的人脸数 1–20 |

> 旧版的 `saveFolder`、`enableAiRecognition`、`aiPrompt`、`aiSettingsPath` 字段已从**监控**行动移除；监控现在只输出整帧。想让线上大模型判断，请在 CASL 里调用 **`ai_judge_all(问题, faceOutputFolder)`**（或你已有的 AI 判断流程）；它遍历文件夹所有图片、逐张判断，并在每张成功后删除该图片。`ai_judge` 的目录模式仍只取最新一张且不清理。

### 输出与读取

- 输出的就是整帧，不是裁剪人脸：`faceOutputFolder\face-20261223-070001-123.png`；
- 没有 `event-0001`、`event-0002` 等子目录，也没有 `events.jsonl`/`session.json`；文件名按时间排序；`ai_judge_all` 会遍历全部并清空已处理图片（`ai_judge` 传目录仍只取最新一张）；
- 同一张脸只输出一次；一帧多个新脸只输出一张整帧；无脸帧不输出；
- 监控统计（处理帧数、累计检测人脸、输出整帧数、去重跳过数）写在 ClassIsland 日志的「人脸监控已停止…」行。

### 隐私与费用

- 监控本身**不调用线上大模型、不读取 API Key**；是否把整帧发给 AI、何时发、发多少次，完全由 CASL 的 `ai_judge_all`/其他 AI 调用决定；
- 只有检测到新脸时才保存整帧；无脸帧不保存。请按班级隐私要求设置输出目录与清理周期；
- 摄像头指示灯在监控整个期间会亮；
- 如果 CASL 的 `ai_judge_all` / `ai_judge` 出现“无法连接 127.0.0.1:xxxx”，请参考上方代理说明，从干净环境重启 ClassIsland。

## 计划实现的功能

### ……欢迎据班级电脑实际使用情况提出更多功能请求

---

## 声明
### 贡献者：
**感谢以下人员对本仓库做出的贡献：**

<a href="https://github.com/Programmer-MrWang/SystemTools/graphs/contributors">
  <img src="https://contrib.rocks/image?repo=Programmer-MrWang/SystemTools" />
</a>

- 该插件仅适用于Windows。
- **这个插件适用于 ClassIsland 2.x（≥2.0.0.1）版本。**
- LGPLv3 许可。[LICENSE](./LICENSE)
- 其他工具“沉浸式时钟”服务由 QQHKX 提供。

> [“沉浸式时钟”网址](https://clock.qqhkx.com/)  |
> [“沉浸式时钟”项目仓库](https://github.com/QQHKX/immersive-clock)
