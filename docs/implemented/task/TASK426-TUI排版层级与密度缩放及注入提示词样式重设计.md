# TASK426 — TUI 排版层级（Typographic Hierarchy）、Ctrl+滚轮界面密度与注入提示词样式重设计

- 状态：已完成
- 日期：2027-01-03
- 对应条例：ADR 0241 第十三条（UI 变更须真机截图验收）/ 第二十五条（行为变更须说明）；ADR 0080（真机验收与关键快捷键必测清单）；ADR 0194（测试只守关键点）
- 关联：TASK423（PR #1247，窄屏长文本折行收口，已合入 main）、TASK422（TUI 留白/呼吸感专项）、TASK420（TUI 美学 20 开关）、TASK418（补全列表/输入框会话区体验）

## 1. 背景与目标

本轮围绕 TUI 的阅读层次与密度控制做三项改进，三者同属“不伪造字号、只用 ANSI 能力与留白栅格建立层级”的范围：

1. **Windows Terminal Ctrl+鼠标滚轮探针与密度方案**：先确认真机行为再决定实现，不猜测终端是否会原生缩放字体；若 WT 把事件转发给应用，则在应用层提供会话级界面密度档位（统一缩放既有 `TuiSpacing` 留白 token），不伪造字体大小。
2. **`PromptContextItem` 注入提示词样式重设计**：去掉 `📎` emoji，与 TUI 整体气质统一；折叠行改为“rail + 轮次标签 + 次级计数 chip + hint”分层，展开 transcript 保持每行 rail 与正文对齐，窄屏折行带悬挂缩进；同步测试、文档与真机 GIF。
3. **系统化 Typographic Hierarchy**：基于 ANSI 粗体/暗淡/斜体/语义色/下划线，覆盖 Banner、Markdown 标题/表头、用户/助手/工具/思考消息、权限/问答/选择器/对话框、输入框/footer 与工作区栏；所有新效果走 `TuiParam` 可逐项回退，默认不改变文本、宽度、折行、高度与命中测试，CJK / 60 列 / 120×36 不溢出。

约束：仓库 `D:\project\w3` 的 `w3` 分支（基线 `d09682bb4` = origin/main），不新建分支；新增源码/测试须 UTF-8 无 BOM + CRLF，不新增 null-forgiving 与未分类 const；`.xxx` 验收 scratch 不入库。

## 2. 决策

### 2.1 Ctrl+鼠标滚轮真机探针结论

- **探针方法**：`.xxx/probe_ctrl_wheel.py` 在真实 Windows Terminal 中运行原始控制台 Python 程序，开启 `ENABLE_VIRTUAL_TERMINAL_INPUT` 与鼠标上报 `\x1b[?1000h\x1b[?1002h\x1b[?1003h\x1b[?1006h\x1b[>1u`；由 `.xxx/run_ctrl_wheel_probe.py` 用 `SendInput` 发送普通滚轮与 Ctrl+滚轮。
- **原始证据**（`.xxx/ctrl_wheel_probe.log`）：
  - 键盘基线：`EVENT b'a'`；
  - 普通滚轮：`EVENT b'\x1b[<64;61;14M'` ×2、`EVENT b'\x1b[<65;61;14M'`；
  - Ctrl+滚轮：`EVENT b'\x1b[<80;61;14M'` ×2、`EVENT b'\x1b[<81;61;14M'`；
  - 控制台窗口 size 始终 `(120,30)`，前后无 `SIZE` 变化；截图 `.xxx/shots/probe-wheel-before.png` / `probe-wheel-after.png` 字体未缩放。
- **结论**：Windows Terminal 在鼠标上报开启时会把 Ctrl+滚轮以 SGR `b=80/81`（含 Ctrl 位 `0x10`）转发给应用，**不会原生缩放字体**；因此应用值得响应该事件，但终端 cell 网格不支持逐段改真实字号，只能调整内容密度（留白栅格），不伪造 Unicode 字号。
- **实现**：新增 `TuiZoom` 会话级“界面密度”档位 `-2 极紧凑 / -1 紧凑 / 0 标准 / +1 宽松 / +2 超宽松`，`Level = Clamp(BaseLevel + offset, -2, 2)`；`BaseLevel` 读 `Zoom.DensityLevel`（默认 0，可 env 覆盖），运行期偏移为进程级全局静态（`Volatile.Read/Write`，保证输入事件与渲染线程看到同一档位，不落盘）；`TuiSpacing` 九个 token 统一经 `Zoomed(value, min, max)` 叠加 `TuiZoom.DensityOffset`，标准档 0 时逐字节保持旧布局（窄屏 `EffectivePageGutterX` 退化规则不变）。`MouseController.HandleMouseEvent` 在模态路由前优先处理 `isWheel && evt.Ctrl && !evt.Shift && TuiZoom.CtrlWheelEnabled`，`Shift` 组合不缩放；`Interaction.CtrlWheelZoom=0` 时回退旧行为（Ctrl+滚轮当普通滚轮滚动/模态上下移动）。每次步进经既有通知队列提示 `界面密度 · 标准（0）` / `界面密度 · 宽松（+1）` 等。

### 2.2 注入提示词新样式

- **去掉 emoji**：折叠行与展开 header/正文均不再出现 `📎`；纯文本 `Summary` 保留 `第 {Round} 轮注入 · 提示词 {PromptChars} 字符`（有工具追加 `· 工具 {ToolCount} 个`），不改变可搜索/可复制文本子串。
- **折叠行（主屏）**：`MeasureHeight` 恒 1；富 span 从左到右依次为 rail `▎ `（`Figures.BlockquoteBar`，`theme.PromptBorder`）→ 轮次标签 `第 N 轮注入`（`TuiTypography.Strong` + `theme.Text`；非 hover 时不再继承旧 dim 基线，`Hierarchy=0` 时回退旧 dim 基线）→ `提示词 N 字符` / `工具 N 个`（Secondary + Dim）→ `约 N tokens`（Hint：Dim + Italic）→ `点击展开`（Hint，受 `ClickExpandEnabled`）。hover 时整行 Underline 不 Dim；按 `RuneWidth.OfText` 以可用宽度 `frame.Right - frame.X` 贪心装配，尾部 chip 整块丢弃、不裁半截字形：120 列全量展示，60 列保留轮次/字符/工具（数字较大时按宽度继续降级），40/32 逐级降级。
- **展开 transcript**：header 行 `▎ {Summary}`（`PromptTokens` 回填追加 `· 约 N tokens`），正文非空行统一 `  ▎ ` 前缀，空行保留裸行；折叠投影为 `▎ {Summary}` 不重复前缀、无 emoji。
- **窄屏折行悬挂缩进（真机发现并修复）**：60 列转录中 header 与正文长行折行后续行原回到 col 0。`TranscriptLines.Wrap` 新增带 `TranscriptLineKind` / `continuedPrefix` 的重载：`Prompt` 行 header 续行缩进 2 空格（对齐 `第 N 轮注入`），正文续行缩进 4 空格（对齐 rail 右侧正文）；`BuildTranscriptSnapshot` 与 `TranscriptController.Rewrap` 均按行种类调用，非 Prompt 行折行逐字节不变。

### 2.3 Typographic Hierarchy 规则

- 新增 `native_tui/src/NativeTui.Core/TuiTypography.cs`：属性 `HierarchyEnabled / DisplayTitlesEnabled / HeadingScaleEnabled / BoldEmphasisEnabled / DimSecondaryEnabled / ItalicAccentEnabled` 全部实时读 `TuiParams.GetInt`；helper `Strong / Secondary / Italic / Hint / Display / DisplayAccent / Heading / HeadingFlags / HeadingLevelOf`。所有 helper 以传入基础样式为回退：关闭或 `Hierarchy=0` 时原样返回基础样式（不叠新修饰）。
- 新增 8 个 `TuiParam`（仅追加在 `native_tui/resources/tui_params.yml` 末尾，均 int）：

| 参数 | 默认 | 作用 |
|---|---|---|
| `Typography.Hierarchy` | 1 | 排版层级总开关；0 = 全部回退 TASK423 旧样式 |
| `Typography.DisplayTitles` | 1 | Banner 品牌名与 Markdown H1 使用品牌主色 Claude + 粗体；0 = 回退默认前景 |
| `Typography.HeadingScale` | 1 | Markdown H1–H4+ 分级；0 = 旧 h1 三修饰、h2+ 仅粗体 |
| `Typography.BoldEmphasis` | 1 | 主标签/工具名/表头等粗体强调层；0 = 不加粗 |
| `Typography.DimSecondary` | 1 | 次要信息 dim 层；0 = 不压暗 |
| `Typography.ItalicAccent` | 1 | 思考态/占位提示/引用斜体辅助层；0 = 不使用斜体 |
| `Interaction.CtrlWheelZoom` | 1 | Ctrl+滚轮调整界面密度；0 = 回退旧行为（普通滚轮滚动） |
| `Zoom.DensityLevel` | 0 | 界面密度基准档位（-2..2）；运行期偏移为会话级，不改参数不落盘 |

| 区域 | 默认开启（Hierarchy=1）样式 | 回退/边界 |
|---|---|---|
| Banner 品牌 `jcc` | `TuiTypography.Display`：`Claude` 品牌色 + Bold；信息图标/版本/模型/计费/cwd `Secondary`（Dim） | `Hierarchy=0`/`DisplayTitles=0` 回退旧样式；字标、卡片、窄屏布局、文案、高度未动 |
| Markdown 标题 | H1：`Claude` + Bold + Underline（保留旧 Italic）；H2：`Suggestion` + Bold；H3：Bold；H4+：Bold + Dim；`MarkdownStyle` 追加 `Heading1..4` 位 | `HeadingScale=0` 回到旧精确 flags；`MarkdownLayout` 几何/文本/折行不变 |
| Markdown 表头/代码块 | 表头单元格叠 `Bold \| TableHeader`；代码行段加 `CodeBlock` 语义位（默认映射保持纯文本，语法高亮仍覆写） | 关闭 `BoldEmphasis` 表头不加粗；代码块视觉行为守既有测试 |
| 用户消息 | 指针 `❯`：`Strong` + `Suggestion` 强调色；正文仍 `Text` 正常 weight | `Hierarchy=0` 回退旧 `Subtle` 指针；TASK418 hover/折行/选区背景规则保留 |
| 助手消息 | 圆点 `●`：`Strong` + `Claude` 品牌色；正文仍 `Text` 正常 weight | `MarkdownMessageItem` 路径按原实现保留；`Hierarchy=0` 回退 `Text` |
| 工具调用 | 工具名 `Strong(TextStyle)`（默认仍 Bold）；括号/参数 `Secondary`（Dim）；状态图标语义色不变；错误图标 `Strong` + `Error`，错误正文保持 Error 主对比不压暗 | `BoldEmphasis=0` 工具名不加粗；`DimSecondary=0` 参数不 Dim |
| 思考态 | 正文/展开内容 `Hint`（Secondary Dim + Italic），展开块底色保留；行内段保留 Bold/Italic/code 语法样式，仅叠 Dim | `ItalicAccent=0` 思考仅 Dim 不斜体；`DimSecondary=0` 仅斜体不 Dim |
| 聚合进度 | 文案 `Secondary`、计数 `Strong` | 沿用旧 Dim/Bold 语义 |
| 输入框 | 闲态提示符 `Strong(Default)`；忙态提示符 `Secondary`；模式标签 `Strong({Foreground=语义色})`；占位提示/ghost 后缀 `Hint` / `Secondary` | 边框/圆角/内边距/光标列位未动 |
| Footer | 键位提示/次要元信息 `Secondary`；当前模式串 `Strong({Foreground=模式语义色})`；Error/Warning 告警色保持原语义色 | 未整行加粗/压暗；右对齐/列位/宽度未动 |
| 帮助/工作区 | `HelpPanel` 键位说明 `Secondary`；`WorkspaceRenderer` 标签/标题 `Strong`，元信息/提示 `Secondary`，树线分隔符与正文保持 | 折行/测高/宽度/点击逻辑未动 |
| 权限/问答/选择器/对话框 | 权限命令/原因/解释 `Secondary`，Esc/反馈占位 `Hint`，焦点续行 `Strong`；AskQuestion 题号/焦点续行 `Strong`、待答/说明 `Secondary`、底部 `Hint`；SessionPicker/GlobalSearch/QuickOpen 焦点项保持 `Suggestion` 前景 + 焦点底色（不整行 Bold，以保留 TASK418 命中字符 Bold 高亮），元信息/空态/溢出 `Secondary`，查询占位/footer `Hint`；IdleReturn 提示行 `Secondary`、焦点 `Strong(Suggestion)` | `ModelPickerDialog`/`ExportDialog` 本地零 `TextStyle` 构造、全部委托共享 helper，未额外接线；`BackgroundTask*` 未纳入本轮 |

## 3. 改动明细

### 3.1 源码

- **新增**：`native_tui/src/NativeTui.Core/TuiTypography.cs`、`native_tui/src/NativeTui.Core/repl/TuiZoom.cs`。
- **参数与密度**：`native_tui/resources/tui_params.yml`（末尾追加 8 参数）、`TuiSpacing.cs`（九个 token 经 `Zoomed` 叠加密度偏移）、`MouseController.cs`（Ctrl+wheel 优先分支与通知）。
- **Markdown**：`MarkdownStyle.cs`（`Heading1..4`、`TableHeader`、`CodeBlock` 位）、`MarkdownLayout.cs`（标题语义位叠层、表头 Bold|TableHeader、代码行 CodeBlock；文本/几何不变）、`MessageRenderer.Ui.cs`（`MapMarkdownStyle` 标题分级与 Bold/Italic/TableHeader 开关；Code/Link 旧映射保留）。
- **消息与工具**：`MessageRenderer.cs` / `MessageRenderer.Tool.cs`（用户指针、助手圆点、工具名/参数、思考 Hint、错误图标、聚合进度层级；只改 `TextStyle`，不改文本/高度/折行/宽度/CJK 对齐/命中测试）。
- **Chrome 与对话框**：`BannerItem.cs`、`PromptInputBox.cs`、`FooterBar.cs`、`HelpPanel.cs`、`workspace/WorkspaceRenderer.cs`、`PermissionRequestItem.cs`、`AskQuestionDialogItem.cs`、`dialogs/SessionPickerDialog.cs`、`dialogs/GlobalSearchDialog.cs`、`dialogs/QuickOpenDialog.cs`、`CommandDialogItem.cs`、`dialogs/IdleReturnDialog.cs`（逐角色映射见 2.3；未改文本内容、尺寸/高度/折行/内边距/命中）。
- **注入提示词**：`PromptContextItem.cs`、`transcript/TranscriptLines.cs`、`transcript/TranscriptController.cs`、`ReplShell.InteractionController.Transcript.cs`（去 emoji、折叠/展开分层、rail 悬挂缩进；`TranscriptRenderer.cs` 未改）。

### 3.2 测试

- **新增 4 个测试文件，共 37 个用例**：
  - `repl/CtrlWheelZoomTests.cs`（7）：Ctrl+wheel 增密度不滚主视图+toast、回到标准、模态权限打开仍缩放不改焦点、开关=0 回退滚动、Shift 不缩放、档位边界与九个 spacing token 值、基准档位 env/复位。
  - `repl/TypographyChromeTests.cs`（9）：默认开启覆盖 Banner 品牌/元信息、输入框提示符/占位、Footer 活跃模式/次要信息、对话框焦点项；回退覆盖 `Hierarchy=0` 与 DisplayTitles/BoldEmphasis/DimSecondary/ItalicAccent 单开关。
  - `repl/TypographyMarkdownTests.cs`（12）：H1/H2/H3/H4+/H6、Hierarchy=0、HeadingScale=0、表头、CodeBlock 与既有语法样式保持。
  - `repl/TypographyMessageTests.cs`（9）：用户指针/助手圆点/工具名/参数/思考态样式差异；`Hierarchy=0` 全量回退、`ItalicAccent=0`、`BoldEmphasis=0`、`DimSecondary=0` 回退。
- **既有测试同步与扩充**：
  - Banner / Footer / Input / 权限 / IdleReturn / QuickOpen 焦点断言更新为新样式；`PickerHighlight418Tests` 仍通过（焦点项不整行 Bold 保住命中 Bold 区分）；
  - `MessageCursorTests`/`MessageSelectionAccentTests`/`UserHover418Tests`/`UserWrapLines423Tests`/`StructuredMessageTests`/`ErrorMessageItemTests` 同步指针、圆点、思考斜体、错误图标样式；
  - `MarkdownLayoutTests`、`StreamingMarkdownItemTests` 旧精确 flags 断言包入 `HeadingScale=0` 作用域守护旧契约；
  - `PromptContextItemTests` 重写扩充新分层摘要/宽度降级，`PromptTransparencyEngineTests`、`TranscriptStylingTests`、`TranscriptVerboseRenderTests` 同步新投影与悬挂缩进（新增 `PromptContext_Wrap_NarrowWidth_KeepsHangingIndent` 守 60 列折行不回到 col 0）；
  - 快照 `native_tui/tests/NativeTui.Tests/snapshot/reference_scene.approved.txt` 更新为新 ANSI 层级（diff 确认为纯 typography 新增 SGR，无文本/坐标变化）；
  - 测试项目新增 `AssemblyInfo.cs`：`[assembly: CollectionBehavior(DisableTestParallelization = true)]`，进程级 env（`JCC_TUI_PARAM_*`）与全局 `TuiZoom` 状态驱动 `TuiParams`/`TuiSpacing`，统一串行消除并行覆盖互相串扰（此前快照/间距/ReplView 布局随机假失败；串行后全量稳定全绿）。

## 4. 验证

- `dotnet build native_tui\tests\NativeTui.Tests\NativeTui.Tests.csproj -c Debug --no-restore -v:q` → 0 警告 0 错误。
- `NativeTui.Tests` 全量 → **4017/4017 通过**（基线 3965，净增 52；新增 4 个文件 37 例 + 既有测试扩充/同步 15 例）。
- `NativeTui.Markdown.Tests` → **50/50**；`NativeTui.Host.Tests` → **211/211**；`Composition.Tests`（`StatuslineCommandTest` 过滤）→ **27/27**；`test/unit/host.tests/Host.Tests.csproj` → **1663/1663**。
- `dotnet build modules\apps\cli\JoinCode.csproj -c Debug` → 0 警告 0 错误，刷新真机用 `jcc.exe`。
- `Sync-OrgReferenceDocs.py` 已再生 `docs/reference/params.md`；`docs/README.md` task 计数 279 → 280。
- `python .xxx\gates_parallel.py` → 见第 4.1 节最终门禁结果（行尾/编码、NullForgiving、StyleGate、ConstClassification、DocMetadata、TaskNumbering、TuiParam 校验等）。

### 4.1 门禁结果

- `python .xxx\gates_parallel.py`：**54/54 通过 / 红 0 / 超时 0**。
- `Verify-DocMetadata.py --check-index` / `Verify-TaskNumbering.py` / `Verify-TuiParams.py`（经门禁覆盖）通过；所有新增/修改 `.cs` 与本文档为 UTF-8 无 BOM + CRLF。

## 5. 真机验收（Windows Terminal + SendInput + mock rich）

环境：Windows Terminal Preview（Campbell 深色），mock 端点 `mock_418_demo.py 34567 rich`，脚本 `.xxx/wt_rec424.py`（复用 `wt_rec423.launch` 与 `wt_rec418` 录制链）；抽帧图在 `.xxx/shots/t424-*.png`，GIF/MP4 在 `.xxx/shots/`。

| 场景 | 动图 / 录像 | 观察（抽帧逐张核对） |
|---|---|---|
| 主场景 120×36 | `.xxx/shots/task424-typography.gif`（MP4 `task424-typography.mp4`，58s / GIF 8fps） | ① Banner：字标保留，`jcc` 品牌橙 Bold，info 图标/版本/模型/计费/cwd 次级 Dim；② 输入框闲态提示符白粗、placeholder 斜体 dim，右上角 `bypass` 模式标签保留；footer `全放行 已开启` 模式色 Strong、次要提示 dim；③ rich 回合：用户指针 `❯` 橙色 Bold、助手圆点品牌色 Bold、PromptContext 折叠行无 emoji；Markdown 标题/任务清单/强化层级可见；④ `/prompt` 展开 transcript：紫底卡片，header `▎ 第 1 轮注入 · 提示词 21363 字符 · 工具 9 个 · 约 9600 tokens`，正文每行 rail，长行折行保持悬挂缩进；⑤ Ctrl+滚轮逐档：`宽松（+1）` → `超宽松（+2）` → 标准 `(0)` → `紧凑（-1）`，toast 与输入框/页脚留白实际变化一致，最后复位标准。 |
| 窄屏 60×30 | `.xxx/shots/task424-narrow.gif`（MP4 `task424-narrow.mp4`，29s / GIF 8fps） | ① Banner/输入框/footer 在 60 列不溢出，`jcc`/placeholder/footer 模式层级保留；② 用户消息 `❯ Hello layout`、`编排中…` 思考态斜体 dim；③ PromptContext 折叠行在 60 列只保留 `第 1 轮注入 · 提示词 21363 字符 · 工具 9 个`（尾部 `点击展开` 按宽度丢弃，不裁半截）；④ `/prompt` 展开：header 折行续行缩进 2 空格、正文长行续行缩进 4 空格对齐 rail 右侧；⑤ `/model` 与 `?` 帮助面板标题/正文层级可见、不越右界；⑥ footer 状态/费用行保持完整。 |
| 探针 | `.xxx/ctrl_wheel_probe.log` + `.xxx/shots/probe-wheel-before/after.png` | 普通滚轮 `64/65`、Ctrl+滚轮 `80/81` 均带 Ctrl 位转发；窗口 size `(120,30)` 不变，字体无缩放。 |

- **真机联调中的微调修复**：
  1. `TuiZoom` 初版用 `[ThreadStatic]`，真机录制出现多步滚轮只显示 `+1` 且布局不累计；改为进程级全局静态 + `Volatile.Read/Write` 后逐档验证 `+1/+2/0/-1` 正确（单步 0.9s 抽帧与 toast 同步）。配套 `CtrlWheelZoomTests` 测试集合串行，避免全局状态在并行测试中污染其它 spacing 用例。
  2. 真机 120 列观察 PromptContext 折叠行轮次标签继承基线 Dim 而偏暗；改为 `Hierarchy=1` 时标签使用 `Text` 正常亮度 + Strong，`Hierarchy=0` 仍回退旧 dim 基线。
  3. 60 列展开 transcript 的 header 与正文折行原丢悬挂缩进、续行回到 col 0；新增按 `TranscriptLineKind.Prompt` 的 2/4 空格续行前缀，快照预折与 Rewrap 双入口同步，并新增测试守护。
  4. 选择器焦点行最初改为整行 `Strong` 导致 TASK418 命中字符 Bold 高亮被覆盖（`PickerHighlight418Tests` 3 例失败）；回退焦点行前景为 `Suggestion`（保留焦点底色，不整行 Bold），同步旧期望与新 `TypographyChromeTests` 断言。
  5. `TypographyChromeTests` Banner 用例受默认 `BannerItem.InfoIcons=1` 列位影响，使用 `TypeScope` 固定 icons=0 后断言稳定。
  6. `reference_scene.approved.txt` 按新层级更新，diff 确认仅新增 SGR 修饰，无文本/坐标变化。

## 6. 风险与回退

- 所有 typography 新样式均经 `TuiTypography` helper 受控；`Typography.Hierarchy=0` 逐项回退到旧样式（各子开关也可单独关闭）；`Interaction.CtrlWheelZoom=0` 回退 Ctrl+滚轮旧滚动行为；`Zoom.DensityLevel=0` 且会话偏移复位时 `TuiSpacing` 逐字节旧布局。对应 env 为 `JCC_TUI_PARAM_<KEY 大写下划线>`（如 `JCC_TUI_PARAM_TYPOGRAPHY_HIERARCHY=0`、`JCC_TUI_PARAM_INTERACTION_CTRLWHEELZOOM=0`）。
- **已知口径差异**：`MarkdownMessageItem` 在禁改清单内，其圆点仍按 `Text` 写画、未走 `RenderAssistant`，与 `AssistantMessageItem` 的 Claude 圆点存在口径差异；`ModelPickerDialog` / `ExportDialog` 委托共享 helper，本轮未额外接线；`BackgroundTask*` 未纳入。选择器焦点行不整行加粗以保留 TASK418 命中高亮；错误正文保持 Error 主对比不压暗。
- Ctrl+滚轮探针结论仅覆盖本机 Windows Terminal Preview；其他终端若原生截获 Ctrl+wheel 或不上报 Ctrl 位，可能表现为原终端缩放或按普通滚轮处理，未做跨终端承诺。界面密度是留白栅格缩放，不是真实字体大小缩放。
- 测试依赖进程级 env 与 `TuiZoom` 全局状态；测试项目已通过 `AssemblyInfo.cs` 的 `DisableTestParallelization = true` 全量串行，避免并行覆盖互相串扰（代价是全量测试耗时约 34s，仍可接受且可重复全绿）。

## 7. 未覆盖 / 后续方向

- PromptContext 窄屏宽度极限下 `约 N tokens` 可能被 `tokens` 单词拆行（已有悬挂缩进对齐），如需进一步压缩可后续改为窄屏省略 tokens 后缀或缩写，并同步测试/设计。
- 其余对话框/背景任务面板的层级统一、Markdown 代码块更明显的底色/边框样式、跨终端密度适配留待后续专项；本轮不伪造字号、不改文本内容/布局几何与命中测试。
