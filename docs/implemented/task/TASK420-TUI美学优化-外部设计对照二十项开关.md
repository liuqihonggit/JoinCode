# TASK420 — TUI 美学与交互优化：外部产品设计对照补齐（20 个 TuiParam 开关）

- 状态：已完成
- 日期：2027-01-02
- 对应条例：ADR 0241 第十三条（UI 变更须真机截图验收）/ 第二十五条（行为变更须说明）；NASA 规则 JCC9504

## 1. 背景与目标

用户要求「做超多 TUI 优化，去找其他人家的美的设计，全部抄」。以 Claude Code 2.1.332、Kimi Code 2.12.0、Codex CLI、OpenCode 等外部产品为参照，对 `native_tui`（JCC 编程 CLI 的 C# TUI）做一轮成体系的视觉与交互补齐：先把可抄的设计点逐条列清（外部调研 34 条候选 C-01~C-34；仓库现有 TUI 差距审计 22 个候选包 P-01~P-22），再按「每一处新视觉/新交互都落一个 `TuiParam` 开关、可单独回退」的约束落成 7 组改动，共新增 20 个开关（原第 8 组「主题色板」在 rebase 到 main #1241 时发现上游已落地同名四套主题，本 PR 去重让位）。

## 2. 决策

| 项 | 选择 | 依据 |
|---|---|---|
| 开关治理 | 所有新视觉/新交互统一走 `native_tui/resources/tui_params.yml`（20 个 `int` 型 `TuiParam`，默认 1 或 0），代码经既有 `TuiParam` 消费链读取 | 仓库既有「配置唯一真相」约束；任一改动可零代码回退旧观感 |
| 默认档取舍 | 偏保守视觉（banner 卡片框、工具图标列、diff 弱化底色默认 0，其余默认 1） | 不改默认首屏骨架与既有快照；需要时用开关打开，避免默认观感与旧测试大面积冲突 |
| 主题档（已由 main 合入） | 四套 daltonized/ansi 色板（DarkDaltonized/LightDaltonized/DarkAnsi/LightAnsi）已随 PR #1241 的主题库扩展进入 main；rebase 时采用上游实现，本 PR 不再重复修改 Theme.cs/ThemeSelection.cs，也不保留重复的 ThemePalettes418Tests | 避免同功能重复实现；与上游主题库和平共处 |
| 模式标签 | `PromptInputBox` 边框右上标签只显示 Plan / Bypass / Unattended 三个明确模式（Ask/Auto 不显示） | 避免与 footer 的权限文字重复，并减少对既有输入框/页脚断言的破坏 |
| 输入框流光 | 忙态边框走整条正弦往返脉冲（`PromptBorder`↔`PromptBorderShimmer` 插值），周期 `PromptInputBox.BorderShimmerPeriodMs`（2000ms） | 以最少的渲染改动表达「正在生成」，不引入逐帧动画状态机 |

## 3. 改动清单（七组）

> 原第 8 组「主题色板」：四套 daltonized/ansi 色板已由 main 的 PR #1241 主题库扩展合入；rebase 去重后本 PR 不再包含 `Theme.cs`/`ThemeSelection.cs` 改动。

| 组 | 改动内容 | 新增/使用开关（默认） | 主要文件 |
|---|---|---|---|
| 首屏 Banner | 信息列三行前置图标（✱ 版本 / ◆ 模型 / ▸ 目录，偏移 2 列）；可选圆角欢迎卡片框（高度 +2，窄屏/低高度退化） | `BannerItem.InfoIcons`(1)、`BannerItem.CardBorder`(0) | `BannerItem.cs` |
| 输入框 | 忙态边框流光、忙态占位「正在生成… · Esc 打断」、bash 模式标签、round 圆角框档（`JCC_TUI_INPUT_BORDER=round`）；`Render` 仅追加带默认值的可选参数（`permissionMode`/`animTimeMs`/`reduceMotion`） | `PromptInputBox.BorderShimmer`(1)、`PromptInputBox.BorderShimmerPeriodMs`(2000)、`PromptInputBox.ModeLabel`(1) | `PromptInputBox.cs`、`TuiDisplayFlags.cs`、`ReplView.cs` |
| 补全列表 | 每行 2 列类型图标列（命令 ⌘ / 文件 ▸ / 参数 · / shell $）+ 焦点行 `SelectionBg` 整行背景条；`SuggestKind` 枚举 + `CommandSuggestion.Kind` 可选参数；`SlashSuggester` 参数项标 Argument、`@` 文件项标 File、Shell 补全标 Shell | `Suggest.TypeIcons`(1)、`Picker.FocusRowBackground`(1) | `CommandSuggestion.cs`、`SuggestionBox.cs`、`SlashSuggester.cs`、`ReplShell.InteractionController.Suggestion.cs`、`ShellCompleter.cs` |
| 选择器 | `FuzzyMatcher.MatchPositions` 返回 UTF-16 命中索引（打分/排序零变）；QuickOpen/SessionPicker/GlobalSearch/ModelPicker 命中段加粗高亮；四选择器焦点行整行 `SelectionBg` 背景条；HelpPanel 顶边框 + 加粗标题行（`Height = Lines.Length + 1`） | `Picker.MatchBoldHighlight`(1)、`Picker.FocusRowBackground`(1) | `FuzzyMatcher.cs`、`QuickOpenDialog.cs`、`SessionPickerDialog.cs`、`GlobalSearchDialog.cs`、`HelpPanel.cs`、`MessageRenderer.Ui.cs` |
| 状态栏 / 通知 / 标题 | `StatusLineTemplateRenderer` 新增 `{cwd}`/`{branch}`/`{context}`/`{context_used}`；`FooterBar` 上下文用量块条（10 格 █/░ + %，有数据才占行）；通知优先级着色（Immediate→Error⚠、High→Warning✦）；`TerminalTitleTracker` 可选 Model/Cwd 片段；宿主装配期 git 分支缓存与 provider 接线；`ReplBridgeDriver.ApplyContextUsage` 推 `ContextUsedPercent` | `Footer.ContextMeter`(1)、`ReplNotifications.PriorityColor`(1)、`StatusLine.BranchLookupEnabled`(1) | `StatusLineTemplateRenderer.cs`、`FooterBar.cs`、`FooterState.cs`、`ReplNotifications.cs`、`TerminalTitleTracker.cs`、`ReplBridgeDriver.cs`、`modules/apps/native_tui_host/Program.cs` |
| Markdown | `~~删除线~~` 投影到 `MarkdownStyle.Strikethrough`（CoT 简易路径 `InlineMarkdownParser` 同步）；任务列表三态 `Checked`/`InProgress`（`[>]`/`[~]` 回退原文判进行中），布局前缀 ☐/☑/▶，有序项保留数字；Markdig `TaskList` inline 消费不泄漏类型名 | `Markdown.Strikethrough`(1)、`Markdown.TaskListCheckboxes`(1) | `MarkdigProjector.cs`、`InlineMarkdownParser.cs`、`MarkdownLayout.cs`、`MarkdownList.cs`、`MarkdownListItem.cs` |
| 思考态 / 工具 / 消息 | 思考态三档渐进文案（思考中→思考更多中→仍在思考，阈值 3000/15000ms）+ 10s 转琥珀（复用 `Spinner.StallFadeMs` 过渡）、中文动词 15→64；工具类别图标前缀（read▤ grep◎ edit✎ bash$ web↗ agent⑂ task✓，未知回退 ●）；diff 弱化底色；用户消息悬停背景（`UserMessageItem.IsHovered` + `MouseController.TryHandleHover` 行探针） | `SpinnerItem.ThinkingPhasePhrases`(1)、`SpinnerItem.ThinkingDeepAfterMs`(3000)、`SpinnerItem.ThinkingLongAfterMs`(15000)、`SpinnerItem.ThinkingAmberAfterMs`(10000)、`MessageRenderer.ToolIcons`(0)、`MessageRenderer.DiffDimmedBackground`(0)、`Message.UserHoverBackground`(1) | `SpinnerItem.cs`、`SpinnerVerbs.cs`、`MessageRenderer.Tool.cs`、`MessageRenderer.cs`、`MessageItems.cs`、`MouseController.cs`、`ReplShell.InteractionController.cs` |

## 4. 收口修复与联动

- **编译与真 bug 修复**：`FooterBar` 的 `FooterRow` 属性与静态工厂同名冲突 → 工厂改名 `Line()`/`Meter()`；`dialogs` 未限定 `MessageRenderer` 帮助方法 → 补全前缀；`SessionPickerDialog` 元数据高亮误用首行 rect 覆盖标题 → 传 `frame with { Y = frame.Y + 1, Height = 1 }`；`MarkdigProjector` 未消费 `TaskList` inline → 加 `case Markdig.Tasks.TaskList: break;` 并新增 `TrimTaskLeadingSpace` 去残留前导空格。
- **联动补齐**：`ReplView` 调用 `PromptInputBox.Render` 传入 `permissionMode: Footer.Mode`；round 档折行宽/光标列位扣侧列；退出备用屏清 `UserMessageItem.IsHovered`；`StatuslineCommand`（引擎侧）`FormatVariableList`/`AllowedFormatVariables`/format 查询提示/参数描述与 `help.txt` 同步四变量。
- **门禁存量修复（非本任务引入）**：`TuiTranscriptSelectAndWorkspaceTests.cs` 由 PR #1237 引入 13 处 null-forgiving 且未登记基线，导致 `Verify-NullForgivingBudget` 在 HEAD 即红；逐处改为 `?? throw` / `?.` / 局部非空变量，行为与断言等价，门禁恢复 54/54。
- **rebase 到含 PR #1242 的 main 后冲突合并**：`tui_params.yml` 两侧新增开关段并集保留；`params.md` 再生；`CommandSuggestion` 同时保留 main 的 `FlagArguments`/`FlagValueArguments` 与本任务的 `Kind`；`PromptInputBox.Render` 同时保留 main 的 `placeholderOverride` 与本任务的 `permissionMode`/`animTimeMs`/`reduceMotion`，占位解析在闲态优先 `placeholderOverride`、忙态在 `ModeLabel` 开时显示忙态短语；`ReplView` 调用同时传入两参数；`TuiTranscriptSelectAndWorkspaceTests` 保留本任务的去 null-forgiving 写法并吸收 main 新增用例。任务编号与 main 已合入的同号 TASK418 冲突 → 本任务文档顺延为 TASK419。
- **rebase 到含 PR #1241 的 main 后冲突合并**：`tui_params.yml` 并集保留 main 的 `Layout.MaxConversationWidth`/`AskQuestion.ShowTabs` 与本任务的 20 个开关；`params.md` 再生；`FooterBar` 合并 main 的状态栏对齐（`StatusLineAlign`/`RenderAlignedRow`）与本任务的上下文块条/通知分级着色（`FooterRow` 记录含 `Align` 字段）；`ReplView.InputCursorPos` 保留 main 的 `ConversationColumnLayout` 主列宽度并叠加本任务的 round 输入框侧列修正；`ReplView.Render` 输入区沿用 main 的主列 `column` 坐标系并接入 `permissionMode: Footer.Mode`；`UiStateController.SyncStatusLine` 同时保留 main 的 `StatusLineAlignment` 与本任务的 `cwd`/`branch`/`context`/`ContextUsedPercent`；`StatuslineCommand`/`help.txt` 同时保留 align 参数与四个新变量；`WideConversationCenterLayoutTests` 的建议行断言更新为含类型图标列（`⌘ /help`），删除与上游重复的 ThemePalettes418Tests。main #1241 已占用 TASK419 → 本任务编号顺延为 TASK420（`docs/README.md` task 275 → 276）。

## 5. 测试与门禁验证

- `NativeTui.Tests` 全量 → **3875/3875 通过**（含本任务新增 9 个测试文件、93 个 Fact/Theory：`PickerHighlight418Tests` 14、`SuggestPolish418Tests` 8、`FooterStatus418Tests` 11、`TerminalTitle418Tests` 5、`InputBanner418Tests` 18、`ThinkingPhases418Tests` 15、`ToolRender418Tests` 8、`UserHover418Tests` 4、`markdown/TaskListStrikethrough418Tests` 10）。
- `NativeTui.Markdown.Tests` 全量 → **50/50 通过**（含投影侧 `TaskListStrikethrough418Tests` 12 个）。
- `NativeTui.Host.Tests` 全量 → **211/211 通过**。
- `Composition.Tests`（`StatuslineCommandTest` 过滤）→ **27/27 通过**。
- `dotnet build modules/apps/cli/JoinCode.csproj -c Debug` → 0 警告 0 错误。
- `Sync-OrgReferenceDocs.py` 再生 `docs/reference/params.md`（合并 TASK418 批量功能、main #1241 与 TASK420 二十项开关三批 TUI 参数）；`Verify-DocMetadata.py`、`Verify-TaskNumbering.py` 通过（本任务编号顺延为 TASK420，`docs/README.md` task 275 → 276）。
- `gates_parallel.py` 全量 54 项 → **54 通过 / 0 红 / 0 超时**（含 `Verify-NullForgivingBudget`：生产 0 / 测试存量与基线一致）。

## 6. 真机验收（Windows Terminal + 真机录像动图）

环境：Windows Terminal Preview（Campbell 深色 profile），120×36，窗口默认居中于 `(403, 203, 1115×628)`（DWM 可见边界）；`mock_llm.py` 衍生演示端点（`.xxx/mock_418_demo.py`）+ SendInput 键盘注入 + `ffmpeg -f gdigrab` 录制窗口区域并转 GIF（`.xxx/wt_rec418.py`，均属于验收 scratch，不入库）。

| 场景 | 动图 / 录像 | 观察（抽帧已逐张核对） |
|---|---|---|
| 静态首屏 | `.xxx/shots/st418wt-launch.png` | 首屏顺序延续 TASK417（字标贴顶、上方零说明行）；信息列三行前置图标（`✱ jcc v1.0.0` / `◆ openai/gpt-4o · API 按量计费` / `▸ C:\...\jcc-tui-accept`）；输入框顶边框右端模式标签 `bypass`；footer 两行提示正常，无溢出无乱码 |
| 交互补全与选择器 | `.xxx/shots/task418-interactions.gif`（MP4 12.5s / GIF 8fps） | 修复后的 `tui_driver.place()` 不再挪窗：录制全程窗口矩形保持 `(403, 203, 1115, 628)` 不变；输入 `/` 弹出补全列表，可见类型图标列与焦点整行背景条；输入 `/model` 回车弹出 5 模型选择器，↓↓ 后焦点背景条从 GPT-4o 移到 o3-mini，Esc 关闭回输入框 |
| 思考三档 + 忙态 | `.xxx/shots/task418-thinking.gif`（MP4 22.0s / GIF 6fps） | 单请求长等待下依次出现 `润色文本…（思考中）` → `润色文本…（思考更多中）` → `润色文本…（仍在思考）`（10s 后转暖色）；输入框忙态占位 `正在生成… · Esc 打断`；全程页脚干净无残字 |
| Markdown + 页脚块条 | `.xxx/shots/task418-markdown.gif`（MP4 12.0s / GIF 8fps） | 真实 `rich` 往返（read → round_gate → 正文收尾）：流式阶段可见任务清单 ☑/☐/▶ 三态与 `~~旧版固定窗口位置~~ → …` 删除线、表格边框完整；回合结束后页脚右侧上下文块条 `9%`、配置短提示、费用 `$0.1001` 依次成行，无残字 |

- **`tui_driver.py` 真机缺陷修复（随本任务提交）**：旧 `place()` 默认执行 `SetWindowPos(h, 0, 0, 0, …)` 把窗口搬到屏幕左上角，旧 `_grab_args()` 又假定窗口在 `(0,0)` 抓图 —— 真机表现就是「测试脚本跑 jcc 时窗口跳一下到左上角」。现改为：`place()` 默认只前置不挪窗（仅显式传入 4 个几何参数才 `SetWindowPos`）；`_grab_args()` 读取 `GetWindowRect` 实际矩形并按屏幕边界夹紧抓取；`launch_wt()` 的 `console-pid.txt` 写跑批处理 cmd.exe 父 PID（原写瞬退的 powershell `$PID` 致 `AttachConsole err=87`）。
- **WT/ConPTY 读屏限制**：修复后 `attr` 在 WT 仍报 `AttachConsole 失败 err=6`（ConPTY 不暴露可附加控制台），故交互态验收统一采用 SendInput + 录屏抽帧/GIF 核对；上述三段动图与首屏截图均已人工逐帧复核关键态。

## 7. 未实施的可选候选

调研已记录但本轮未落地：桌面通知/响铃（C-01）、更多流行主题与自定义主题 JSON（C-04/C-14）、主题 live 预览（C-27）、滚动条（P-19）、PR 徽章（C-17）、消息摘要条（C-21）等；后续可按同一 `TuiParam` 开关模式续做。
