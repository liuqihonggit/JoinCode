# TASK177 — 分区底色的可辨识度、正文顺序缺陷与验收补位
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 承接：[TASK176](TASK176-详情页分区着色与真机验收补位.md)（详情页分区着色 + 真机验收）
> 用户本轮要求：「你继续修复已知问题，然后再扩展其他验收，**一定要注重美学实现**。」

## 1. 这一轮要解决的到底是什么

TASK176 交付后，详情页的每个分区**在数值上**都有各自底色，单测全绿，验收报 PASS。
但把截图放到人眼前，用户的原话是：「真的分不清」。于是这一轮把它拆成三个可验证的问题：

| 问题 | 性质 | 判据 |
|---|---|---|
| 三档底色都是冷色深灰，肉眼读不出边界 | 设计缺陷（数值正确 ≠ 可辨识） | 色相差 + 亮度对齐 + 对比度 |
| 详情页里整轮正文排在**它自己触发的工具结果之后** | 产品缺陷（顺序颠倒） | 消息项序列 trace |
| 验收只看"第一行有没有底色"，页面空了也 PASS | 验收缺陷（断言太弱） | 内容指纹 + 分区计数 |

## 2. 美学：为什么"数值不同"不等于"看得见"

旧值（Dark）：

| 分区 | 旧值 | 色相 | 相对亮度 L |
|---|---|---|---|
| 工具结果 | `rgb(48,72,82)` | 198° | 0.055 |
| 注入上下文 | `rgb(52,58,78)` | 225° | 0.043 |

两块色相差 **27°**、亮度差 0.012 —— 在低饱和深色背景上，人眼几乎无法区分。这正是用户说"分不清"的
量化解释。可辨识性由三件事共同决定，缺一不可：

1. **色相差**要足够大（深色低饱和时，27° 完全不够）；
2. **亮度要齐平**，否则"更亮"会被读成"被强调"，而不是"另一个分区"；
3. **与正文色的对比度**不能被底色吃掉（否则分区换来了，字读不清）。

### 2.1 新配色与验算

| 分区 | Dark | Light | 色相 | L | 白字对比度 |
|---|---|---|---|---|---|
| 用户消息（人说的） | `rgb(55,55,55)` | `rgb(240,240,240)` | — 中性 | 0.038 | 12.2:1 |
| 工具结果（机器产出） | `rgb(46,82,76)` | `rgb(207,241,232)` | 170° 青绿 | 0.071 | 8.7:1 |
| 注入上下文（系统注入） | `rgb(92,66,100)` | `rgb(243,225,247)` | 286° 暖紫 | 0.071 | 8.7:1 |

- 色相差 **116°**（旧 27°）；
- 两块 L 差 **0.0005**（旧 0.012），谁也不抢视线；
- 与正文色对比度同为 **8.7:1**（> WCAG AAA 7:1）；
- 用户消息保持近中性（色相无、饱和 0），"有颜色的"才代表机器/系统产出。

### 2.2 把审美变成门禁

`native_tui/tests/NativeTui.Tests/repl/transcript/PaletteSeparationTests.cs`（新增，5 条）：

| 断言 | 阈值 | 防的是什么 |
|---|---|---|
| 工具结果 / 注入上下文色相差 | ≥ 60° | 改色时退回"同色系深灰"（本轮就是 27° 踩的坑） |
| 两者相对亮度差 | ≤ 0.04 | 用"更亮"冒充"不同分区" |
| 五个分区底色与正文色对比度 | ≥ 7:1 | 铺底色把正文压到不可读 |
| Dark 用户底饱和 | ≤ 12% | "人说的"被染上颜色，语义层级混乱 |
| Dark 两块机器底饱和 | ≥ 20% | 退化成灰底（色相再大也看不见） |

这两条阈值都按**实测反推**：旧值 27° 会被判 FAIL —— 门禁先能抓住历史缺陷，才算门禁。

## 3. 产品缺陷：正文排到了它自己触发的工具结果之后

### 3.1 现象与取证

真机 `ctrl+o`：用户消息之后直接是 `● Read(notes.txt)` + `⎿ 结果` + `● round_gate(...)`，
模型的正文（含最终答复）却在**最后一条工具结果之后**才出现。主屏同源，观感一样。

用诊断探针（§5）取到的消息项序列：

```
UserMessageItem      1   ❯ please read notes
PromptContextItem    1   📎 第 1 轮注入 · 提示词 20184 字符 · 工具 10 个
ToolCallItem         1   ● Read(notes.txt)
ToolResultItem       5     ⎿  1  hello from notes
ToolCallItem         1   ● round_gate({"choice": 3 ...})
ToolResultItem      11     ⎿  【闸门 · 3 自验】…
ToolCallItem         1   ● round_gate({"choice": 5 ...})
ToolResultItem      17     ⎿  【闸门 · 5 完成】…
MarkdownMessageItem 16   ● 我先读一下 README 再回答。收到，下面是一份自检回复…
```

最后一项就是缺陷：**整轮正文（多趟工具往返的全部文本）被打包成一条消息，追加在轮末。**

### 3.2 根因

`StreamingPreviewPolicy` 在 conhost（无 `WT_SESSION`）下禁用流式预览 —— 原因是 cursor-up 重绘会
yank 视口。禁用后没有 `StreamingTextItem` 可"原位替换"，`ReplaceStreamingWithFinal` 只能退回
`AddMessage`（追加到列表末尾）。而引擎的正文事件是**整轮聚合**下发的，于是：

```
TokenDelta(文本) → ToolStart/ToolEnd … → Done(整轮文本) → AssistantMessage
```

正文天然晚于本轮所有工具事件到达，再"追加"就落在了它们后面。

### 3.3 修复

`bridge/ReplBridgeDriver.cs` 新增 `InsertAtTurnStart`：无流式项时，正文插到**本轮用户消息之后**
（即本轮第一条工具项之前），而不是列表末尾。锚点取"最后一条 `UserMessageItem` 的下一个位置"，
找不到用户消息（启动自述/系统通知）时退回原追加语义。

`native_tui/tests/NativeTui.Tests/bridge/BridgeTurnOrderTests.cs`（新增，3 条）锁住：
回合内顺序、跨回合边界（第二轮正文不得回到第一轮之前）、无用户消息时的不抛回溯。

> 注意：本条只在"流式预览被禁用"的平台上生效；`WT_SESSION` 下仍走原位替换，行为不变。

## 4. 验收扩展（`Test-TuiTranscriptPage.ps1`）

### 4.1 三个旧缺陷

| 缺陷 | 表现 | 后果 |
|---|---|---|
| 用 `MockSlow * 4` 固定 sleep 等回合 | 机器一忙就猜短 | `ctrl+o` 拿到的快照只有 2 行，页面像空的 |
| 只断言"第一行有底色" | 空页面/两行页面也 PASS | 真正的空页面被放过 |
| 搜索只要求 `\d+/\d+` | 空快照时 `1/1` 也 PASS | 命中数不反映内容量 |

### 4.2 现在的七个 CASE

| CASE | 断言 | 依据 |
|---|---|---|
| `TUI-MOCK-CLEAN` | 夹具零异常（`mock-errors.log` 为空） | 夹具故障必须与产品故障可区分 |
| `TUI-TRANSCRIPT-HEADER` | 首行是「按 ESC 退出」 | 帧高 off-by-one 回归（TASK176） |
| `TUI-TRANSCRIPT-CONTENT` **新增** | 屏上同时出现 `自检回复`/`notes.txt`/`round_gate`/`完成。` | 空快照再也过不了 |
| `TUI-TRANSCRIPT-COLORS` | 像素采样出 ≥3 档，且工具块在右侧边缘也是同色（满行铺底） | conhost 属性表 4bit 会量化，只能读像素 |
| `TUI-TRANSCRIPT-PARTITIONS` **新增** | 整屏内容行里 ≥3 种底色同时可见 | "分区"要能被数出来，不只是"不相等" |
| `TUI-TRANSCRIPT-INJECT-BG` **新增** | 搜索定位到「第 1 轮注入」行，其右缘底色与表头/用户/工具三档**全不相同** | 第四档存在性不该取决于当屏滚动位置 |
| `TUI-TRANSCRIPT-SEARCH` | 徽章 `N/M` 且 **M ≥ 2** | 命中数要与内容量匹配 |

等待策略改为**确定性信号**：数 `mock-requests.jsonl` 里 `/chat/completions` 的条数，
rich 场景固定四趟（工具调用 → 正文+闸门 → 闸门 → 收尾），到量后再读屏，不再猜 sleep。

### 4.3 两处"会自己变红"的断言，改法不同

**（1）`TUI-TRANSCRIPT-PARTITIONS` 只要求 ≥3，不再要求 4。**
注入行在详情页只有 1 行，视口滚到别处它就在屏幕外 —— 把它塞进"扫一屏"的断言里，
同一份代码会随滚动位置给出 4 或 3，上一版实测就出现过 `distinct=4` 与 `distinct=3` 交替。
`≥3` 保证"分区确实存在且同屏可数"，**第四档的独立性交给 `TUI-TRANSCRIPT-INJECT-BG` 单独查**。

**（2）新 CASE 用搜索定位，而不是扫屏。**
搜索栏打开时每敲一个字都会 `JumpToNearestMatch`，视口被**内容**确定性地拉到匹配行。
取样点取行右缘（x=900）：那里没有文字，也不受命中段 `Inverse` 影响，拿到的就是该行纯底色。
验完 `esc` 撤销（`Cancel()` 会清空查询并回到搜索前锚点），后续 CASE 的搜索状态不受污染。

### 4.4 夹具卫生：端口被占时必须 fail fast

排查后台任务时发现一类**会让断言打在错误夹具上**的情况：诊断跑漏下的 `mock_llm.py`
或任何外来进程占着 `:Port`，就绪探测拿到的"200"来自别人，后面的像素/内容断言全跑偏。
现在起 mock 前先做两步：

1. 清掉命令行含 `mock_llm.py <Port>` 的同类进程后，若端口**仍**被占用 → `throw` 并指名 pid/进程名（拒绝在此端口验收）；
2. 200 之后再验一条：mock 自己的日志里必须有 `listening 127.0.0.1:<Port>` 行 —— 只有它才证明"应答的是本次启动的这个夹具"。

攻击验证（留存做法）：用 `python -m http.server` 语义的 dummy 监听占住 `:18270`，再以 `-Port 18270` 跑套件：

```
throw 端口 :18270 被外来进程占用（pid=17896 name=python.exe）…
退出码 1，CASE PASS 行数 0
```

即"端口被占"表现为**明确的启动失败**，而不是带着假 PASS 往下跑。

## 5. 诊断探针（留存）

`ReplShell.BuildTranscriptSnapshot` 里加了 `JCC_TUI_TRANSCRIPT_TRACE=1` 门控的落盘探针：
把当前消息项序列（类型 / 投影行数 / 首行摘要）写到 `transcript-items.trace`。
它是本轮唯一能证明"正文其实在，只是被追加到轮末"的手段 —— 单测构造不出这个序列，
截图只能看到"少了东西"。生产路径默认不执行，`IOException`/`UnauthorizedAccessException` 一律吞掉
（探针不得影响主流程）。

复现方式：

```bash
JCC_TUI_TRANSCRIPT_TRACE=1 python -I non_deliverables_tools/scripts/tui_acceptance/tui_driver.py launch ...
# ctrl+o 之后读 artifacts/bin/JoinCode/Debug/net10.0/transcript-items.trace
```

## 6. 证据

| 类型 | 内容 |
|---|---|
| 单测 | `NativeTui.Tests` 3426 全绿（含 +5 调色板门禁、+3 回合顺序门禁） |
| 全套件 | `Run-Acceptance.ps1 -NoGif -WithTui` → **PASS=76 FAIL=0 SKIP=0**（`20261205-214239/summary.md`） |
| 攻击面 | `attack_cli` 27 PASS / 0 FAIL（含上轮疑似受干扰的 `CONC-10proc`，本轮同环境复跑 **PASS** → 定性为环境干扰，非回归） |
| 攻击面（新增） | 外来进程占 `:18270` → 套件 `-Port 18270` 退出码 1、`CASE … PASS` 行数 **0**、报 `被外来进程占用（pid=… name=python.exe）` |
| 真机 | `Test-TuiTranscriptPage.ps1` **7/7 PASS**，截图 `.xxx/logs/acceptance/20261205-214553/TUI-TRANSCRIPT-COLORS/transcript.png` |
| 像素 | 表头 `12,12,12` / 用户 `55,55,55` / 工具块 `46,82,76` x7 行 / 注入 `92,66,100` x1 行（`INJECT-BG` 定位到 row=18 复验一致） |
| 顺序 | 截图可见：`❯ please read notes` → 正文(Markdown) → `📎 第 1 轮注入`(紫) → `● Read` → 青绿工具块 |
| trace | 修复前 `MarkdownMessageItem` 在末位；修复后紧随 `UserMessageItem` |

## 7. 未解决问题（如实登记）

| 项 | 现状 | 说明 |
|---|---|---|
| `Core.Tests.Prompts.SystemPromptSectionSnapshotTests.RenderedSections_MatchGoldenSnapshot` | FAIL（首个差异偏移 24） | `git status` 显示 `modules/cognition/` 无任何改动 → 与本轮无关，属该分支既有失败（多半是黄金快照的换行/编码差异）。未擅自改黄金文件 |
| 折叠态注入项在详情页只占 1 行 | 设计取舍 | `ctrl+o` 不展开系统提示词（两万字会把会话淹掉），要看全文走 `/prompt`。本轮未改语义，仅在文档明确 |
| conhost 无流式预览 | 平台取舍 | 换来的是不 yank 视口；代价是正文整轮落定才出现（已修顺序，未改时机） |
| Diff 红绿详情页真机取证 | 缺 | mock 场景不含 patch，目前仅单测覆盖（TASK176 §7 已登记） |
| 注入项折叠态只占 1 行导致"分区只有一条" | 观感偏弱 | 详情页里紫块只有 1 行高，看着像高亮行而非"区块"。要改需动 TASK145 的 `Expanded` 语义（是否让 ctrl+o 无条件展开系统提示词），属产品决策，留待确认后做 |
