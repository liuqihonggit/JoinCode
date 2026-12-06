# TASK142 — TUI 视觉验收与工具输出缩进修复
<!-- TASK-STATUS
status: implemented
evidence: PR#772
updated: 2026-12-06
-->


> 目的：不再只靠单元测试判断 TUI，改以**真实终端（Windows Terminal + ConPTY）取景**为准，逐项复核视觉面；
> 对真实终端暴露的缺陷先红测试后修复。

## 一、取证链路（可复现）

| 环节 | 工具 | 说明 |
|------|------|------|
| 确定性内容源 | `OpenAI.MockServer`（Debug 产物）+ 脚本回合 | `--config <json> --port 9911`，回合内容由 `scripted_turns` 指定，避免真实模型不确定性 |
| 真机取景器 | Windows Terminal + UIA `TextPattern` | 按窗口句柄定位终端文本元素读取字符（不截图猜字），脚本 `.xxx/tui-visual/read-win-text.ps1` |
| 自动取景器 | ConPTY + pyte | `.xxx/tui-visual/term.py`：以 pyte 重建屏幕，断言列宽/属性/分隔线 |
| 运行隔离 | `JCC_APP_DATA_FOLDER` 独立目录 | 直连模式需 `JCC_ENDPOINT` + `JCC_ALLOW_DIRECT_FALLBACK=1`；`JCC_ROUND_GATE=off` 避免轮次闸门内耗脚本回合 |

## 二、验收矩阵（本轮结果）

| 视觉面 | 结论 | 证据 |
|--------|------|------|
| 启动横幅 / provider 行 / 工作目录行 | ✅ | `fix2-boot.txt`：`openai/gpt-4o · API 按量计费` + `D:\project\w4` |
| 输入框上下分隔线整宽 | ✅ | 120 列下两行 `─` 均 120 宽（`fix2-boot.txt`） |
| 首次注入摘要行（📎 … 点击展开） | ✅ | 同帧内出现且不越界 |
| Markdown 标题/列表/代码块 | ✅ | 前轮取证 `C-markdown-final.txt`，中文注释与缩进保留 |
| Markdown 表格（方框对齐 + 中文列宽） | ✅ | `wt-table2.txt`：`┌─┬─┐ / ├─┼─┤` 闭合，表头居中，全角列宽对齐 |
| emoji 渲染（👍 🎉 👨‍👩‍👧‍👦 ❤） | ✅（历史回合内容） | `wt-turn1.txt`；输入路径见缺陷 B |
| 长段落折行 + 悬挂缩进 | ✅ | `wt-turn2.txt`：续行 2 空格缩进，行首无残字 |
| 工具卡折叠（20 行 + `… +N lines (ctrl+o)`） | ✅ | `wt-turn3b.txt` |
| 工具输出制表缩进 | ✅（修复后） | `wt-tabs-fixed2.txt`、ConPTY `fix_probe`：`1    public class Demo {` / 二级 8 空格 |
| 窄屏缩放（79 列） | ✅ | `wt-narrow.txt`：分隔线与内容同为 79 列 |
| ctrl+l 刷新界面（内容保留、重绘） | ✅ | `A10-ctrl-l.txt`：执行后历史保留，语义为刷新而非清屏（勘正旧表述） |
| 思考块摘要行（`∴ 思考 · ctrl+o 展开推理`） | ✅（修复后） | DeepSeek mock（`reasoning_content`）真实 WT：`C3-think.txt` 摘要行 + 正文；`C3-expand.txt` / `shot-C3-expand.png` 转录内推理全文。修复前同配置整块消失（缺陷 C） |
| 429/500 错误卡 | ✅（TASK147 补齐；TASK149 补重试动画） | 连续 500 脚本回合逐个消耗 HTTP 层重试 + `JCC_DISABLE_RETRY=1` 跳过 QueryEngine 叠加重试，最终错误卡 `查询执行失败: … HTTP 500`；超时路径 `Retrying in 1s (1/3)` spinner 真机取证（TASK149） |
| 错误卡（HTTP 400，正文截断 + `...`） | ✅ | `B6-error400c2.txt` / `shot-B-error400c.png`：`● 查询执行失败: [LLM.StreamingChatCompletion] HTTP 400: {` + JSON 正文截断 |
| 权限确认模态（bash） | ✅ | `B1-permission.txt` / `shot-B-permission.png`：`Tool use` / `Bash` / `Do you want to proceed?` / `❯ 1. Yes` / `2. Yes, and don't ask again` / `3. No` / `Esc to cancel · ctrl+e 解释 · Tab 修改说明`；spinner `✶ Jitterbugging… (bash 剩余 112s)`、footer `esc 打断` |
| 权限允许后 bash 执行与折叠 | ✅ | `B2-after-allow.txt`：目录清单 3 行 + `… +8 lines (ctrl+o)` |
| bash mode 边框/提示符 | ✅ | `A2-bash-mode.txt`：空输入按 `!` → 提示符 `❯`→`!`；Esc 恢复 |
| 命令菜单（`/` 触发，中文描述 + 无匹配态） | ✅ | `A3-command-menu2.txt`、`A16-after-menu-esc.txt`：`/add-dir`、`/advisor`、`/agents`…；输入 `abcPaste` 显示「无匹配命令」 |
| `/help` 全量面板 | ✅ | `A5-help.txt`：约 118 行命令清单，底部整宽分隔线与 footer 完整 |
| ctrl+o 全屏 transcript | ✅ | `A8-transcript.txt`、`C3-expand.txt`：头部 `详细转录 · ctrl+o 切换 · ↑↓ 滚动 · / 搜索 · q 退出`，历史回合 + 思考全文；`q` 退出 |
| 多行粘贴 chip | ✅ | `shot-A4.png`、`A17-multiline-paste2.txt`：5 行粘贴 → `[Pasted text #1 +4 lines]` |
| QuickOpen（ctrl+shift+p） | ✅ 真实进程 | ConPTY 直喂 kitty CSI-u `ESC[112;6u`（parser 的双通道之一）到真实 `jcc.exe`：弹「快速打开」+ `❯ 输入以搜索文件…` + `.git/LICENSE/AGENTS.md…` + `… 及 12 项` + `↑↓ 导航 · enter 打开 · esc 关闭`（`Q-kitty-2seg.txt`）。WT 内该键仍被终端命令面板抢占；TASK147 复验过滤 `agents` 命中 `AGENTS.md`（`quickopen.txt`） |
| GlobalSearch（ctrl+shift+f） | ✅ 真实进程 | 同通道 `ESC[102;6u`：弹「全局搜索」；输入 `MessageRenderer` 后真实 rg 命中 `文件:行号 + 行文本`，列表 `… 还有 92 条+`，footer `↑↓ 导航 · enter 定位 · esc 关闭`（`G1-globalsearch.txt` / `G2-results.txt`）。TASK147 复验查询「鼠标交互面真机验收」命中 `docs\proposed\task\TASK146-鼠标交互面真机验收与工具保全文修复.md`（`globalsearch.txt`） |
| 工具卡鼠标点击展开 | ✅ 真实 WT | 物理鼠标点击折叠行后，`… +8 lines` 消失并展开全部 11 行（含 `Directory.Build.props`、表格 `| ExitCode | Success | Duration |`、json 块），`M10-click-sweep.txt` / `shot-M10-expanded.png` |
| 选区拖拽高亮 + 复制 | ✅ 真实 WT（修复后） | `SendInput` 相对位移拖拽（按住左键 20 步）→ 选区反色可见（`shot-MD8-selection.png`），Release 即复制；整行选择剪贴板得到 `● 默认回复。`（`shot-MD10-cjkl2.png`）。修复前同操作复制结果为 `认 回 复 。`（宽字符占位空格 + 起点错位，缺陷 D） |
| message actions bar（Shift+↑） | ✅ 真实 WT + TASK147 p 段修复 | Shift+↑ 进入光标导航：选中行整块反色，footer 出现 `c 复制 · ↑↓ 导航 · esc 返回`；按 `c` 后剪贴板得到 `hello`、footer 追加「已复制全文」、Esc 退回普通输入（`shot-NAV2.png`、`NAV3-copy.txt`、`NAV4-esc.txt`）。TASK147 补齐真实链路 p 段：engine 槽位 id 归一修复后选中工具调用出现 `p 复制 path`，`c` 剪贴板读回 `D:/project/w3/README.md`（`actions_p.txt` / `actions_clipboard.txt`） |
| unread divider（`── N 条新消息 ──`） | ✅ TASK147 真机 | 可达路径（TASK109 P19 约束下）：`ctrl+B` 前台查询转后台（EndTurn→闲态）→ 滚轮上滚进入应用内浏览态（sticky=false）→ 后台完成时 `BufferIfBackgroundQuery` 异步追加系统通知条目 → `── 1 条新消息 ──` 挂载（`unread_divider.txt`，含 `后台查询 q-… 已结束`）；滚回底部（ScrollTop ≥ MaxScroll 退出浏览）后清除（`unread_cleared.txt`）。注意：inline 模式并非「滚动全交终端原生 scrollback」—— 滚轮会进入应用内浏览态并翻转 sticky，故 divider 有真实入口 |
| 鼠标交互面汇总（TASK146 + TASK147） | ✅ | TASK146 ConPTY SGR 注入：工具卡 hover/点击展开、注入项 hover/点击（下划线属性取证 `hover_on.txt`）、选区高亮与复制全 PASS。TASK147 补齐 QuickOpen/GlobalSearch/消息操作条/unread divider/429-500 错误卡 — 见 `TASK146-…保全文修复.md`、`TASK147-TASK142全遗留真机验收与主参数映射槽位归一.md`。本轮 WT 物理鼠标复核注入项 hover 下划线通过（`hover-expand.png`）。 |

## 三、缺陷与修复

### 缺陷 A（已修复）：工具输出制表符塌陷

- **现象（真实终端）**：`read` 含 `\t` 的文件，行号与正文粘连 `1public class Demo {`，两级缩进全部消失。
- **根因**：`Screen.WriteText` 把 `'\t'` 当零宽跳过（`RuneWidth.Of('\t') = 0`），而工具输出/补丁行从未展开制表符。
- **修复**：`MessageRenderer.ExpandTabs`（4 空格，对齐 `PastedContentTracker.ExpandTabs` 既有口径），在工具输出行、工具错误行、diff 行、错误正文、工具调用参数、思考正文统一展开；`SplitRawOutput` / `SplitErrorLines` 构造期展开。
- **验证**：红测试 `RawOutput_WithTabs_ExpandsToFourSpaces`（修复前实际值 `1public class Demo {`）→ 绿；真实 WT 复核见 `wt-tabs-fixed2.txt`。

### 缺陷 B（平台边界，已定位不可在应用层恢复）：非 BMP 输入变 U+FFFD

- **现象**：WT 剪贴板粘贴 `👍测试`，输入框与 `transcript.jsonl` 均落 `��测试`（1 个 emoji → 2 个 U+FFFD）。
- **字节级证据**：`RawStdinPump` 临时打点显示 stdin 收到 `EF BF BD EF BF BD E6 B5 8B E8 AF 95`，即 **U+FFFD 在进入进程之前**已被替换；应用 UTF-8 解码器行为正确。
- **结论**：Windows Terminal → ConPTY 的粘贴/按键文本转换把 UTF-16 代理对逐半替换为 U+FFFD，属终端/ConPTY 层限制；当前 Windows 主机走 `RawStdinPump`（VT stdin），应用侧无法还原。
- **顺带加固（非本条修复）**：`Win32InputPump`（ReadConsoleInput 通道，`KEY_EVENT.UnicodeChar` 为单码元）新增 `SurrogatePairAccumulator`，把「高代理 + 低代理」两条记录合成完整字符再派发；`ReplShell` 的 `Char` 分支拒绝孤立代理、成对时整串插入。该通道当前未被宿主选用，但作为既有回退路径语义已正确。
- **可行的产品化方向（未实施，待决策）**：Windows 下改用 `Win32InputPump` 读取原始 KEY_EVENT（可保住代理对），代价是需自行实现粘贴分行/括号粘贴语义。

### 缺陷 C（已修复）：思考时长 0ms 时摘要行整块消失

- **现象（真实终端）**：DeepSeek mock 流式返回 `reasoning_content`，`ctrl+o` 转录里能看到推理全文，但默认视图只有正文，没有 `∴ 思考` 摘要行——用户没有任何「有思考可展开」的入口。
- **根因**：`InProcessEventConsumer` 以墙钟差结算 `ThinkingDurationMs`；mock/极快响应下思考与正文在同一毫秒内到达，时长结算为 `0`。`AssistantMessageItem` 的可见性与高度都只看 `thinkingDurationMs > 0`，于是 CoT 非空却被判为「无思考」。
- **修复**：可见性判据改为 `!thinkingRedacted && (thinkingDurationMs > 0 || thinkingContent 非空)`（新增私有 `HasThinkingSummary`，`MeasureHeight` 与 `Render` 共用），保证「有内容必有入口」。
- **验证**：先红测试 `AssistantMessageItem_ThinkingContentWithoutDuration_StillRendersSummary`（修复前 `MeasureHeight` 实际 2、期望 3）→ 绿；真实 WT 复核 `C3-think.txt` 出现 `∴ 思考 · ctrl+o 展开推理`，`C3-expand.txt` 转录可见推理全文。

### 缺陷 D（已修复）：CJK 选区复制插入占位空格、起点按字符索引错位

- **现象（真实终端）**：选中 `● 默认回复。` 整行，剪贴板得到 `认 回 复 。`——每个汉字后多一个空格，且选区起点比鼠标落点晚一个字符。
- **根因**：选区维护的是 **cell 网格坐标**，而文本提取走 `FrontLineAt`：它把宽字符的 SpacerTail 占位 cell 投影成空格，再按「列号 = 字符索引」裁剪。CJK 每字占 2 cell，于是列号与字符索引逐字漂移，复制文本每个宽字符后夹一个空格。
- **修复**：`SelectionScreen` 新增可选 `CellAt`（`SelectionCellCharAt`）cell 级文本源；`GetSelectedText` 在该源存在时按 cell 区间取字符、跳过 `'\0'` 占位后再裁尾随空白。`ReplShell.FrontCellCharAt` 把 SpacerTail / 补充平面 scalar 映射为 `'\0'`。高亮 / 命中 / 鼠标坐标本就共用 cell 网格，因此无需改动。
- **验证**：红测试 `WideCharacters_ExtractWithoutPlaceholderSpaces`（旧路径输出带空格串）→ 绿；真实 WT 复核剪贴板 `● 默认回复。`（`shot-MD10-cjkl2.png`）。

### 缺陷 E（已修复，非默认通道）：`Win32InputPump` 把拖拽/悬停移动误判为 Press/Release

- **现象**：`DecodeMouse` 未识别 `MOUSE_MOVED`（0x0001）。按住左键的移动落进按钮分支变 `Press`（选区每步重锚，永远只有 anchor 没有 focus）；松开按键的移动变 `Release`（hover 高亮的 `Move` 通道永不产生）。
- **修复**：`MOUSE_MOVED` 按键态细分——有左/右键 → `Drag`，无按键 → `Move`；滚轮/双击优先级不变。
- **验证**：红测试 `MouseMoved_WithLeftButtonDown_IsDrag`（实际 `Press`）、`MouseMoved_NoButton_IsMove`（实际 `Release`）→ 绿。当前 Windows 宿主默认走 `RawStdinPump`（VT SGR），本项属回退通道语义修正。

### GIF 动画验收（真机，2026-11-28）

**录制链路**：`.xxx/tui-visual/record-gif.ps1`（`PrintWindow(PW_RENDERFULLCONTENT=2)` 抓窗口 + `GetClientRect/ClientToScreen` 裁客户区 → WPF `GifBitmapEncoder` 多帧 → `set_gif_delay.py` 回填 GCE 延时）。抓屏不依赖窗口置顶/可见，后台被豆包窗口遮挡时仍可取证；输入侧用 `.xxx/tui-visual/wt-send.ps1`（AttachThreadInput + UIA `SetFocus` 到 TextPattern 元素，解决「粘贴生效但 Enter/方向键落到标题栏」）。产物 `tui-demo-clean.gif`（9s/8fps/5.0MB，干净 app data）。

**逐帧结论**：
- **spinner 正常**：8fps 抓到的连续帧里前缀字形在 `· ✢ ✳ ✶` 间循环、颜色同步 shimmer，文本列起点不抖动；`✳ Musing… (thinking)` → `(thought for 1s)` 的阶段切换正常。
- **输入框 / footer 无整块重绘闪烁**：原尺寸 PNG 帧差分（`pngseq-diff.ps1`）显示流式期间变化仅落在 spinner 行 `x171..256 y153..169`；输入框边框、`esc 打断` footer 像素零变化（此前 GIF 调色板导致的全宽 diff 是量化噪声，不是重绘）。
- **命令菜单选中态只重绘受影响行**：按 `↓` 时差分窗口为 `x9..563 y275..308`（相邻两行），无残影、无整块菜单重绘；选中态用 `theme.Suggestion` 前景色，未选中 `Dim`（`SuggestionBox.Render`），不是背景高亮条。
- **流式正文在 Windows conhost 上不逐字出现（平台门控，非渲染 bug）**：早先 mock 100 分片 × 20ms（服务端逐片 flush）下按秒采样 UIA 文本，T+0.8/1.5/2.2/2.8s 均为 0 个回复词，T+3.5s 一次性出现 100 词并回 idle。代码依据当时 `StreamingPreviewPolicy.ShouldAllowStreaming(reducedMotion:false, isWindows:true, wtSession:"...")` → false（为规避 conhost cursor-up 视口 yank）。该结论只适用 conhost；Windows Terminal 已另行实测无 yank，见 TASK153。
- **WT 放行逐字流式（TASK153）**：400 行 mock 逐片流式，UIA `GetVisibleRanges` 按 0.4s 采样全程为 22 行、首行 `ROW001→ROW379`、末行同步推进到 `ROW400`，无跳回顶部；流结束后稳定停在 `ROW379..ROW400` + idle footer。`StreamingPreviewPolicy` 改为「WT_SESSION 非空即放行，conhost（无 WT_SESSION）仍禁」。

### 取景器失真清单（真机验收教训）

- UIA 文本不覆盖浮层与输入态（命令菜单、输入框内容可能滞后/缺失）→ 以截图判定。
- WT 抢占 `Ctrl+Shift+P` / `Ctrl+Shift+F`，且其命令面板会吞掉后续按键 → 取景前先点标题栏聚焦，必要时 Esc 关闭浮层。
- `SendKeys("{ESC}/")` 会被 VT 解析为 Meta+`/`，Esc 必须单发、间隔后再发下一键。
- 单个 Enter 偶发丢失 → 文本与 Enter 拆成两次驱动调用补发。
- WT 内快捷键被抢占时，可改用 ConPTY 直喂 kitty CSI-u 序列（`ESC[codepoint;modifier u`）验证 TUI 真实进程；`modifier=6` 即 Ctrl+Shift。同进程的 `ESC[97u` 已验证可输入 `a`。
- UIA TextPattern 的 `FindText` 在早期 WT 版本不可用；2026-11-30 复核当前 WT 已可用（返回精确文本范围）且 `GetBoundingRectangles` 返回 `System.Windows.Rect[]`，字符定位应优先 `FindText`，失败再回退按字符偏移遍历。`TextUnit_Line` 仍会退化到整文档，不能用于逐行几何。
- 鼠标拖拽注入必须用 `SendInput` 的**相对位移**（`MOUSEEVENTF_MOVE` 逐步 dx/dy）：仅用 `SetCursorPos` 移动时，按住左键期间的 WM_MOUSEMOVE 不产生 SGR Drag 序列（真机日志只有 Press→Release，选区永远无 focus）。此前「坐标偏移 30px」的推断由此而来，实际换算正确。
- inline 模式 SGR 行换算已用临时诊断实测：`cursorY=6 windowTop=0 contentCursorRow=6 offset=0`，即当前 WT/ConPTY 视口无偏移；`screenRow = sgrRow`。点击落点差异来自像素→行取整与窗口边框，不是换算公式。

## 四、验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `MessageRenderer.ExpandTabs`（4 空格展开） | `RenderToolOutputLine` / `RenderToolErrorLine` / `RenderDiffLine` / `RenderErrorLine` / `RenderToolCall` / `RenderThinkingContent`；`MessageItems.SplitRawOutput` / `SplitErrorLines` / `ErrorMessageItem` | ✅ | ✅ 真实 WT：`wt-tabs-fixed2.txt`；ConPTY：`fix_probe` 原始帧 `1    public class Demo {` |
| `SurrogatePairAccumulator`（代理对合成） | `Win32InputPump.Drain` → `KeyPress(KeyKind.Char, 完整对)`；`ReplShell` Char 分支成对整串插入 | ✅ | ✅ 单测 `SurrogatePairAccumulatorTests`（6 例）+ `InputBuffer.InsertText` 保对；通道未启用故无真机截图 |
| 真实终端取景基建 | `.xxx/tui-visual/read-win-text.ps1`（按句柄读 UIA 文本）、`win-shot.ps1`（按 HWND 截图）、`wt-drive.ps1`（焦点/粘贴/按键/回车/回读）、`term.py`（ConPTY + pyte） | ✅ | ✅ 本轮全部帧均由此产出 |
| GIF 动画取证基建 | `.xxx/tui-visual/record-gif.ps1`（PrintWindow 客户区 → WPF 多帧 → 延时回填）、`record-png.ps1`（原尺寸帧序列）、`pngseq-diff.ps1`（逐帧差分）、`wt-send.ps1`（UIA 文本元素聚焦后发键） | ✅ | ✅ 真机 `tui-demo-clean.gif`（9s/8fps/5.0MB）+ 原尺寸 PNG 差分；spinner/菜单/流式门控三项结论见上 |
| `AssistantMessageItem.HasThinkingSummary`（时长 0 但 CoT 非空仍出摘要行） | `MeasureHeight` / `Render` / `ToggleThinking`（ctrl+o 转录展开） | ✅ | ✅ 红测试 `AssistantMessageItem_ThinkingContentWithoutDuration_StillRendersSummary` → 绿；真实 WT `C3-think.txt` + `C3-expand.txt` |
| `SelectionScreen.CellAt` + `ReplShell.FrontCellCharAt`（cell 级提取，跳过宽字符占位） | `SelectionState.GetSelectedText`（首/中/尾行全路径）；Release 即复制 | ✅ | ✅ 红测试 `WideCharacters_ExtractWithoutPlaceholderSpaces` → 绿；真实 WT 剪贴板 `● 默认回复。`（`shot-MD10-cjkl2.png`） |
| `Win32InputPump` MOUSE_MOVED 细分为 Drag/Move | `DecodeMouse` → `ReplShell.HandleMouseEvent` 选区拖拽 / hover 通道 | ✅ | ✅ 红测试 `MouseMoved_WithLeftButtonDown_IsDrag` + `MouseMoved_NoButton_IsMove` → 绿；当前默认通道为 RawStdinPump，无真机依赖 |

## 五、测试与回归

- `NativeTui.Tests`：3393 通过（当时基线；TASK160/161 后当前稳定基线为 3395。新增 3：CJK 选区提取 1 + Win32 鼠标移动细分 2；本轮另补 CJK 选区 5 例 + hover 样式 1 例）
- `NativeTui.Host.Tests`：186 通过
- `jcc.exe` Debug 构建 0 警告 0 错误

## 六、遗留

- 429/500 错误卡：500 已由 TASK147 真机取景（连续 500 脚本回合逐个消耗 HTTP 层重试 + `JCC_DISABLE_RETRY=1`，最终 `查询执行失败: … HTTP 500`，`error500.txt`）；重试动画已由 TASK149 真机取景（`Retrying in 1s (1/3)`，见 `TASK149-重试动画真机验收与Mock延迟回合.md`）—— 429 本身走 HTTP 层静默重试、不产生动画，可见的「Retrying」只在 QueryEngine 超时重试层。
- ~~QuickOpen / GlobalSearch：WT 内仍被终端命令面板/查找抢占，物理按键不可达~~ → TASK151 已真机验收：应用启用 kitty 键盘协议（`CSI >1u`，WT_SESSION 门控）+ 临时解绑 WT `ctrl+shift+p/f` 后，**物理按键**打开两个对话框并命中结果（`TASK151-WT物理快捷键与hover落点验收.md`）。
- unread divider：TASK147 已真机取景（`ctrl+B` 后台查询完成通知 + 应用内浏览态，`unread_divider.txt` / `unread_cleared.txt`）；旧结论「inline 无宿主入口」不成立 —— 滚轮进入浏览态会翻转 sticky。
- ~~hover 下划线：WT 物理鼠标取景未复核~~ → TASK151 已补 WT 真机像素差分：注入项行悬停前后变化 1380 px、移出恢复 1380 px、基线差 0（`task152-wt-hover/`）。独立复核补充：当前 WT 可用 UIA `FindText` 精确命中「点击展开」；悬停必须用 `SendInput` 相对位移，仅 `SetCursorPos` 不产生 SGR Move（`hover-expand.png` / `hover-before.png`）。
- CJK 选区词粒度已由 TASK149 修复（`SelectionScreen.CellContinuationAt` + cell 级词扫描，双击连续中文选中整段宽字符 run，真机剪贴板读回 `中文代码与英文`）；字符粒度与整行复制此前已正确。
- ~~缺陷 B 若要产品化修复，需先决策是否切换 Windows 输入通道~~ → TASK151 决策：**接受为终端层限制**（§三字节级证据显示 U+FFFD 在进入进程前的 stdin 字节里已存在，应用层无法恢复；不切换 Win32 输入通道，避免全键位/鼠标/粘贴通道回归面）。
- ~~Windows/WT 逐字流式预览被平台门控关闭~~ → TASK153 已真机验证 WT 无 cursor-up yank，`StreamingPreviewPolicy` 对 WT_SESSION 放行；conhost（无 WT_SESSION）仍禁用。
