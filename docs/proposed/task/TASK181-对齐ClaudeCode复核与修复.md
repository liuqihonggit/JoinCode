# TASK181 对齐 Claude Code：复核 TASK180、修正文重复 / 制表符 / 翻页键
<!-- TASK-STATUS
status: implemented
evidence: PR#879
updated: 2026-12-06
-->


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

### 3.1 截图依赖 ffmpeg 已迁到机器级共享目录

真机验收的截图（`wt_driver.py shot`）与像素比对（`img_diff.py`）都要 ffmpeg，
而且**必须是带 gdigrab 的构建**。历史上工程内 `.xxx/tools/` 同时躺着两份：

| 位置 | 版本 | gdigrab | 结论 |
|---|---|---|---|
| `.xxx/tools/ffmpeg/bin/ffmpeg.exe`（61 MB） | 4.1（2018） | **无** | 截图必失败（`Unknown input format: gdigrab`） |
| `.xxx/tools/ffmpeg-gyan/ffmpeg.exe`（110 MB） | 9.1 essentials | 有 | 可用 |

`os.walk` 的遍历顺序不保证，选到哪一份是运气 —— 这是"偶发截图失败"的真正来源。
现统一迁到 **`D:\tools\ffmpeg\bin\`**（`ffmpeg.exe` + `ffprobe.exe`，已加进用户 PATH
并设为 `JCC_FFMPEG`），三处解析按同一顺序：`JCC_FFMPEG` → 共享绝对路径
→ PATH → 工程内 `.xxx/tools`（兼容）。缺 gdigrab 的 4.1 构建**已删除**——
留着只会成为下一次"选错二进制"的隐患（真需要时按本文的 gyan.dev 链接重下即可）。

为什么脚本里要写死共享绝对路径而不只靠 PATH：长驻进程（IDE / 已经开着的终端）
的环境块不会因为 `setx` 就刷新，`subprocess` 继承的是旧环境 —— 只靠 PATH 会在
"刚配好却还是找不到"上浪费时间。

## 4. D4 / D5 的处置（已定性，不再挂"待拍板"）

### 4.1 D5 引擎注入块冒充文件内容 —— 已修（显示层分层）

**现象**：详情页把 `<system-reminder>…</system-reminder>` 和文件内容铺在同一块青绿底色里，
读者会以为文件里就写着"This file may be malware…"。来源是 `FileToolHandlers` 的
`MalwareReminder`（与 `MemoryFreshnessNote` / `OutputInterventionPrompts` 同形态）——
它 `Append` 到**喂给模型的结果文本**里，模型需要它，但它是引擎注入，不是文件内容。

**为什么能直接修，不用再拍板**：这不是"保真 vs 降噪"的取舍，而是**显示错误**——
把 A 的东西画成 B 的样子。保真约定（TASK145/176）要求"不丢内容"，不要求"不标来源"。

**修法**：新增 `EngineInjection`（逐行标记 + 剥标签 + 边界文案），两个投影点接入：

| 落点 | 行为 |
|---|---|
| 详情页 `TranscriptLines.OutputBlockLines` | 注入段切出 → 一行标注 `… 引擎注入提示 N 行（给模型的说明，非文件内容）` + 正文走新种类 `TranscriptLineKind.Injection`（dim、无卡片底） |
| 主屏 `ToolResultItem.RenderOutputRows` | 注入行只 dim（`_injectedRows` 逐行标记），**不删字**；主屏展开态本就在看"全部"，不再插标注行以免改高度 |

一个字都没从喂给模型的文本里删；`RawOutput` 原样保留（导出/复制路径不变）。

### 4.2 D4 注入项折叠 1 行 —— 不对齐（保留）

claude 没有"每轮注入可回看"这个概念（它的 system prompt 在 UI 里根本拿不到），
所以这里没有"参考实现的行为"可对齐。jcc 的 `📎 第 N 轮注入 · 提示词 20184 字符 · 工具 10 个`
是 TASK145 的透明性能力，**折叠是它的前提**：两万字系统提示词铺屏会把对话流彻底冲掉。
展开态给全文（可滚动、可搜索）正是这个功能的目的。

结论：不是差异项，是 jcc 独有能力；不修，也不再登记为缺陷。

## 5. 验收补充（D5）

| 层 | 用例 | 锁什么 |
|---|---|---|
| 单测 | `EngineInjectionTests.MarkLines_*`（3 条） | 只标标签之间；无标签不误标；未闭合按到文末处理 |
| 单测 | `BodyLines_DropsTagLines_KeepsContent` / `..._InlineTags_StripsThem` | 剥标签但正文一字不丢 |
| 单测 | `ProjectLines_ReadWithReminder_SeparatesInjectionFromFileContent` | 注入段自成一类 + 有边界标注 + 文件内容仍是 ToolResult |
| 单测 | `ProjectLines_PlainOutput_StaysToolResultOnly` | 无注入时零回归 |
| 单测 | `Render_InjectionRow_HasNoCardBackground` | 注入行不吃工具结果卡片底色 |

## 6. 像素类验收的两个取证前提（这次踩到，已修工具链）

这两条都不是产品缺陷，是**取证方法**的缺陷——但它们会产生看起来完全像产品缺陷的红灯，
值得写下来。

### 6.1 抓屏前必须真的拿到前台，只设 TOPMOST 不够

`wt_driver.py shot` 原来只做 `SetWindowPos(HWND_TOPMOST, SWP_NOACTIVATE)` 就直接
`gdigrab` 抓窗口矩形。实测：浏览器窗口正处前台时，**DWM 仍然把它画在终端之上**，
抓出来的图右半屏是浏览器 —— 于是 `TUI-PARITY-PAGE-KEYS` 报
`PgUp 回位误差 50.6%`，而实际视口已经精确回到顶部。

修法：抢焦点（`force_focus`，带 `GetForegroundWindow` 校验）→ 再叠 TOPMOST →
复验前台，最多三轮；仍失败则**拒绝出图**（`exit 1`）而不是产出一张不可信的截图。
另外 `rect` 改成抬升之后再取——还原/最大化会改尺寸，早取会按旧矩形裁切。

### 6.2 回顶用命名键 `home`，不要 `type "g"`

`wt_driver.py` 的 `keys` 只认命名键，字母得走 `type`。但 `type` 是"把字打进窗口"，
输入框拿到焦点时 `g` 就变成正文被吃掉。实测一次：`g` 失效 → 基线落在半途 →
`PgUp` 明明回到了轮首却报 `48.7%` 误差（`top.png` 从 `3 status: draft` 起，
`pgup-back.png` 从 `please read then edit notes` 起）。

修法：`home` 走 `KeyKind.Home` → 直接落到轮首，与焦点在哪无关；连发两次做幂等。

修完后连跑：`down=0.665,up=0`（PgDn 差 66.5% / PgUp 误差 0%），5/5 PASS。
