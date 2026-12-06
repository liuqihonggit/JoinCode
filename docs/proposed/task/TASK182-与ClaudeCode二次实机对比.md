# TASK182 与 Claude Code 的第二次实机对比（D2/D5/D6/D8 修完之后）
<!-- TASK-STATUS
status: implemented
evidence: PR#881
updated: 2026-12-06
-->


> 触发：TASK181 的三处修复（正文重复 / 制表符 / 翻页键）+ D5 注入分层合并进 main 之后，
> 用户要求"继续"对齐。上一轮遗留的对比结论必须重做——否则又会拿旧结论当现状（TASK181 §1 的教训）。

## 1. 取景口径（与 TASK180 一致，只把 jcc 侧换成当前构建）

| 项 | claude 侧 | jcc 侧 |
|----|-----------|--------|
| 终端 | 新控制台（conhost），`--cols 120 --lines 40` | 同左 |
| 夹具 | `D:\tmp\tui-compare\claude\notes.txt`（3 行，首行 `TODO: wire retry budget`） | 同左 |
| 后端 | `mock_anthropic.py 18310` | `mock_llm.py 18320 parity` |
| prompt | `Read notes.txt then change the TODO line` | `please read then edit notes` |
| jcc 可执行 | — | `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`（**当前构建**，不再用 `bin\jcc.d\dev`） |
| 取证 | `tui_driver.py place/shot/key`（整窗截取，置前后再抓） | 同左 |

两侧都用 `tui_driver.py launch` 起窗：它走"`start` 新控制台 + 真实控制台句柄"的启动路径，
claude 侧通过新增的 `--exe` 参数指向 `node + cli-wrapper.cjs`，两边启动方式完全一致。

## 2. 已对齐（上一轮的缺陷确认消失）

| 观察项 | claude 2.1.332 | jcc（本次） | 判定 |
|--------|----------------|-------------|------|
| 正文数量 | 每段一条，无重复 | 每段一条，无重复（`unique-body-token` 只出现 1 次） | ✅ D2 已修 |
| 详情页 diff 着色 | 整行深红/深绿 | 同（`122,41,54` / `34,92,43`） | ✅ D1 撤回后被证实 |
| 工具结果引导 | `⎿ Added 2 lines, removed 1 line` | 同形态 | ✅ |
| 展开块底色 | 无（claude 展开区不带底色） | 有（青绿/暖紫色块） | jcc 独有，用户要求保留 |
| ctrl+o / PgUp / PgDn | 支持 | 支持（PgUp 回位误差 0%） | ✅ D8 已修 |
| 制表符 | — | `1    TODO`（4 空格展开） | ✅ D6 已修 |

## 3. 本轮新发现并已修（两个，都是"和 claude 同屏才看得见"的）

### 3.1 conhost 下正文顺序丢失（P1 — 已在本次修掉）

**现象**：jcc 详情页顶部一段把三趟往返的正文**拼在一起**，且整体落在所有工具调用之前：

```
❯ please read then edit notes
● 我先读一下 notes.txt，再改一行。读到了 notes.txt，先看一眼结构：… 接下来改一行。
  已修改 notes.txt，上方补丁块里绿色是新增、红色是删除。完成。     ← 全在这里
📎 第 1 轮注入 …
● Read(notes.txt) …
● Update(notes.txt) …
```

claude 在同一终端里是穿插的：`我先读一下` → `Read` → `读到了…` → `Update` → `已修改`。

**根因**：`StreamingPreviewPolicy.ShouldAllowStreaming` 在 conhost（无 `WT_SESSION`）返回 false →
`token_delta` 连流式项都不建（`ReplBridgeDriver` 里 `if (... && _allowStreamingText)`）。
于是整回合没有段，收尾那条聚合 `AssistantMessage` 走 TASK177 的 `InsertAtTurnStart` 落在轮首 ——
顺序信息在"不落项"的那一刻就丢了，不是折叠逻辑的锅。

**修法**（`ReplBridgeDriver`）：禁用流式时把增量攒进 `_bufferedSegment`，**在工具边界落项**
（`FlushBufferedSegment`），收尾聚合照旧折叠丢弃。单段回合（无工具）仍走聚合的 Markdown 富文本。
打断/异常时 `EndTurn` 也先 flush，已收到的文字不丢。

门禁：`BridgeConhostSegmentTests` 4 条（两段穿插 / 单段保留富文本 / 打断不丢 / 流式路径不变）。

### 3.2 单 hunk 的 `@@ -1,4 +1,5 @@` 头（P3 — 已在本次修掉）

claude 的 Update 块是"统计行 + 彩色行"，没有 hunk 头；jcc 每个补丁块首行都是
`@@ -1,4 +1,5 @@`（4 空格缩进、dim）。多 hunk 时这一行有分隔价值，**单 hunk 时只是占位**。

修法：`TotalPatchRows` / `RenderPatchRows` 只在 `patch.Length > 1` 时出这一行 —— 单 hunk 的首行
diff 直接接在统计行下面，同时还省出一行预览空间。**主屏与详情页是两条投影链路**
（`MessageItems.RenderPatchRows` / `TranscriptLines.PatchLines`），两处同规则改；
13 条布局断言随之更新（行号整体上移 1，`MeasureHeight` 减 1），另加一条多 hunk 用例继续覆盖
"头仍会渲染"（主屏 + 详情页各一条）。

> 踩坑记录：第一版只改了主屏，jcc 主屏确实没了 `@@`，但 `ctrl+o` 详情页还在 ——
> 截图对比时才发现。**同一个语义有两处渲染点，改一处必须回头验证另一处**。

## 4. 仍然存在的差异（本轮不改，理由写清）

| # | 差异 | claude | jcc | 处置 |
|---|------|--------|-----|------|
| N1 | 工具调用参数 | `Read(notes.txt)` / `Update(notes.txt)` 单行参数摘要 | `round_gate({"choice": 3, "verdict": "pass", "evidence": "…"})` 原样 JSON | 暂不改：`round_gate` 是 jcc 自验机制的内部工具，claude 没有对应物；参数原样是"可审计"的代价。若要改，应做通用的"长参数折叠成 `<对象 N 键>`"，属独立议题 |
| N2 | 折叠态工具结果 | `⎿ Read 3 lines` 只给摘要 | 预览 3 行 + `… +4 lines (ctrl+o)` | 保留：jcc 多给信息，不影响阅读顺序 |
| N3 | 详情页脚 | `Showing detailed transcript · ctrl+o to toggle · ↑/↓ to scroll · v to open in notepad · ? for shortcuts`，右侧 `verbose` | `详细转录 · ctrl+o 切换 · ↑↓ 滚动 · / 搜索 · q 退出` | 保留：`v`（记事本打开）与 `verbose` jcc 未实现，不挂没实现的键位；`/ 搜索`、`q 退出` 是 jcc 多出来的 |
| N4 | 每条消息的时间戳 | 每条助手消息右上角 `07:56 PM claude-sonnet-4-5-20250929` | 无 | 记录待定：需要 footer 之外的"消息级元信息"承载，属新功能 |
| N5 | 底栏权限模式 | `⏵⏵ accept edits on (shift+tab to cycle)` | `? 查看快捷键` | 记录待定：jcc 无 permission-mode 轮换，加之前得先有该机制 |

## 5. 复现命令

```powershell
# 1) 两个替身
python non_deliverables_tools/scripts/acceptance/mock_anthropic.py 18310
$env:JCC_TUI_WORK="D:\tmp\tui-compare2\jccwork"
python non_deliverables_tools/scripts/tui_acceptance/mock_llm.py 18320 parity

# 2) claude（目录须已在 ~/.claude.json 里 trust 过，否则先过信任页）
$env:JCC_TUI_WORK="D:\tmp\tui-compare2\work-claude"
python non_deliverables_tools/scripts/tui_acceptance/tui_driver.py launch --cols 120 --lines 40 `
  --cwd "D:\tmp\tui-compare\claude" `
  --exe "C:\Users\54076\.workbuddy\binaries\node\versions\22.23.4-6\node.exe" `
  --env "ANTHROPIC_BASE_URL=http://127.0.0.1:18310" --env "ANTHROPIC_AUTH_TOKEN=mock-key" `
  --env "ANTHROPIC_MODEL=claude-sonnet-4-5-20250929" --env "NODE_EXTRA_CA_CERTS=" `
  "C:\Users\54076\AppData\Roaming\npm\node_modules\@anthropic-ai\claude-code\cli-wrapper.cjs" `
  --permission-mode acceptEdits "Read notes.txt then change the TODO line"

# 3) jcc
$env:JCC_TUI_WORK="D:\tmp\tui-compare2\work-jcc"
python non_deliverables_tools/scripts/tui_acceptance/tui_driver.py launch --cols 120 --lines 40 `
  --cwd "D:\tmp\tui-compare\jcc" --env "JCC_ENDPOINT=http://127.0.0.1:18320" `
  --env "JCC_VENDOR=deepseek" --env "TUI_MOCK_KEY=sk-mock-not-real" `
  --env "JCC_ALLOW_DIRECT_FALLBACK=1" --env "JCC_APP_DATA_FOLDER=D:\tmp\tui-compare2\appdata" -- --trust

# 4) 取证（置前再抓，否则会抓到压在上面的别的窗口）
python non_deliverables_tools/scripts/tui_acceptance/tui_driver.py place
python non_deliverables_tools/scripts/tui_acceptance/tui_driver.py shot out\jcc-normal.png
python non_deliverables_tools/scripts/tui_acceptance/tui_driver.py key ctrl+o
```

## 6. 工具链补齐（对比时缺什么补什么）

- `tui_driver.py launch --exe`：把"新控制台 + 真实控制台句柄"的启动路径复用到参考实现上，
  否则两边启动方式不同，窗口行为差异无法归因。
- `tui_driver.py key` 的方向键/翻页键：此前 `uChar` 传空串直接 `TypeError`（箭头键本来就不带字符，
  真实控制台的 KeyEvent 里是 NUL），补 `\x00` 后 `up/down/pgup/pgdn/home/end` 都可用。
- `tui_driver.py` 的 ffmpeg 解析改用共享安装（`D:\tools\ffmpeg\bin`），与另三处一致。
