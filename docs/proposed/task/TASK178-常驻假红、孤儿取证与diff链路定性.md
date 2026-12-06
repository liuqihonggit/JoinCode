# TASK178 — 常驻假红、孤儿取证与 diff 链路定性
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 承接：[TASK177](TASK177-分区底色可辨识度与正文顺序缺陷.md)（分区着色与真机验收补位）
> 用户要求：「先把之前没 commit 的提交了；还有什么修复的就去修复。」

提交 TASK177 的四条改动后，继续清剩下的红点。这一轮没有新功能，全部是**把不可信的红灯变成可信的红灯**：
一条是永远红的假红（会训练人忽略红灯），一条是红了也说不清原因的弱断言，一条是查了半天发现
"不是夹具缺 patch，而是链路本来就在别处"。

## 1. 提示词分段快照：一条常驻的假红

### 1.1 现象

`Core.Tests.Prompts.SystemPromptSectionSnapshotTests.RenderedSections_MatchGoldenSnapshot`
在本分支长期 FAIL，报「首个差异偏移 24」。TASK177 只登记成"疑似换行/编码差异，与本轮无关"，
没查清 —— 一条永远红着的门禁，比没有门禁更糟。

### 1.2 取证

**偏移 24 是关键线索。** 黄金快照第一行是 `### default:always:intro`，长度正好 24 ——
差异落在**行尾第一字节**，不是内容。

沿着这个线索查两侧：

| 事实 | 证据 |
|---|---|
| 仓库内（HEAD/index）黄金文件是 LF | `git show HEAD:...\|od -c` → 行尾 `\n` |
| 工作区黄金文件是 CRLF | `cat -A` → 每行 `^M$` |
| checkout 会转换行尾 | `core.autocrlf=true` + `.gitattributes` 全仓 `* text=auto` |
| 实际值被归一化成 LF | 测试里 `CaptureAll()` 末尾 `.Replace("\r\n", "\n")` |

也就是说：**只归一化了实际值，没归一化期望值**。在 Windows 上（autocrlf=true）期望值是 CRLF，
第一行行尾就对不上；在 Linux CI 上两者都是 LF，所以 CI 反而是绿的。

### 1.3 修法与取舍

改比较层，不改黄金数据：

```csharp
var expected = BclFileIO.Instance.ReadAllText(snapshotPath)
    .Replace("\r\n", "\n", StringComparison.Ordinal);
```

为什么不加 `.gitattributes` 特例：那会改变全仓库的 checkout 行为，为一个测试引入全局副作用；
而"比较两侧行尾标准一致"本来就是比较函数该保证的事。黄金文件是**内容契约**，不是字节契约。

验证：`Brain.Prompts.Tests` 全项目 **231 通过 / 0 失败**（修复前该条 FAIL）。

## 2. A3 孤儿：红了也说不清是谁

### 2.1 现象

全量套件 `Test-Lifecycle A3 FAIL`：`50 次，退出码集合=[0]，孤儿=1，lock=0`。
evidence 写死 `N/A` —— **红了也没有任何可定性的东西**。

### 2.2 两种完全相反的可能

| 可能 | 含义 | 处置 |
|---|---|---|
| 是 A3 自己的 `--version` 客户端没退 | 真泄漏 | 修产品进程收尾 |
| 是某次调用按需拉起的常驻 hub 驻留 | 测量污染 | 修判据（排除常驻服务） |

旧断言只给个数，这两种情况长得一样。于是先加取证，而不是先改判据：

- 孤儿落盘 `A3-orphans/orphans.txt`：pid、分类（命令行含 `--version` → `client`，否则 `else`）、启动时间、命令行；
- evidence 从 `N/A` 改为该文件路径；
- 判定窗口按语义修正：断言的语义是"有限时间内收尾"，不是"3 秒内收尾" → 窗口 3s 改 5s（真泄漏永不退出，5s 仍是紧上界）；
- 新增 `drain` 指标：实际清零耗时。它把"退出慢"与"不退出"分开，也能量化机器的退出延迟趋势。

### 2.3 复现统计

| 跑法 | 结果 |
|---|---|
| 全量套件（21:57 那次） | A3 FAIL，孤儿=1 |
| 单跑 Test-Lifecycle 1 次 | PASS，孤儿=0，drain=4ms |
| 单跑连跑 5 次 | 5/5 PASS，孤儿=0（累计 300 次启动，零孤儿） |

结论：**未能复现**。drain 正常是 4ms 量级，说明那次不是"退出慢一点点"，而是有一个进程在那 3 秒里
确实还活着（后来自己退了）。没有当时的命令行，无法进一步定性 —— 这正是加取证的直接理由：
下次再红，evidence 会直接给出 `client=k` 还是 `else=k`。

如实登记为**未定性**，不写成"已修"。

## 3. 夹具端口守卫（已并入 TASK177 §4.4）

诊断时发现自己的后台 mock 泄漏（bash 包装进程失败但 python 子进程仍 LISTENING）。
套件原有清扫只杀"同类进程"，挡不住外来进程占用端口时"别人的 200"冒充夹具。
现在：清完仍被占用 → fail fast 并报 pid/进程名；200 之后再验 mock 日志含 `listening 127.0.0.1:<Port>`。
并记录清扫痕迹（`swept=<pid,...>` / `swept=none`）—— 泄漏本身是证据，不该静默清掉。

## 4. diff 红绿真机取证：查清链路后重新定性

TASK176/177 都把「Diff 分区缺真机取证」登记为缺口，理由是"mock 场景不含 patch"。这轮把链路查清了：

```
引擎工具结果 StructuredPatchHunk[]
  → BridgeEvent.ToolResult(summary, patch, ...)          （InProcessEventConsumer / BridgeEventConsumer）
  → ToolResultItem(Summary, Patch, RawOutput, ...)       （ReplBridgeDriver.ApplyToolResult）
  → TranscriptLines.DiffLines → DiffAdded / DiffRemoved  （分区着色）
```

结论修正：**不是渲染层缺能力，也不是 mock 无法表达** —— 真实路径完全能承载 patch，
只是默认 `rich` 场景只调 `read` 与 `round_gate`，这两个工具不产生 patch。

所以这条缺口的正确下一步很小：给 mock 加一个 `scenario=diff`（调用 `edit` 让引擎真的返 patch），
新增一条独立 CASE 只在该场景下跑。**独立场景而非改 rich**：rich 的四趟编排被现有 7 条 CASE 依赖，
混进来会把 7 条一起变成不稳定断言。

本轮未实现（属于新验收入口而非缺陷修复），登记于此，避免下次又从头查一遍链路。

> **已由 TASK179 兑现**：`mock_llm.py scenario=diff` + `Test-TuiTranscriptDiff.ps1`（5 条 CASE 全绿）。

## 5. 本轮提交

| 提交 | 内容 |
|---|---|
| `feat: TUI 展开块与详情页按来源铺满行底色` | 分区着色数据结构 + 调色 + 两个门禁测试 |
| `fix: 无流式预览时正文被追加到轮末，详情页首行被顶出视口` | 顺序缺陷 + 帧高 off-by-one |
| `test: 转录页真机验收补位并加夹具端口守卫` | 7 条 CASE + 驱动器 + mock + 端口守卫 |
| `docs: 补齐 TUI 验收脚本留存与分区着色三轮记录` | TASK175/176/177 |
| `fix: 提示词快照比对两侧统一行尾，消除 Windows 上的常驻假红` | 本文 §1 |
| `test: 生命周期孤儿留证并量化退出排空耗时` | 本文 §2 |

终验：`Run-Acceptance.ps1 -NoGif -WithTui` → **PASS=76 FAIL=0 SKIP=0**
（`20261205-220556/summary.md`，含 A3 改动后的首次全量；attack 27 PASS / 0 FAIL）。

## 6. 未解决

| 项 | 状态 | 说明 |
|---|---|---|
| A3 孤儿=1 | 未定性 | 300 次启动未复现；已加分类取证，下次红即可定性 |
| diff 真机取证 | **已补（TASK179）** | `scenario=diff` + 独立套件，5 条 CASE 首跑全绿；色相 129°/350° |
| 注入项折叠态只占 1 行 | 待决策 | 是否让 ctrl+o 无条件展开系统提示词，属产品语义（TASK177 §7） |
| 改动未 push | 待确认 | 6 个提交在本地分支 |
