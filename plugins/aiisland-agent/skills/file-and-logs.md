# 文件与日志工具（AIIsland Agent 1.23.0.0）

模型可以用 7 个工具处理电脑上的普通文本文件和日志。**这些是真实的文件操作，不是模拟。**

## 默认工作区

- 工作区 = AIIsland Agent 插件配置目录下的 `workspace`（通常是 `ClassIsland数据目录\Config\Plugins\AIIsland.Agent\workspace`）。
- 相对路径都相对工作区；绝对路径按用户给出的路径处理。
- 不确定工作区实际位置时，先调用 `file_list`（不传 `path`），返回的 `path` 即实际工作区。
- 可用环境变量 `AIISLAND_AGENT_WORKSPACE` 覆盖工作区。

## 工具速查

| 工具 | 用途 | 关键参数/规则 |
|---|---|---|
| `write_log` | 追加一条带本地时间戳的日志 | `message` 必填；`level`：INFO（默认）/WARNING/ERROR/SUCCESS；`file` 可选（默认 `logs\agent-YYYYMMDD.log`）。**只追加**，覆盖不适用。 |
| `file_read` | 读取文本文件 | `path`；`offset`（起始行，1 开始，默认 1）；`limit`（默认 200，最大 1000）。UTF-8/UTF-16 BOM；5MB 上限；返回约 24000 字符。 |
| `file_write` | 新建/覆盖/追加文本 | `path`、`content`（空串 `""` 可建空文件）；`mode`：overwrite（默认）或 append；覆盖已有文件必须 `confirm:true`。自动建父目录。 |
| `file_list` | 查看目录内容 | `path` 可省略（工作区）；`pattern` 默认 `*`；`recursive` 默认 false；`limit` 默认 200。返回实际 path、条目、截断标记。只读。 |
| `file_delete` | 删除普通文件 | `path`、`confirm:true`；**不可恢复**；不删除文件夹；系统目录拒绝。 |
| `file_move` | 移动/重命名 | `source`、`destination`、`confirm:true`；目标文件存在需 `overwrite:true`；目标文件夹存在拒绝；自动建父目录。 |
| `file_copy` | 复制文件/文件夹 | `source`、`destination`；目标文件存在需 `overwrite:true` 且 `confirm:true`；目标文件夹存在拒绝合并；自动建父目录。支持二进制（图片/压缩包等）。 |

## 什么时候用

- 用户说“记一下 / 记录到日志 / 写日志 / 日志里加上 / 记下这次判断” → `write_log`。
- “保存成 txt / 创建文件 / 写到某个文件 / 追加内容” → `file_write`（新建无需确认；覆盖已有文件先确认）。
- “看看这个文件 / 读一下 / 第几行到第几行 / 目录里有什么” → `file_read` / `file_list`。
- “复制到 / 备份到 / 移动到 / 重命名 / 删除文件” → `file_copy` / `file_move` / `file_delete`；先查清路径与对象。
- 修改课表、设置、记忆、自动化：用各自专用工具，不要直接改对应配置文件。

## 安全与确认（必须遵守）

1. **覆盖、移动、删除**会改变/丢失原内容：
   - 覆盖已有文件必须 `file_write({..., "confirm":true})`；先读原文件/确认对象，向用户说明后果；
   - `file_delete` / `file_move` 必须 `confirm:true`，且应先 `file_read`/`file_list` 确认路径与对象；删除不进回收站、不可恢复；
   - `file_copy` 覆盖已有文件需 `overwrite:true` + `confirm:true`。
   - 用户已明确说“删除这个文件/覆盖它/不用问”且对象明确时可直接做；否则用 `ask` 确认。
2. **不要操作**：Windows、Program Files、Program Files (x86)、System32 或磁盘根目录（工具会拒绝）；不要读取/写入 API Key、token、Cookie、密码、学生敏感信息；不要在日志里记录这些内容。
3. **不要假装成功**：只有工具返回成功（`ok:true`）才能说“已写入/已记录/已删除/已复制”；失败时如实说明原因。写入后可 `file_read`/`file_list` 核对。
4. `file_read`/`file_write` 仅文本；二进制文件用 `file_copy`/`file_move`。不要用 `file_write` 改 `.exe/.dll/.lnk` 等程序文件。
5. 文件名带时间/日期时，以最新实时上下文时间为准；默认日志按当天日期命名，跨天自动换文件。
6. 不要无意义地频繁写日志/大文件；内容简洁、一条记录一件事；`level` 与内容匹配。

## 示例

```json
{"tool":"write_log","args":{"message":"第一节课 AI 判断：有 2 张整帧判定为走神","level":"INFO"}}
```

```json
{"tool":"write_log","args":{"message":"检测到值日生未到位","level":"WARNING","file":"logs/class-notes.log"}}
```

```json
{"tool":"file_write","args":{"path":"notes/2026-12-25.md","content":"# 今日记录\n- ..."}}
```

```json
{"tool":"file_read","args":{"path":"notes/2026-12-25.md","offset":1,"limit":50}}
```

```json
{"tool":"file_list","args":{"pattern":"*.log","limit":20}}
```
