# 后台低帧率人脸捕捉 + 批量 AI 判断清空 — 验证记录（2026-12-23）

## 直接单元测试：`ai_judge_all` 逻辑（fake host，无网络）

- 混合结果（`1-yes.png`、`2-no.png`、`3-yes.png`）：成功遍历 **3 张**，逐张调用 AI；返回 `true`；3 张全部删除、文件夹为空。
- 全部 no（2 张）：遍历 2 张；返回 `false`；2 张全部删除。
- 空文件夹：0 次 AI 调用；返回 `false`；无异常。
- 中途失败（`1-ok.png`、`2-bad.png`、`3-later.png`，第 2 张 fake 返回失败）：CASL 返回失败；已处理的 `1-ok.png` 已删除，`2-bad.png` 与尚未处理的 `3-later.png` 保留供重试；未继续处理第 3 张。
- 脚本日志显示每张结果、汇总 yes/no、清理数量；验证输出 `ALL_ASSERTS_PASSED`。

## 安装后真实 CASL 验证（2026-12-23 10:08）

- 安装：10:05:02（课间）；10:05:07 日志显示 AIIsland Agent 1.23.0.0 更新版与 SystemTools 2.5.1.0 已加载、SystemTools 启动完成。
- 测试前预先在 `C:\AIIsland-Shots\FaceMonitor-CASL-test` 放了 2 张合成人脸图（`prefill-1-face01.png`、`prefill-2-face03.png`）。
- 一次性 CASL 任务「AI批量判断-CASL自检」执行：

  ```javascript
  await face_monitor_start({
    imagePath: ".../.tooling/tmp/monitor-two-distinct.jpg",
    faceOutputFolder: "C:/AIIsland-Shots/FaceMonitor-CASL-test",
    fps: 1, faceConfidence: 0.5, maxFaces: 2
  });
  await sleep(8);
  await face_monitor_stop();
  const anyFace = await ai_judge_all(
    "这些整帧图片里是否有人脸？只回答 yes 或 no。",
    "C:/AIIsland-Shots/FaceMonitor-CASL-test"
  );
  log("ai_judge_all result: " + anyFace);
  assert(anyFace, "expected at least one image judged yes");
  ```

- 实际结果：
  - 10:08:09 监控启动；10:08:12 捕捉到 2 个新脸，写入 1 张整帧 `face-20261223-100811-970.png`（加上预置 2 张，共 **3 张图片**）；
  - 10:08:18 监控停止：7 帧、累计检测人脸 14 次、新脸 2 张、输出整帧 1 张、去重跳过 0；日志明确「未调用线上 AI」；
  - 10:08:18 / 10:08:19 / 10:08:20 三条 `AiJudgeService` 日志：**3 张图片各一次 AI 判断，均 yes**，模型 `deepseek-flash`：
    - 图 1：`图中明显可见一位白发男子正面的完整面部特写`
    - 图 2：`图中清晰可见一名戴墨镜、留胡须的男子的面部，属于人脸。`
    - 图 3：`图片中有两张清晰的男性肖像，均包含完整可辨认的人脸。`
  - 10:08:20 `定时运行 CASL 自动化「AI批量判断-CASL自检」成功（6 步，2 个行动，0 次规则判断）`；其中 `assert(anyFace)` 通过；
  - 任务结束后检查 `FaceMonitor-CASL-test`：**0 个文件/子项，文件夹已清空**；随后删除空测试文件夹；
  - 临时任务已从 `schedules.json` 移除，原有 3 个任务保持不变（`每日作业提醒`、`班主任进班提醒`、`111`）。
- 证据：`.tooling\tmp\fer-evidence\casl-ai-judge-all\`（预置两张图 + `verification-log.txt`）。测试全部使用合成人脸图，没有把真实学生人脸发给 AI。

## 当前行为要点

- 监控（`face_monitor_start`）：只做本地 YOLO 人脸检测 + Dlib 去重；发现新脸时把**整帧**平铺输出到 `faceOutputFolder`，无 event 子目录/session/events；不调用线上 AI。
- `ai_judge_all(问题, 文件夹)`：遍历文件夹顶层**所有**受支持图片；每张单独请求一次严格 yes/no；**每张成功后立即删除该图片**（全部成功即清空图片）；返回 `true` 表示至少一张 yes，全部 no/空目录返回 `false`；某张失败则中止，已处理图片已删除、失败/未处理图片保留。不支持主题参数；判断期间新写入的图片不在本次快照内。
- `ai_judge`（旧函数）的目录模式**保持原样**：只取最新一张、不清理；现有任务 `111` 不受影响。
- 监控/批量判断的字段与示例见 `systemtools\README.md`、`aiisland\AIIsland.Agent\skills\classisland-automation.md`。

## 安装备份（2026-12-23 10:05:02）

- `data\PluginBackup\SystemTools.2.5.1.0-before-monitor-20261223-100502`
- `data\PluginBackup\AIIsland.Agent.1.23.0.0-before-monitor-20261223-100502`
- `data\PluginBackup\AIIsland.schedules-before-monitor-test-20261223-100502.json`
- 安装文件数：SystemTools 19 个；AIIsland.Agent 15 个。

## 备注

- 未修改 `SystemTools-main` 3.0.0.0（当前宿主仍无法加载）；功能在运行的 SystemTools 2.5.1.0 中。
- 测试任务与测试输出已清理；未保留永久定时任务。
