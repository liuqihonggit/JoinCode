# TASK179 — diff 分区的真机取证（补上 TASK178 遗留的唯一缺口）
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


承接 TASK178 §4：链路查清了（`StructuredPatchHunk[]` → `BridgeEvent.ToolResult.patch` →
`ToolResultItem.Patch` → `DiffLines`），但**没有一条真机证据**证明红绿真的画到了屏幕上——
默认 `rich` 场景只调 `read` / `round_gate`，这俩不产 patch。本文把这一格补上。

## 1. 为什么单开一套，而不是往 rich 里塞

`Test-TuiTranscriptPage.ps1` 的 7 条 CASE 全都长在 rich 场景的**四趟编排**上
（工具调用 → 正文+闸门 → 闸门 → 收尾），等待策略是"数 `/chat/completions` 到 4 趟"。
在这个 mock 里再加一条 edit 分支，等于同时改动剧本与等待策略：
四趟变五趟，7 条 CASE 一起变不稳，而失败时会分不清是"diff 画错了"还是"编排错位了"。

**一个夹具服务一种剧本。** 所以：

| 文件 | 剧本 | 趟数 |
|---|---|---|
| `Test-TuiTranscriptPage.ps1` | rich：read + 两道 round_gate + Markdown 全家桶 | 4 |
| `Test-TuiTranscriptDiff.ps1` **新增** | diff：read（满足写前读）→ edit（产 patch）→ 收尾正文 | 3 |

## 2. 夹具：`mock_llm.py scenario=diff`

```
第 1 趟（无工具结果）: 正文「我先读一下 notes.txt，再改一行。」+ tool_call read(notes.txt)
第 2 趟（有工具结果）: 正文「读到了 notes.txt，现在做一处替换…」+ tool_call edit(notes.txt)
第 3 趟（有 edit 结果）: 正文「已修改 notes.txt…完成。」+ stop
```

三个设计要点：

1. **进度按工具名数，不按轮次数**：`called_count(messages, name)`。
   轮次数取决于引擎是否把 read 结果合并下发，按名字数才与引擎的批处理策略解耦。
2. **`old_string` 必须逐字符等于夹具首行**（`hello from notes`）。edit 走的是
   `RequireReadBeforeWrite` + 精确匹配，差一个字符就变成"文件未找到匹配"，
   而那种失败长得像"产品不支持 diff"。
3. **`new_string` 一改一增**（`hello from DIFF patch` / `added by mock edit`），
   让同一个 hunk 里同时出现 **删除行 / 新增行 / 上下文行** 三种 kind——
   只测"绿行存在"会漏掉"上下文行也被染色"这种整块同色的退化。

## 3. 五条 CASE 与它们的判据

| CASE | 断言 | 为什么这样判 |
|---|---|---|
| `TUI-DIFF-MOCK-CLEAN` | `mock-errors.log` 为空 | 夹具故障必须与产品故障可区分 |
| `TUI-DIFF-PATCH-CONTENT` | 屏上同时定位到 `+hello from DIFF patch` / `-hello from notes` / `second line for diff context` | 先证明"东西在"，再谈"长得对不对" |
| `TUI-DIFF-SIGNAL` | 增行 `G > R`、删行 `R > G`，且都与表头底色不同 | 锁的是**语义**（增=绿、删=红），不是某个常量 |
| `TUI-DIFF-HUE-GAP` | 增删两色的**色相差 ≥ 60°** | 只差明度的话"红绿"读不成红绿（TASK177 的教训） |
| `TUI-DIFF-CONTEXT-PLAIN` | 上下文行既不同于增行也不同于删行 | 整块染一色 = 分区失去意义 |

定位方式沿用 TUI-177 的搜索锚点：`type "/hello from DIFF patch"`，
搜索栏每敲一个字都 `JumpToNearestMatch`，视口被**内容**拉过去 —— 位置由内容决定，不由时序决定。
上下文行只在补丁行 ±6 行内找：`read` 工具结果的正文里也有同一句夹具原文，
全屏找会命中读取结果那一行，断言会悄悄从"上下文行不着色"变成"读取结果行不着色"。

## 4. 结果（首跑即绿，五条全过）

`20261206-011344`：

```
CASE TUI-DIFF-MOCK-CLEAN      PASS   mock-errors.log | 无异常记录 swept=none
CASE TUI-DIFF-PATCH-CONTENT   PASS   add=16 del=15 ctx=18
CASE TUI-DIFF-SIGNAL          PASS   add=34,92,43  del=122,41,54  ctx=12,12,12  header=12,12,12
CASE TUI-DIFF-HUE-GAP         PASS   gap=139   add=34,92,43(129°)  del=122,41,54(350°)
CASE TUI-DIFF-CONTEXT-PLAIN   PASS   ctx=12,12,12
```

截图 `.xxx/logs/acceptance/20261206-011344/TUI-DIFF-PARTITIONS/diff.png` 可见：

```
@@ -1,3 +1,4 @@            ← 上下文无底色
 1 -hello from notes       ← 红底满行（122,41,54）
 1 +hello from DIFF patch  ← 绿底满行（34,92,43）
 2 +added by mock edit     ← 绿底满行
 3  second line for diff…  ← 上下文无底色
```

色相 129° vs 350°（差 139°），不是同一色系的明度差 —— 这是 TASK177 那条调色门禁在真机上的兑现。

## 5. 顺带修掉的夹具不确定性（真缺陷）

`notes.txt` 此前**不是脚本写的**：它是我早期手工诊断时留在 `.xxx/tui/workdir/` 的残留。
于是 `read` 工具"恰好"读到了它 —— 干净机器上会读失败，rich 场景退化成一条错误结果，
CASE 会以完全不同的理由红，而人几乎不可能从"内容缺失"反推"夹具根本没建"。

现在两套脚本都在启动时自己写夹具（`.NET WriteAllLines` + 无 BOM UTF-8：
PS 5.1 的 `-Encoding utf8` 会加 BOM，套件换宿主不该改变夹具字节）。

## 6. 顺带补的 A3 数据（仍不关闭）

TASK178 §2 登记的那次孤儿 FAIL 未复现。本轮再连跑 3 遍（每遍 50 次启动）：

| 轮次 | 结果 | drain |
|---|---|---|
| 1 | PASS，孤儿=0 | 5ms |
| 2 | PASS，孤儿=0 | 4ms |
| 3 | PASS，孤儿=0 | 4ms |

累计 450 次启动零孤儿，drain 稳定 4–5ms。而历史上那次 FAIL 的进程存活超过 3 秒
——**比基线高两个数量级**，不是"慢一点"。结论维持 TASK178 的定性：
**倾向当时的外部干扰（同机并行编译 + 用户其他程序抢 CPU），但未复现，不关闭。**

## 7. 验证中发现的两件事（一件改断言，一件如实登记）

### 7.1 中文字符**打不进**真机 TUI（夹具限制，已实测定性）

起因：把 `TUI-TRANSCRIPT-CONTENT` 改成"用搜索逐条查证指纹"时，两条纯中文指纹
（`自检回复`、`完成。`）报 `nobadge`（0 命中），而截图里这两句话明明就在屏幕上。

逐层查证：

| 实验 | 结果 | 说明 |
|---|---|---|
| 同一控制台里跑一段 python 读 stdin 字节，用 SendInput 送「中文↵」 | `e4b8ad e69687 0d0a` | conhost 交付的字节**完全正确**（UTF-8） |
| 用 `WriteConsoleInput` 合成 `UnicodeChar='中'` 的记录 | 屏上是 `??`/乱码 | 到达应用侧已不是「中」 |
| 用真实 `SendInput(KEYEVENTF_UNICODE)` 送「中文」 | 每个汉字变成同一个 ASCII 字符 | 同样失守 |
| 用官方 `--probe-terminal-input` 探针送「中」 | 打印 `Char ctrl=True`，随后**探针被退出** | 汉字被重写成控制码（Ctrl+Q） |
| 同一条链路送 ASCII | 正常 | 只有非 ASCII 受影响 |

结论：**conhost 的 VT 输入泵会重写合成键事件**——不是"我们的应用读不下中文"，
而是"我们没法把中文送进去"。这与本项目早先踩到的另一条（合成 Ctrl 键事件不会被翻译成
控制字符）是同一类：合成记录到了 conhost 手里会被重新解释。

于是：
- **断言侧改掉**：`TUI-TRANSCRIPT-CONTENT` 的指纹全换 ASCII（`def hello` / `notes.txt` /
  `round_gate`，分别来自正文代码块、工具参数、闸门调用三处不同来源）。
  `TUI-TRANSCRIPT-INJECT-BG` 原本用搜索 `/第 1 轮注入` 定位注入行 —— 中文查询根本打不进去，
  它能 PASS 只是因为视口恰好停在那行（靠运气）。改成**逐页读屏**：从顶开始按空格翻页，
  用内容找到注入行再采样。读屏是可靠的，只有"写进终端"不可靠。

### 7.2 输入代码页不一致（产品风险，未改，登记待验）

TUI 宿主启动时只设了 `Console.OutputEncoding = UTF8`（`native_tui_host/Program.cs:271`），
没有设输入代码页；而**非交互 CLI 路径设了**（`modules/apps/cli/core/display/TerminalHelper.cs:91`
— `Console.InputEncoding = Encoding.UTF8`）。

- 含义：输出走 UTF-8（所以中文显示一直正常），输入仍按系统代码页（中文 Windows 是 936）。
  conhost 的 VT 输入泵会用**输入代码页**把键事件编码成字节，而这些字节由
  `RawStdinPump` 按 UTF-8 解码 —— 真实用户用输入法打中文时，这里就有错配风险。
- 为什么不擅自改：§7.1 已经把"用合成输入验中文"这条路堵死了，改完**拿不出端到端证据**。
  只加一行 `Console.InputEncoding = Encoding.UTF8`（与 CLI 路径对齐）风险很低，
  但"低风险 + 无法验证"正是最容易埋雷的组合，所以先登记，等一个能用输入法真打字的验收条件
  （人工验一次即可，或等 WT 托管下的输入泵行为查清）。
- 下一步最小的验证方式：在 936 控制台里用输入法打「中文」→ 回车 → 看主屏用户消息是否完整。

### 7.3 详情页把引擎注入的 `<system-reminder>` 当文件内容显示（观感问题，未改）

`read` 工具的原始输出块里有 4 行英文提示（"Whenever you read a file, you should consider
whether it would be considered malware…"），来源是 `FileToolHandlers.Read.cs:167` 把它
`Append` 到结果正文（与 TS 侧一致，**模型需要它**）。

问题只在显示层：详情页不区分"文件内容"与"引擎注入"，读者会以为文件里就写着这段话；
在本轮 diff 截图里，这 4 行占了青绿块的一大半，是目前详情页里最吵的一块。

候选修法：显示层按**整行配对**标签剥离（`<system-reminder>`/`</system-reminder>` 各占整行、
且闭合标签必须在末行），只影响显示、不动喂给模型的文本；落点在
`ToolResultItem.SplitRawOutput` 与 `TranscriptLines` 两个投影点，折叠行数断言会跟着变。
不擅自改的理由：「全文转录」的保真度是产品语义（TASK145/176 的既有约定），剥与不剥都说得通。

## 8. 未决

| 项 | 状态 |
|---|---|
| A3 孤儿 | 未复现，倾向环境干扰，未关闭（§6） |
| 输入代码页 / 中文输入 | 已定性风险，待人工用输入法验一次（§7.2） |
| `system-reminder` 显示 | 待决策（§7.3） |
| 注入项折叠态只占 1 行 | 待决策（TASK177 §6） |
| 全量套件 | 见 §9 |

## 9. 全量回归

见本轮 `Run-Acceptance.ps1 -NoGif -WithTui` 汇总（TUI 套件由 7 增至 12 条 CASE）。
