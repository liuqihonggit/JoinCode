# TASK146 — 鼠标交互面真机验收与工具输出展开保全文修复
<!-- TASK-STATUS
status: implemented
evidence: PR#769
updated: 2026-12-06
-->


> 目的：把 TASK142 遗留的「鼠标交互面未覆盖」用真实 ConPTY 鼠标序列验收补齐；
> 验收中暴露「点击工具结果展开后无新增行」缺陷，按 TDD（红→绿）修复。

## 一、验收链路

| 环节 | 工具 | 说明 |
|------|------|------|
| 确定性内容源 | `DeepSeek.MockServer` + 脚本回合 | 回合 1 触发 `read README.md`（limit 20），回合 2/3 文本回答；真实工具执行非 mock |
| 真机驱动 | ConPTY（`winpty.PtyProcess`）+ SGR 鼠标注入 | 120×40；`\x1b[<35;X;YM` Move / `\x1b[<0;X;YM` Press / `\x1b[<32;X;YM` Drag / `\x1b[<0;X;Ym` Release |
| 屏幕取证 | `pyte` 重放 | 文本 + 字符属性（`underscore` hover 下划线 / `reverse` 选区反色） |
| 脚本 | `.xxx/task146_capture.py` | 产物 `.xxx/task146-mouse/` |

坐标标定：inline 模式的 SGR 行号经 `TerminalViewportProbe` 换算；脚本按「Move 扫描 → 下划线命中的 pyte 行」实测标定发送行，
不假设固定偏移（本机实测 SGR 行 = pyte 行 + 1，即 1-based 直映）。

## 二、验收结果（全部 PASS）

| 交互面 | 结论 | 证据 |
|--------|------|------|
| hover 注入提示词项 → 摘要行下划线 | ✅ | `hover_on.txt`（`\x1b[4m` 下划线序列 + pyte `underscore` 属性）；移出后清除 |
| 点击第 1 轮注入项 → 打开的详情即系统提示词正文 | ✅ | `prompt1_detail.txt` 顶部 `交互式AI助手`；`q` 返回主屏 |
| 点击工具结果行 → 原地展开隐藏行 | ✅ | `tool_expanded.txt` 出现 `Engineering rules`（折叠态不可见） |
| 再次点击工具结果行 → 收起 | ✅ | 标记消失、折叠提示恢复 |
| 拖拽选区 → 拖拽中反色高亮 | ✅ | `selection_drag.txt`（pyte `reverse` 属性覆盖选中 cells） |
| Release → 复制到系统剪贴板（读回校验） | ✅ | `clipboard.txt`；验收前备份/验收后恢复剪贴板 |
| 两轮注入项并存 + 第 2 轮 hover / 点击 | ✅ | `round2_main.txt` 同时含第 1/2 轮；`prompt2_detail.txt` |

> 覆盖口径：TASK142 清单中的「hover/点击展开、选区」为鼠标通道，本轮真机全量覆盖；
> 「unread divider」依赖滚动分屏、「message actions」依赖键盘消息光标，均非鼠标注入面，本轮不纳入（见 §五）。

## 三、验收中发现的缺陷（已修复）

### 缺陷：工具结果点击展开无新增行（数据在 bridge 投影层被截断）

- **现象（真机）**：`read README.md`（40+ 行）结果折叠态显示 16 行 + `… +16 lines (ctrl+o)`；
  点击行原地展开后仅折叠提示消失，**没有任何新增行**——展开对用户无效果。
- **根因**：`BridgeEventConsumer.ProjectRawOutput` / `InProcessEventConsumer.ProjectRawOutput`（双端镜像）
  把结果原文按 `ToolResultRawOutputLimit = MAX_LINES_TO_SHOW(3) × wrapWidth(80) × 4 = 960` 字符**截断后**作为
  `raw_output` 下发；该公式在基准（`terminal.ts`）里只是「3 行渲染前缀」的计算预算，数据本体仍全量保留；
  本仓误把它当数据上限，TUI `ToolResultItem` 因此不持有全量数据，展开无内容可显示。
- **命中证据**：原始流 `stream.bin` 内不存在 `Engineering rules`（UI 从未收到该文本）；展开态仅少一行提示。
- **修复**：
  - 数据上限提升为 `64K` 字符（覆盖常见 read/grep 输出；仍防 64MB dump 撑爆事件链/渲染管线）；
  - 超上限时在尾部追加一行注记 `… (输出超出 64K 字符上限，已截断)`，展开页诚实告知数据缺失；
  - `hiddenLines` 口径改为「存量内容行数 − 3 预览」（展开可达行数），不再用全文估算（旧估算会让展开名不副实）。
- **红测试**（两镜像同构）：
  - `OnToolEnd_ReadOutputBeyondLegacyRenderBudget_KeepsFullRawOutput`（40 行/约 2.4KB → `rawOutput` 必须等于全文）；
  - `OnToolEnd_HugeMultiLineResult_PreTruncatedToLimit`（122KB → 64K 前缀 + 尾注记；`hiddenLines = 存量行 − 3`）。
- **绿验证**：`Host.Tests` 12/12、`NativeTui.Host.Tests` 15/15 定向通过；全量回归见 §四。
- **真机复验**：修复后点击展开出现 `Engineering rules`，再点收起恢复（见 `tool_expanded.txt`）。

## 四、回归

| 套件 | 结果 |
|------|------|
| `NativeTui.Tests` | 3380/3380 通过 |
| `NativeTui.Host.Tests` | 184/184 通过 |
| `Host.Tests` | 1444/1444 通过 |
| `jcc` Debug 构建 | 0 警告 0 错误 |

## 五、已知局限（本轮不做）

1. **宽字符选区投影空格**：选区文本经 `SelectionScreen` 逐 cell 投影，CJK 的 SpacerTail 占位变成空格，
   复制结果为 `第 一 轮` 形态（`ReplShell` 注释已声明该已知局限）。验收已按去空格归一校验。
2. **unread divider**：依赖滚动分屏状态，非鼠标注入面。
3. **message actions bar**：依赖键盘消息光标（↑↓）选中消息项，非鼠标注入面。

## 六、四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `BridgeEventConsumer.ProjectRawOutput`（64K 上限 + 尾注记 + 展开口径 hiddenLines） | `tool_result` 事件 JSON → TUI/GUI bridge | ✅ | ✅ ADR 0080 真机：`tool_expanded.txt` 点击展开出现隐藏行 |
| `InProcessEventConsumer.ProjectRawOutput`（镜像） | `BridgeEvent.ToolResult` → `ReplBridgeDriver` → `ToolResultItem` | ✅ | ✅ 同上（jcc.exe 进程内链路即本路径） |
| `ToolResultItem.ToggleExpand` + 命中注册（既有） | `ReplShell.TryDispatchHitTestClick`（`tool-result:` 前缀） | ✅ | ✅ SGR 点击展开/收起往返 |
| `PromptContextItem` hover/点击（TASK145 既有） | `ReplShell.HandleMouseEvent` Move/Press 分派 | ✅ | ✅ `hover_on.txt` + `prompt1_detail.txt` + 第 2 轮同验 |
| `SelectionState` + `CopySelectionIfSettled`（既有） | 鼠标 Press/Drag/Release → `IClipboardService.SetTextAsync` | ✅ | ✅ `selection_drag.txt` + 剪贴板读回 |

<!-- 🤖 Auto Decision: 2026-11-28 -->
<!-- 决策: ToolResultRawOutputLimit 取 64K（而非 1MB 或维持 960） -->
<!-- 原因: 64K 覆盖常见 read/grep 输出全量；事件链/渲染管线的极端 dump 防护仍在；1MB 会让 2000 行级展开的 Screen 内存与 NDJSON 事件过大 -->
<!-- 替代方案: 保留 960 + 点击时向引擎请求全文（需新增 bridge 往返协议，复杂度高，本轮不做） -->
<!-- 验证: 双镜像红→绿测试 + jcc 真机点击展开取证 ✅ -->

<!-- 🤖 Auto Decision: 2026-11-28 -->
<!-- 决策: hiddenLines 改为「存量内容行数 − 3」而非「全文估算行数 − 3」 -->
<!-- 原因: 超 64K 截断后全文估算会让折叠提示声称可展开的行数大于实际存量，展开名不副实；提示口径必须与可达数据一致 -->
<!-- 替代方案: 保留估算 + 展开页显示「实际仅保留前 N 行」（提示与内容两处口径分裂，不采用） -->
<!-- 验证: 红测试断言 hiddenLines == storedLines - 3 ✅ -->