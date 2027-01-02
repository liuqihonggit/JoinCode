# TASK422 — TUI 留白/呼吸感专项（统一间距栅格 + 9 个 Spacing 开关）

- 状态：已完成
- 日期：2027-01-02
- 对应条例：ADR 0241 第十三条（UI 变更须真机截图验收）/ 第二十五条（行为变更须说明）；ADR 0080（真机验收）；ADR 0194（测试只守关键点）
- 关联：TASK420（PR #1244，TUI 美学优化 20 开关，已合入 main）、TASK419（宽屏主列限宽居中）、TASK418（补全列表/输入框会话区体验）

## 1. 背景与目标

用户接手 PR #1244 后的反馈：「整体很好，尤其符号美化，但做 TUI 时没有间隙，很多元素贴边了」。分析旧真机截图（`.xxx/shots/rec-probe-slash.png`、`rec-probe-chat2.png`）与源码确认贴边主因：

- 主对话列全出血：`ReplView` 走 `ConversationColumnLayout.Resolve`，普通终端列数 `XOffset=0`、`Width=cols`，消息与输入框首列直接贴屏幕左缘；
- 输入框内部无左右内边距：`❯` 与正文贴着主列第 0 列，顶/底分隔线紧贴边框；
- 输入框与补全列表/页脚无上下间距：输入框顶边线紧贴消息、底边线紧贴页脚，建议区夹在中间无呼吸行；
- 消息项之间零间隔；banner 底与正文之间无留白；对话框/帮助面板标题与内容只有 1 个前导空格；transcript 与工作区面板全出血。

目标：建立统一间距规范/栅格（主列 gutter + 各组间距 token），覆盖 Banner、消息区、工具调用/diff/思考态、输入框、补全列表、选择器/对话框、HelpPanel、页脚、Markdown、宽屏 `MaxConversationWidth` 主列、工作区分栏与窄屏退化；新增视觉/间距**全部继续走 `TuiParam` 开关**（可单独回退 0 回到旧全出血），不改变既有 20 个开关默认行为。

## 2. 决策

| 项 | 选择 | 依据 |
|---|---|---|
| 留白门面 | 新建 `native_tui/src/NativeTui.Core/repl/TuiSpacing.cs`（namespace `NativeTui.Core.Repl`），9 个 `Spacing.*` 参数追加到 `native_tui/resources/tui_params.yml` 末尾；属性非缓存、每次读 `TuiParams.GetInt`，越界钳制到安全区间 | 与既有 `TuiParam` 消费链一致；运行期环境变量覆盖即时生效；不破坏既有参数顺序与测试 |
| 栅格约定 | 主对话列左右各留 `Spacing.PageGutterX` 列（默认 2）；页脚/操作条内部文字锚点仍保持在屏幕左缘 2 列（`FooterInsetFromColumn = max(0, 2 - PageGutterX)`）；消息区、输入框、补全列表、排队/后台/帮助面板、页脚共用同一主列矩形 | 一个竖向对齐线贯穿全屏；宽屏居中时主列在限宽内再扣 gutter，与 `Layout.MaxConversationWidth` 正交 |
| 窄屏退化 | `EffectivePageGutterX(cols)`：`cols < 24` 归零；`24 ≤ cols < 60` 至多 1 列；`≥ 60` 用 `PageGutterX` | 小终端不因留白挤掉内容；既有 20 列/40 列 golden 的列位变化有明确公式 |
| 零值回退 | 全部 token 置 0 时各消费点回到 TASK422 前旧布局（逐字节回退由新增/既有 scope 归零用例守） | 满足「新视觉可单独回退」硬约束 |
| 间距分配 | 输入框上下新增留白行 `InputGapY`（默认 1）：上方叠在既有消息区-tail 间隔上，下方插在输入框与补全列表/footer 之间；补全列表前后再各 1 行；消息项间 `BlockGap` 额外空行；banner 底 `BannerBottomGap`；Markdown 顶层块间 `MarkdownBlockGap`（默认 1 与既有空 1 行一致）；对话框内部 `DialogPaddingX` | 原贴边处最小成本补齐；默认值与既有结构尽量兼容（Markdown 默认等价旧观感） |
| 边框线语义 | 输入框顶/底分隔线始终占满主列整框宽度（`BorderPainter.DrawRule/DrawFull` 不受内部 padding 影响）；`ContentPaddingX` 只内缩文本/光标/模式标签右缘 | 保留「整条 ━ 边框」的既有视觉特征；模式标签（plan/bash）右缘随 padding 内收 1 列不压右界 |
| 真机证据 | 复用 `.xxx/wt_rec418.py` 的 WT 窗口控制与 `mock_418_demo.py`（rich），新建 `.xxx/wt_rec422.py` 录制两段真机 GIF（均属 scratch 不入库） | 与 TASK418/420 验收链路一致；真实 Windows Terminal + SendInput + ffmpeg gdigrab |

### 2.1 新增 `Spacing.*` 参数（9 个，均 int，越界钳制）

| 参数 | 默认 | 作用 |
|---|---|---|
| `Spacing.PageGutterX` | 2 | 主对话列左右留白列数（0 = 旧全出血；`<24` 列归零、`<60` 列至多 1） |
| `Spacing.BlockGap` | 1 | 消息项之间额外空行数（`ScrollBox.ItemGap`） |
| `Spacing.BannerBottomGap` | 1 | 启动 banner 底部留白行数（计入 `BannerItem.MeasureHeight`） |
| `Spacing.InputPaddingX` | 1 | 输入框内部左右 padding 列数（round 圆角档另加边框侧列 1） |
| `Spacing.InputGapY` | 1 | 输入框上下各新增留白行数（下方插在输入框与补全/页脚之间，上方叠既有间隔） |
| `Spacing.SuggestionPaddingX` | 1 | 补全列表内部左右 padding 列数 |
| `Spacing.SuggestionPaddingY` | 1 | 补全列表上下 padding 行数（计入 `MeasureHeight`） |
| `Spacing.DialogPaddingX` | 1 | 选择器/对话框/帮助面板内部左右 padding 列数 |
| `Spacing.MarkdownBlockGap` | 1 | Markdown 顶层块间空行数（默认 1 = 既有空 1 行） |

## 3. 改动明细

### 3.1 共享间距门面与核心布局（主代理）

- **`TuiSpacing.cs`（新增）**：9 个 token 属性 + `EffectivePageGutterX(cols)` + `FooterInsetFromColumn`。
- **`ConversationColumnLayout.cs`**：保留 3 参 `Resolve(columns, maxWidth, hasWorkspacePane)` 旧口径（gutter=0，既有纯函数单测不变）；新增 4 参 `Resolve(..., gutterX)`：`cols==0` 返回 `(0,0,false)`；不居中时 `X=gutter, W=max(1, cols-2*gutter)`；触发居中时限宽内扣 gutter：`W=max(1, maxWidth-2*gutter)`、`X=max(gutter, (cols-W)/2)`。`Resolve(columns, hasWorkspacePane)` 传入 `TuiSpacing.EffectivePageGutterX(columns)`。
- **`PromptInputBox.cs`**：新增 `ContentPaddingX => TuiSpacing.InputPaddingX + (round ? 1 : 0)` 与 `SideColumns`；`InputLayout.For` 的 `Pad`、`PromptCol`、`TextCol`、`RightBound`、`ContentCols` 统一由 pad 推导；模式标签右缘 `frame.Right - pad - labelWidth`；折行宽扣 `2*ContentPaddingX`。
- **`ScrollBox.cs`**：新增 `ItemGap`（默认 0，零破坏）；`MeasureContentHeight` 与 `Render` 的内容高均加 `gap*(n-1)`；项推进 `itemTop = itemBottom + (i < len-1 ? gap : 0)`；渲染帧高不含 gap，命中 rect 不覆盖留白行。
- **`ReplView.cs`**：`SyncMessageSpacing()` 把 `BlockGap` 同步到 `Messages.ItemGap`；新增 `ChromeHeight(width, footerHeight)` 与 `RenderChrome` 布局链同源（footer → actions → suggestions（前后各 gap）→ 输入框（前 gap）→ queue → background → help → 消息区尾 +1+gap）；`MeasureContentHeight`/`TailHeightOf`/`InputCursorPos` 走同一公式；`InputCursorPos` 列位加 `ContentPaddingX`、折行宽扣 `2*ContentPaddingX`；`RenderChrome` 重写 footer/actions 的 inset 与 suggestions/input 间距；`MainXOffset(cols)` 分栏时取 `EffectivePageGutterX(WorkspaceRenderer.MainWidthFor(cols))`，否则 `Resolve(cols,false).XOffset`。
- **`RenderController.cs`**：全屏光标列基准加 `PromptInputBox.ContentPaddingX`。
- **`native_tui/resources/tui_params.yml`**：追加 9 个 `Spacing.*` int 参数（CRLF 保持）。

### 3.2 蜂群并行改造（4 组子代理只改源码/测试、不编译、不写 git）

| 组 | 改动文件 | 行为 |
|---|---|---|
| A 补全列表 | `SuggestionBox.cs` | `padX`：图标/名称/描述/溢出提示右移 `padX`，右界收至 `frame.Right-padX`；焦点行背景条仍铺满 frame 全宽；`padY`：`MeasureHeight = 2*padY + min(count, MaxVisible) + overflow(+1)`，内容从 `frame.Y+padY` 起 |
| B 首屏 + Markdown | `BannerItem.cs`、`MarkdownLayout.cs` | banner 高度 = `TopMargin + contentHeight + TuiSpacing.BannerBottomGap`（渲染留白行不画字）；Markdown 顶层块间插 `MarkdownBlockGap` 空行（`gapBetweenBlocks=false` 子块不受影响） |
| C 对话框/选择器/帮助 | `MessageRenderer.Ui.cs`、`QuickOpenDialog.cs`、`SessionPickerDialog.cs`、`GlobalSearchDialog.cs`、`HelpPanel.cs` | 新增 `DialogPadX` 门面 + `Model*` helper 内缩/右界收窄（`Permission*` 未动）；四选择器与 HelpPanel 接 `DialogPaddingX`；`ModelPickerDialog.cs` 零改动 |
| D transcript + 工作区 | `TranscriptRenderer.cs`、`WorkspaceRenderer.cs` | transcript `g = EffectivePageGutterX(screen.Cols)`：首行/右对齐/行文本/高亮/选区列位从 g 起、`rightBound=Cols-g`，底色与选区只铺 `g..Cols-g`，footer 起始列 `max(g,2)`，g=0 逐字节回退；工作区面板右界 `Cols-1-(PageGutterX>0?1:0)` |

### 3.3 测试改动

- **新增 4 个测试文件，共 39 个 Fact**：
  - `repl/suggestions/SuggestionSpacing422Tests.cs`（8）：补全列表 padX/padY、焦点背景条仍满宽、pad=0 回退；
  - `repl/SpacingBannerMarkdown422Tests.cs`（13）：banner 底留白高度/渲染、Markdown 顶层块间空行与嵌套块不叠加、参数 0 回退；
  - `repl/PickerDialogSpacing422Tests.cs`（11）：QuickOpen/ModelPicker 默认内缩、长路径不触右界、pad=0 旧列位、焦点样式列位；
  - `repl/TranscriptWorkspaceSpacing422Tests.cs`（7）：transcript 留白/选区/搜索高亮/工作区右界与 g=0 逐字节回退。
- **既有测试更新（均因默认留白改变列位/行位/高度公式，测试意图不变）**：
  - 采用「scope 内钉 token=0 保留旧 golden 断言」：`SuggestionBoxTests`、`SuggestPolish418Tests`、`BannerItemTests`、`InputBanner418Tests`（钉 `BannerBottomGap=0`、`InputPaddingX=0`）、`ReferenceSceneTests`（已钉 `JCC_NO_BANNER_MARGIN=1`、`INFOICONS=0`，新增钉 `PageGutterX/BlockGap/BannerBottomGap/InputPaddingX/InputGapY=0` 使 80×24 approved 快照保持旧布局逐字节不变）。
  - 按新默认几何更新断言：`ReplComponentTests`（PromptInputBox 边线满框宽 + 文本列 pad）、`InputPromptMultilineRenderTests`、`WideCharRenderTests`（折行宽扣 2*pad）、`FailurePlaceholderTests`、`InlineFrameOverlapTests`、`HitTestWiringTests`、`ActionsReplViewMountTests`、`RendererEnhancementsTests`（Compact 布局 + 模式标签右缘内收）、`BackgroundTaskPanelTests`、`ListUnreadDividerTests`、`SpinnerItemTests`、`StartupLineRetireTests`、`MouseWiringTests`、`ReplShellResizeTests`、`SwarmGroupItemTests`（点击行改为从 `LastRenderedFrames` 按引用取渲染帧推导，不再依赖固定行号）、`ReplViewTests`（13 个整屏 golden 按新 chrome 公式与列位更新）、`WideConversationCenterLayoutTests`（7 个宽屏/窄屏/边界用例：160 居中 22/116，80→2/76，120→2/116，渲染列位与命中坐标同步）、`BridgeTurnOrderTests`（期望 kinds 对齐既有工具聚合路由 `CollapsedToolGroupItem`，与留白无关，属 main 既有漂移，已注释说明）、`ExportDialogTests`/`IdleReturnDialogTests`/`BackgroundTaskDetailDialogTests`/`SubagentGroupTests`/`DialogQuickOpenRenderTests`/`GlobalSearchDialogTests`/`SessionPickerItemRowTests`/`ModelPickerTests`/`ModelPickerEffortTests`/`PickerHighlight418Tests`/`TranscriptStylingTests`/`EngineInjectionTests`/`TuiTranscriptSelectAndWorkspaceTests`（对话框/transcript 列位随 `DialogPaddingX`/gutter 平移）。

## 4. 验证

- `NativeTui.Tests` 全量 → **3916/3916 通过**（含本任务新增 39 个 Fact；原 main 基线 3877）。
- `NativeTui.Markdown.Tests` → **50/50 通过**；`NativeTui.Host.Tests` → **211/211 通过**；`Composition.Tests`（`StatuslineCommandTest` 过滤）→ **27/27 通过**。
- `dotnet build native_tui/tests/NativeTui.Tests/NativeTui.Tests.csproj -c Debug --no-restore` → 0 警告 0 错误；`dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore` → 0 警告 0 错误。
- `Sync-OrgReferenceDocs.py` 再生 `docs/reference/params.md`（新增 9 个 `Spacing.*` 开关）；`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py` 通过；`docs/README.md` task 计数 277 → 278。
- `pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -IncludeUntracked` → 按需编译 2 个项目（NativeTui.Core / NativeTui.Tests）通过。
- `gates_parallel.py` 全量 54 项 → **54 通过 / 0 红 / 0 超时**；`Verify-NullForgivingBudget.py` 同步基线：`MouseWiringTests.cs` 去掉本轮新增的 null-forgiving 后计数 15 → 14（基线随减，生产代码 0 处）。

## 5. 真机验收（Windows Terminal + 真机录制动图）

环境：Windows Terminal Preview（Campbell 深色），120×36，窗口矩形 `(403, 203, 1115×628)`；mock 端点 `.xxx/mock_418_demo.py 34567 rich`；脚本 `.xxx/wt_rec422.py`（复用 `wt_rec418.py` 的 launch/录屏/GIF 函数，验收 scratch 不入库）。

| 场景 | 动图 / 录像 | 观察（抽帧逐张核对） |
|---|---|---|
| 留白主流程 | `.xxx/shots/task422-spacing.gif`（MP4 26.0s / GIF 8fps，900px 宽） | ① 首屏：banner 底部与输入框之间留白成立；输入框顶/底 ━ 线自主列左右 gutter=2 起止（左右各 2 列空白），`❯` 与占位文字距左框 1 列内 padding，文本行上下与边框有呼吸；footer 仍锚定屏幕左缘 2 列不贴边。② 输入 `/`：补全列表左右各缩进 1 列、上下各 1 行 padding，「还有 81 条」提示不贴右边；焦点行 `SelectionBg` 背景条铺满主列内区（gutter 内满宽，不越入左右留白），图标列/名称列对齐。③ `demo` 回合：消息项之间多 1 行空行，工具调用/闸门块与正文不再贴在一起；底部输入框与 footer 之间保留 1 行间隔；页脚块条/费用行正常。 |
| 选择器/帮助留白 | `.xxx/shots/task422-dialogs.gif`（MP4 16.0s / GIF 8fps，900px 宽） | ① `/model`：焦点行 `SelectionBg` 铺满主列内区，标题「选择模型」/副标题/选项行/底部 `Enter 确认 · Esc 退出` 距左右框各缩进 1 列，编号与名称列对齐不贴边。② `/help`：`/help` 回显条横跨主列内区；帮助标题与各 `/命令` 行自主列左缘 gutter=2 起，右侧不溢出，底部输入框/padding/footer 间距保持。 |

- 抽帧证据：`.xxx/shots/frames422/sp-1.png`（首屏留白）、`sp-4.6.png`（补全列表 padding）、`sp-16.png`（回合消息项间距）、`dlg-2.8.png`（模型选择器）、`dlg-9.png`（帮助面板）。
- 微调结论：真机观察默认值（gutter=2 / 各项 1 行 1 列）已达到呼吸感且不挤压 120×36 内容；未再调整默认值，亦未发现需要修复的新渲染缺陷。

## 6. 风险与回退

- 所有新增留白均由 9 个 `Spacing.*` 开关控制；设 `0` 逐项回退到 TASK422 前旧布局（新增/既有 scope 归零用例守护）。
- 既有 20 个 TASK420 开关默认行为未改；`tui_params.yml` 仅在末尾追加，不重排既有参数。
- 窄屏（`<24` / `<60` 列）自动退化 gutter，不牺牲小终端可用宽度。
- 测试进程内环境变量为进程级全局：本次多个 scope 用例（新/旧）通过 `SetEnvironmentVariable` 归零或切档，极端并发下可能互相影响（既有测试模式如此）；全量串行/正常调度下 3916 全绿。

## 7. 真机缺陷后修 — Shift+Tab 无法切换权限模式（2027-01-02）

用户真机反馈：WT 下按 Shift+Tab 权限模式完全不变，质疑此前验收未覆盖该快捷键。

### 7.1 真机复现与终端字节证据

- 真机环境同 §5（WT 120×36，`JCC_PERMISSION_MODE=bypass`，mock 34567 rich），脚本 `.xxx/task422_shift_tab.py`（复用 `wt_rec418.py`，SendInput 注入 `VK_SHIFT down → VK_TAB down/up → VK_SHIFT up`）。
- 修复前：初始 footer `⏵⏵ 全放行 已开启（shift+tab 切换）`、输入框右上角 `-bypass-`；连按 Shift+Tab 两次后画面仍为 `全放行`/`-bypass-`（`.xxx/shots/shift-before-initial.png`、`.xxx/shots/shift-before-after2.png`）。
- 原始字节探针（WT + `ESC[>1u` kitty flags=1，`.xxx/probe_vt.py` / `.xxx/run_vt_probe.py`）：Shift+Tab 实际到达 stdin 的序列为 **`ESC[9;130u`**（mod=130 → mod-1 bits 含 bit0 Shift），普通 Tab 为 `\t`；传统非 kitty 路径才是 `ESC[Z`。因此此前单测用 `ESC[Z`/ConsoleKey 假输入全绿，但真机 kitty 路径失效。

### 7.2 根因链路

1. `Program.cs` Windows 恒用 `RawStdinPump`；`WT_SESSION` 非空 → 启用 kitty 键盘协议 `ESC[>1u`。
2. `KeyPressKittyParser.BuildCodepointKey` 对 codepoint 9 直接返回 `KeyKind.Tab + Shift=true`，未归一到 `BackTab`（`ESC[Z` 路径与 `ConsoleKeyAdapter` 均已归一，唯独 kitty 漏了）。
3. 空闲态：`Tab+Shift` 无任何分支处理被吞；补全激活态：`HandleSuggestionKey` 各 `case KeyKind.Tab` 无修饰守卫，会被当成 Tab 接受补全；权限确认挂起态：`DialogController` 的 `Tab` 分支要求 `Shift:false`，同样不命中；`TryHandleBasicEditingKey` 只有 `case KeyKind.BackTab` 才调 `CyclePermissionMode`。权限模式循环器与引擎回执链本身正常（`PermissionModeCycler.Next` / `permission_mode_changed` 既有测试通过，修复后真机整轮循环正常；`/permissions` 是规则管理命令，不是模式循环入口）。

### 7.3 修复改动

| 文件 | 改动 |
|---|---|
| `native_tui/src/NativeTui.Core/repl/KeyPressKittyParser.cs` | `BuildCodepointKey` case 9：`shift=true` 归一到 `KeyKind.BackTab`（保留 Ctrl/Meta/Shift 位）；注释记录 WT `CSI 9;130u` 真机形态 |
| `native_tui/src/NativeTui.Core/repl/InputController.cs` | `HandleKeyPress` 入口兜底把 `Tab+Shift` 归一为 `BackTab`；`TryHandleModeKey` 接入键位表 `KeybindingAction.ChatCycleMode`（默认 `shift+tab`，用户可改绑/解绑）驱动 `host.CyclePermissionMode()`，并移除 `TryHandleBasicEditingKey` 的硬编码 BackTab 分支 |
| `native_tui/tests/NativeTui.Tests/repl/KittyProtocolParserTests.cs` | 旧 `KittyShiftTab_ParsesAsTabWithShift` 改为 Theory：`ESC[9;2u` 与真机 `ESC[9;130u` 都断言归一为 `BackTab + Shift` |
| `native_tui/tests/NativeTui.Tests/repl/PermissionShiftTabRegressionTests.cs`（新增） | 7 个用例：经 `RawStdinPump.FeedBytesForTest` 原始字节全链，覆盖 `ESC[Z`/`CSI 9;2u`/`CSI 9;130u` 空闲态、`/` 斜杠补全激活态（不被 Tab 接受、保留输入并切模式）、回合忙态、权限确认对话框挂起态（转发 ModeCycleRequested 不误切输入框）、以及 auto→plan→ask→bypass→unattended→auto 整轮与引擎回执后 footer 渲染文案/输入框模式标签同步 |
| `docs/implemented/adr/engineering_ci_test/0080-manual-exe-testing-guide.md` | 新增「TUI 关键快捷键真机必测清单」：Shift+Tab 权限切换、`/`、`?`、Esc、Enter、Ctrl+C/Ctrl+D/Resize 的真机操作与通过标准；记录 WT kitty 原始字节探针教训 |

### 7.4 验证与真机证据

- `dotnet build native_tui/tests/NativeTui.Tests -c Debug --no-restore`、`dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore` → 0 警告 0 错误。
- 新增回归 + 解析/权限/补全相关过滤集 220 通过；`NativeTui.Tests` 全量 **3924 通过**（原 3916 + 新增 7 + Kitty Theory 净增 1）。
- 真机修复后录像：`.xxx/shots/task422-shift-tab.gif`（MP4 `task422-shift-tab.mp4`，8fps/900px，18s，带 topmost pin），连续 Shift+Tab 观察：`bypass → unattended → auto → plan → ask →（输入 / 补全激活中按 Shift+Tab）bypass（输入仍为 /，补全未接受）→ Esc → unattended`，footer 模式文案与输入框右上角标签 `-bypass-/-unattended-/-plan-/-ask-` 同步变化。
- 抽帧证据：`.xxx/shots/frames-shift/st-2.9.png`（无人值守）、`st-5.9.png`（计划模式）、`st-10.7.png`（补全激活时按 Shift+Tab 切到 bypass 且输入 `/` 未被接受）、`st-1.2/4.4/7.4/12.7.png`（初始 bypass/auto/ask/再切 unattended）。
- 验收清单已补入 ADR 0080（见 §7.3），后续 TUI 快捷键/交互改动必须按该表真机逐项验证。
## 8. CI 偶发失败治理（Host.Tests Console 全局态竞争）

PR #1246 CI 的 `unit-tests / Unit - apps-tools` 分片出现偶发红：`CompactCommandTests.Execute_WithMessageList_Should_Return_Continue` 与 `TerminalHelperRealOutTests` 在 `System.IO.StringWriter.Write` 抛异常，重跑后随机换成另一条；本地 `Host.Tests` 1663 条全量及单条均不能稳定复现。

### 8.1 根因

- xUnit 默认 `CollectionPerClass`：不同测试类并行。`Console.SetOut`/`TerminalHelper.SetOut` 改写的是**进程级** `Console.Out`。
- `[Collection("ConsoleOutput")]` 只保证集合内部串行，不会阻止未标记测试类与它并行；测试在 `try/finally` 中把 `Console.Out` 重定向到 `StringWriter` 并 `Dispose`，并行窗口内其他写 Console 的测试（如 `CompactCommand` 调 `TerminalHelper.WriteLine`）写入已释放 writer → `StringWriter.Write` 偶发异常。
- 审计发现 `TerminalHelperRealOutTests`（与 `ExitCommandTests` 同文件但类级 attribute 不继承）、`RewindCommandTests`（`Console.SetOut`）、`NonInteractivePromptStepTests`（`Console.SetIn`）未标记集合；且 `ConsoleOutputCollectionDefinition` 未设 `DisableParallelization = true`，故已标记集合仍与全量并行测试重叠。

### 8.2 修复（纵深防御）

- `test/unit/host.tests/chat_commands/hands/ExecuteCommandTests.cs`：`[CollectionDefinition("ConsoleOutput", DisableParallelization = true)]`，让 ConsoleOutput 集合与其他所有 collection 隔离执行（整程序集不关并行，不影响普通测试吞吐）。
- 补齐未标记类：`TerminalHelperRealOutTests`、`RewindCommandTests`、`NonInteractivePromptStepTests` 加 `[Collection("ConsoleOutput")]`。
- 新增护栏测试 `test/unit/host.tests/cli/ConsoleOutputSerializationGuardTests.cs`（24 条）：反射断言集合定义 `DisableParallelization = true`，且 23 个 console 改写测试类全部入集合，防后续新增测试漏标。
- `non_deliverables_tools/scripts/ci-test-shards.sh` 重试策略加固：默认最多 3 次重试（总 4 次尝试），重试前按 `5s / 15s / 30s` 指数退避（原为立即重跑 1 次）；每次尝试独立 `.retryN.log/.rc` 保留证据；全失败仍判真红并打印最终证据；`SHARD_RETRY_MAX` / `SHARD_RETRY_DELAYS` 可覆盖，`SHARD_RETRY=0` 仍可关闭。

### 8.3 验证

- `Host.Tests` 全量：**1663/1663 通过**（含新增护栏 24 条）。
- `bash -n non_deliverables_tools/scripts/ci-test-shards.sh` 通过；假 dotnet 冒烟验证「前两次失败、第 3 次通过」输出 `[RETRY 1/3] → [RETRY 2/3] → [FLAKY]` 且退出码 0。
- 复跑 NativeTui.Tests / Markdown / Host / StatuslineCommandTest 与 `gates_parallel.py` 全量门禁（见最终汇报）。
