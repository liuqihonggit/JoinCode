# TASK181 对齐 Claude Code：复核 TASK180、修正文重复 / 制表符 / 翻页键

> 触发：用户「PR 已经合了，继续对齐你分析到的内容」。TASK180 列了 D1–D8，
> 但其中**三条是拿旧二进制比出来的**——先复核，再修真的，最后把结论锁进验收。

## 1. 复核：三条结论是"旧二进制现象"，不是产品缺陷

TASK180 的对比窗口用的是 `C:\Users\54076\bin\jcc.d\dev\jcc.exe`，写时间 **12-04 21:30**；
而详情页分区着色（`TranscriptRenderer.StyleFor` / `TranscriptLines` 带 kind 投影）是
**12-05 22:21** 的 #876（`7d599ab08`）才合的。也就是说那次对比看到的详情页，是**还没有分区着色**的版本。

| TASK180 结论 | 复核结果（当前构建，同 mock/同窗口） | 判定 |
|---|---|---|
| D1 详细模式丢 diff 着色 | 详情页 `+`/`-` 行仍是整行深绿/深红（`34,92,43` / `122,41,54`） | **撤回**：旧二进制现象 |
| D3 展开区无底色 | 工具结果 / 每轮注入各是整行铺底卡片（青绿 / 暖紫），与主屏同一视觉语汇 | **撤回**：早已交付 |
| D2 正文重复 | 仍在：轮首一条"三段拼接"的正文 + 下面按段各一条 | **成立**（真缺陷，见 §2.1） |
| D6 行号粘连 `1TODO` | 仍在：`ToolResultItem` 的 `\t` 在详情页逐格写屏时零宽被跳过 | **成立**（见 §2.2） |
| D8 PgUp 无效 | 仍在：转录键位表没有 PageUp/PageDown | **成立**（见 §2.3） |
| D7 底栏信息缺失 | claude **主屏**底栏也只有 `? for shortcuts`；详情页脚 jcc 是 `详细转录 · ctrl+o 切换 · ↑↓ 滚动 · / 搜索 · q 退出`，信息量等价甚至更多 | **撤回**：误读 |
| D4 注入项折叠 1 行 / D5 system-reminder 泄漏 | 未动（产品语义决策，等拍板） | 保留 |

**根因教训**：验收结论一旦建立在旧二进制上，后面所有"修复"都在治不存在的病。
新增守卫 `Assert-ExeFresh`（`Acceptance.Common.ps1`）：exe 写时间早于 `native_tui/src` 任一源文件就
**直接抛错**，三个 TUI 套件启动时都调用它。宁可红在起点，也不要红/绿在错的对象上。

## 2. 三处真缺陷与修复

### 2.1 正文被投影两次（P1）

**现象**：详情页顶部一份"三段拼接"的正文，下面按段又各一份（主屏同源）。

**取证**（`JCC_TUI_TRANSCRIPT_TRACE=1` 落盘的 `transcript-items.trace`）：

```
UserMessageItem      1  ❯ please read then edit notes
MarkdownMessageItem  6  ● 我先读一下 notes.txt，再改一行。读到了 notes.txt，先看一…   ← 聚合（全文）
PromptContextItem    1  📎 第 1 轮注入 · 提示词 20184 字符 · 工具 10 个
AssistantMessageItem 1  ● 我先读一下 notes.txt，再改一行。                          ← 第 1 段
ToolCallItem         1  ● Read(notes.txt)
ToolResultItem       7    ⎿  1TABTODO: wire retry budget
AssistantMessageItem 7  ● 读到了 notes.txt，先看一眼结构：                          ← 第 2 段
...
AssistantMessageItem 4  ● 已修改 notes.txt，上方补丁块里绿色是新增、红色是删除。      ← 第 3 段
```

**链路**（Windows Terminal 才走得到，conhost 被 `StreamingPreviewPolicy` 关掉逐字流式）：

1. 引擎逐字下发 `token_delta` → 驱动建 `StreamingTextItem` 原地追加；
2. 每次 `tool_call` 到达，驱动把当前流式项**定格**成 `AssistantMessageItem`（TASK069 B-4，防止跨工具追加错位）；
3. 回合收尾，引擎再发**一条** `AssistantMessage`，文本 = 本回合全部增量的拼接；
4. 此时没有活动流式项，走 TASK177 的 `InsertAtTurnStart` → 在轮首再落一条 → 同一段正文第二遍。

事件侧确认（临时插桩，已移除）：整回合只有 **1** 条 `assistant_message`（`len=114`、`md=True`），
其余文本全部经 `token_delta` 上屏 —— 所以聚合消息与各段**同源**，不是引擎发了两份内容。

**修复**（`ReplBridgeDriver`）：记 `_turnSegments`（本轮被定格的段）。聚合消息到达时若段存在，
先把尾段落（最后一次工具之后仍在流式项里的那段）定格，再**丢弃聚合消息**：

```csharp
case BridgeEvent.AssistantMessage(...):
    CloseActiveToolGroup();
    if (FoldAggregateIntoStreamedBody()) { break; }   // 段在场：正文已经按原顺序上屏
```

选"丢聚合"而不是"用聚合覆盖各段"：覆盖会把整段正文搬到第一次工具调用之前，
阅读顺序从"我说一句→读→再说一句"退化成"全说完→再干所有活"；而 claude 是穿插的。
代价：分段项是纯文本（`AssistantMessageItem`），富文本（表格/代码块）在流式路径落定后不保真 ——
与修复前"分段也是纯文本 + 顶部多一份富文本"相比，信息不丢、重复消失。

### 2.2 详情页制表符零宽 → 行号粘连（P3）

主屏 `MessageRenderer.ExpandTabs` 把 `\t` 展开成 4 空格；详情页这条链路没有，
而详情页是**逐格绝对定位写屏**，`\t` 直接跳过。于是 Read 结果渲染成
`⎿  1TODO: wire retry budget`。修复放在 `TranscriptLines.Wrap`（详情页所有行的必经漏斗，
进入建快照与 `Rewrap` 都走它），展开后再折行，避免"先折后展开"把行撑超宽。

### 2.3 详情页不认 PgUp/PgDn（P3）

`KeyPressParser` 早已产出 `PageUp/PageDown`，但 `TranscriptController.TryScroll` 没接，
键落到宿主后也没有滚动上下文 —— 真机表现为连按 PgUp 画面逐像素不变（TASK180 §4）。
按 claude 语义接成整屏翻页（与 `ctrl+b/f`、空格同量）。

## 3. 验收：把这次的结论锁成门禁

| 层 | 用例 | 锁什么 |
|---|---|---|
| 单测 | `BridgeTurnOrderTests.AssistantText_WithStreamedSegments_DoesNotDuplicateBody` | 聚合消息不得额外成项；正文保持工具间穿插顺序 |
| 单测 | `..._AggregateFold_KeepsTrailingSegment` | 丢聚合不能连带丢掉最后一段 |
| 单测 | `..._NoSegments_AggregateStillLands` | conhost（无流式）路径仍走 TASK177 落轮首 |
| 单测 | `StreamingItemToolBoundaryTests`（改判） | 旧断言把重复登记为"协议粒度限制"，现在锁"无重复" |
| 单测 | `TranscriptWrapTests.Wrap_ExpandsTabsToFourSpaces` / `...BeforeWrappingToWidth` | 制表符 4 空格且折行不超宽 |
| 单测 | `TranscriptControllerKeyRoutingTests`（pageup/pagedown 移出未消费表） | 两键被消费且滚动量 = 整屏 |
| 真机 | `Test-TuiStreamingParity.ps1`（新，4 CASE） | WT 里跑完整流式链路：正文唯一标记出现 1 次、`1    TODO` 有分隔、PgDn 画面变化 ≥2% 且 PgUp 回位误差 <5% |
| 真机 | `Test-TuiTranscriptPage.ps1`（7 CASE） | 详情页内容/分区/注入/搜索回归 |
| 真机 | `Test-TuiTranscriptDiff.ps1`（5 CASE） | diff 红绿分区回归 |

`Test-TuiStreamingParity.ps1` 的断言不看屏幕文字，看**文件**：宿主在
`JCC_TUI_TRANSCRIPT_TRACE=1` 时把详情页**最终上屏行**落到 `<install>/transcript-lines.txt`
（本轮给探针补的落盘面）。理由见 TASK179 §7 —— 往终端写中文不可测，读侧不受限。
PgUp/PgDn 只能看画面，用 `img_diff.py` 逐像素比（滚动必然改变画面，不滚则逐像素相同），
并加了反向 PgUp 回位，锁的是**方向**而不是"有变化"。

跑法：

```powershell
# 单套
pwsh -NoProfile -File non_deliverables_tools/scripts/acceptance/Test-TuiStreamingParity.ps1
# 全量（含三套 TUI）
pwsh -NoProfile -File non_deliverables_tools/scripts/acceptance/Run-Acceptance.ps1 -NoGif -WithTui
```

## 4. 仍待拍板

- **D4** 注入项折叠态只占 1 行（展开后才见两万字提示词全文）—— 是否默认展开前 N 行。
- **D5** `system-reminder` 原样渲染进正文（claude 不显示）—— 显示层剥离属产品语义。
