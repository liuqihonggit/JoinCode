# TASK427 — TUI 交互手感与美感深化：降低动态、滚动位置指示器、回底胶囊 hover、复制反馈与权限模式切换轻提示

- 状态：已完成
- 日期：2027-01-03
- 对应条例：ADR 0241 第十三条（UI 变更须真机截图验收）/ 第二十五条（行为变更须说明）；ADR 0080（真机验收与关键快捷键必测清单）；ADR 0194（测试只守关键点）
- 关联：TASK426（PR #1249，TUI 排版层级与密度缩放，已合入 main）、TASK423（窄屏长文本折行）、TASK422（留白栅格）、TASK420（TUI 美学开关）、TASK418（补全/输入框会话区）、TASK415（Ctrl+C 选区复制）

## 1. 背景与目标

TASK417–426 已覆盖首屏 LOGO、留白栅格、窄屏折行、美学/行为开关、Ctrl+滚轮密度、排版层级、PromptContext rail 样式、鼠标 hover/点击展开/选区复制与通知队列优先级。本轮先盘点既有能力避免重复，再选取五项 cohesive（同一交互质感主题、互不冲突、可逐项回退）的缺口：

1. **全局降低动态 `Motion.ReducedMotion`**：既有 `SpinnerItem` / `PromptInputBox` / `StreamingPreviewPolicy` 已有 reduced 语义，但生产链路 `ReplShell.ResolveStreamingAllowed` 硬编码 `reducedMotion: false`，输入框边框流光与工具状态闪烁/加载点/全局搜索 spinner 未接线；
2. **消息区滚动位置指示器 `ReplView.ScrollIndicator`**：长会话离开底部后无持续位置感知（回底胶囊默认关闭）；
3. **回底胶囊 hover affordance**：`JumpToBottomPill` 可点击但无 hover 视觉反馈；
4. **选区复制轻提示 `Interaction.CopyFeedback`**：鼠标拖拽自动复制与 Ctrl+C 复制选区后无成功反馈；
5. **权限模式切换轻提示 `Interaction.ModeSwitchToast`**：Shift+Tab / 桥接事件切换权限模式只有 footer 文案变化，缺少即时确认 toast。

约束：仓库 `D:\project\w3` 的 `w3` 分支（基线 `5ad437085` = origin/main），不新建分支；新增源码/测试 UTF-8 无 BOM + CRLF；不新增 using、null-forgiving `!` 与未分类 const；`.xxx` 录屏 scratch 不入库。

## 2. 决策

### 2.1 全局降低动态 `Motion.ReducedMotion`（默认 0）

- 新增 `native_tui/src/NativeTui.Core/TuiMotion.cs`（`namespace NativeTui.Core`）：`ReducedMotionEnabled` 实时读 `TuiParams.GetInt("Motion.ReducedMotion") == 1`（不缓存，env 切换即时生效）；`BlinkOn(long animTimeMs, int intervalMs)` 在开启时恒 `true`、`intervalMs <= 0` 防御恒亮、否则保持原 `animTimeMs / intervalMs % 2 == 0` 方波；`PhaseTime(long animTimeMs)` 开启返回 `0`（静止首帧），关闭原样透传。
- 接线点：
  - `MessageRenderer.Tool.cs`：`BulletChar` 工具状态闪烁第三分支与 `RenderCollapsedGroupSummary` 摘要圆点改用 `TuiMotion.BlinkOn`；错误/完成短路分支不变。子代理组头/蜂群组头/蜂群节点/`ToolCallItem` 均经 `BulletChar` 自动继承；
  - `PermissionRequestItem.LoadingDots`：reduced 时静态 `"..."`，否则保留 `AnimTimeMs / 300 % 4` 三点循环；
  - `GlobalSearchDialog`：帧序号改为 `SpinnerMath.FrameOf(TuiMotion.PhaseTime(AnimTimeMs))`，reduced 时静止首帧且布局/命中不变；
  - `ReplRenderCollaborators.Spinner` 与 `ReplShell.InteractionController.Transcript.cs` 离屏 spinner 初始化 `ReducedMotion = TuiMotion.ReducedMotionEnabled`；
  - `ReplShell.ResolveStreamingAllowed` 的 `reducedMotion` 参数由 `false` 改为 `TuiMotion.ReducedMotionEnabled`，交由既有 `StreamingPreviewPolicy.ShouldAllowStreaming` 契约（开启时 Windows 禁逐字流式预览）；
  - `ReplView` 输入框 `_inputBox.Render(...)` 末尾补 `reduceMotion: TuiMotion.ReducedMotionEnabled`，接通输入框边框流光降级。

### 2.2 消息区滚动位置指示器 `ReplView.ScrollIndicator`（默认 1）

- `ReplView` 新增 `public bool ScrollIndicator { get; set; } = TuiParams.GetInt("ReplView.ScrollIndicator") != 0;`；`RenderMain` 在 `RenderJumpToBottomPill` 之后、`ApplyContrastGuardrail` 之前调用 `RenderScrollIndicator`。
- 仅当 `ScrollIndicator && Messages.MaxScroll > 0 && messagesFrame.Height > 1 && messagesFrame.Right < screen.Cols` 时绘制（gutter=0/窄屏退化/不可滚动/高度≤1 零绘制，不覆盖正文、不注册 HitTest、不处理点击拖动）；绘制列固定为 `screen.Cols - 1` 最右侧 gutter。
- 全高轨道 `│`（U+2502，`TuiTypography.Secondary(new TextStyle { Dim = true })`），滑块 `┃`（U+2503，`Foreground = theme.PromptBorder`）；全部经 `Screen` 索引器写单宽 `Cell`，不改布局测高/命中/折行。
- 几何：`contentHeight = height + MaxScroll`；`thumbHeight = Clamp(round(height² / contentHeight), 1, height)`；`maxTop = height - thumbHeight`；`thumbTop = Clamp(round(ScrollTop * maxTop / MaxScroll), 0, maxTop)`（`ScrollTop` 先钳制到 `[0, MaxScroll]`）。

### 2.3 回底胶囊 hover affordance

- `ReplView` 新增 `public bool JumpToBottomPillHovered { get; set; }`；`MouseController.TryHandleHover` 在 `HoverHighlightEnabled=false` 时先置 `false` 再返回，Move 时按 `hitId == ReplView.JumpToBottomHitId` 更新；既有项 hover 循环保持不变。
- `RenderJumpToBottomPill` 仅切换 hover 徽标前景：hover 为 `Background = MessageActionsBackground, Foreground = Suggestion`（Theme.Dark `Suggestion` = RGB(177,185,249)），非 hover 保持 `Background = MessageActionsBackground`；尺寸/文案/命中 rect 不变。`ReplView.JumpToBottomPill` 默认仍为 0。

### 2.4 选区复制轻提示 `Interaction.CopyFeedback`（默认 1）

- `MouseController.CopySelectionIfSettled`（Release 自动复制）与 `TryCopyCurrentSelection`（Ctrl+C）在 `CopySelection(text)` 成功后调用 `NotifySelectionCopied(text)`；通知文案在清选区前捕获，`TryCopyCurrentSelection` 仍先清选区。
- `NotifySelectionCopied` 读 `TuiParams.GetInt("Interaction.CopyFeedback") == 0` 静默返回；否则入队既有一致通知队列 `host._hostState.Notifications`（默认 Medium 优先级、默认 8s 超时，重复文案按既有队列语义合并为 `x2`）。
- 新增 `internal static FormatCopyFeedback`：单行 `已复制选中文本 · {chars} 字符`（chars=非换行字符数）；多行或末尾换行 `已复制选中文本 · {lines} 行`（行数口径沿用 `TranscriptSelection.DescribeCopy`）。纯空白/空文本/无委托拦截在调用前保持原语义；其他复制路径未动。

### 2.5 权限模式切换轻提示 `Interaction.ModeSwitchToast`（默认 1）

- `ReplBridgeDriver` 的 `case BridgeEvent.PermissionModeChanged(var mode)`：先记录 `previous = _deps.View.Footer.Mode` 与 `notifications = _deps.View.Footer.Notifications`，`TryFromValue` 成功后更新 footer；仅当 `parsed != previous`、`notifications` 非空且 `Interaction.ModeSwitchToast != 0` 时入队 `权限模式 · {PermissionModeInfo.Title(parsed)}`。
- 优先级：`Ask / Bypass / Unattended` → `NotificationPriority.High`；`Plan / Auto` → `NotificationPriority.Medium`；超时沿用既有 `UiStateController.NoPromptNoticeMs`（3000ms），未新增时长字面量。未知 mode、同 mode 重复事件、初始 SessionInfo、通知槽未挂载均静默。

### 2.6 参数

`native_tui/resources/tui_params.yml` 末尾追加 4 个 TASK427 参数（均 int，env 规则 `JCC_TUI_PARAM_<KEY 大写下划线>`）：

| 参数 | 默认 | env | 作用 |
|---|---:|---|---|
| `Motion.ReducedMotion` | 0 | `JCC_TUI_PARAM_MOTION_REDUCEDMOTION` | 1=降低动态（停 spinner 帧动画/思考流光/工具状态闪烁/加载点动画，禁逐字流式预览与输入框边框流光）；0=原有动效 |
| `Interaction.ModeSwitchToast` | 1 | `JCC_TUI_PARAM_INTERACTION_MODESWITCHTOAST` | 1=权限模式实际变化时 footer 通知；0=静默仅更新模式指示 |
| `Interaction.CopyFeedback` | 1 | `JCC_TUI_PARAM_INTERACTION_COPYFEEDBACK` | 1=拖拽自动复制/Ctrl+C 复制选区后通知字符数/行数；0=静默复制 |
| `ReplView.ScrollIndicator` | 1 | `JCC_TUI_PARAM_REPLVIEW_SCROLLINDICATOR` | 1=消息区右侧留白 gutter 显示细轨/滑块；0=不显示 |

`docs/reference/params.md` 已由 `Sync-OrgReferenceDocs.py` 再生（TUI 参数 161 → 165）；`docs/README.md` task 计数 282 → 283。

## 3. 改动明细

### 3.1 源码

- **新增**：`native_tui/src/NativeTui.Core/TuiMotion.cs`。
- **动效舒适度（A）**：`MessageRenderer.Tool.cs`、`PermissionRequestItem.cs`、`dialogs/GlobalSearchDialog.cs`、`ReplRenderCollaborators.cs`、`ReplShell.InteractionController.Transcript.cs`、`ReplShell.cs`、`ReplView.cs`（输入框 `reduceMotion` 接线由主代理补齐）。
- **滚动与微反馈（B）**：`ReplView.cs`（`ScrollIndicator` / `JumpToBottomPillHovered` / `RenderScrollIndicator` / 回底胶囊 hover 前景）、`MouseController.cs`（hover 状态与复制反馈）。
- **权限模式轻提示（C）**：`bridge/ReplBridgeDriver.cs`。
- **参数**：`native_tui/resources/tui_params.yml`（末尾追加 4 项）。

### 3.2 测试

- **新增 4 个测试文件，共 33 个用例**：
  - `native_tui/tests/NativeTui.Tests/repl/ModeSwitchToastTests.cs`（6）：模式变化入队/优先级/同模式 fold/未知 mode/开关 0/通知槽为 null；
  - `repl/MotionReducedTests.cs`（12）：门面开闭、interval 边界、`BulletChar` 三相位、聚合摘要、权限加载点、全局搜索 spinner（async Fact + 本地挂起门 fake）、`SpinnerItem` 降级、协作体 Spinner 随开关；
  - `repl/ScrollIndicatorTests.cs`（4）：可滚动显示 track/thumb 且随 ScrollTop 上移、开关关闭隐藏、20 列窄屏不覆盖正文、不可滚动隐藏；
  - `repl/SelectionCopyFeedbackTests.cs`（11）：回底胶囊 Move 命中/移出/`JCC_NO_HOVER=1`/hover 前景切换 Suggestion/移出恢复；拖拽 Release 与 Ctrl+C 复制反馈、开关 0 静默、`FormatCopyFeedback` 单行/多行/末尾换行 Theory 5 组。
- **集成期测试修复（均为测试代码/既有参数字面量，产品语义未改）**：
  1. `MotionReducedTests` fake 异步迭代器缺 `[System.Runtime.CompilerServices.EnumeratorCancellation]` 导致 CS8425，已补特性；
  2. `ScrollIndicatorTests.NotScrollable_NoIndicator` 原用 `Screen(80, 10)` + 2 条 `UserMessageItem`，实际消息区高度不足使 `MaxScroll=2`；调整为 `Screen(80, 20)` 后前置假设 `MaxScroll == 0` 成立；
  3. `SelectionCopyFeedbackTests.LocatePill` 初版用 `RowText.Of(..., 4)` 无法匹配跨越 8 个 cell 的 4 个宽 CJK 字符（返回 (0,0) 导致 hover 未命中）；改为既有按 cell 匹配宽字符的 `MatchAt` 算法，两个 hover 测试通过；
  4. `Verify-FeatureFlagCatalog` 拒绝 `ReplBridgeDriver.cs` 新增的 `TimeSpan.FromMilliseconds(3000)` 时长字面量；改用既有 `TuiParams.GetLong("UiStateController.NoPromptNoticeMs")`（3000ms），不新登记参数。

## 4. 验证

- `dotnet build native_tui\tests\NativeTui.Tests\NativeTui.Tests.csproj -c Debug --no-restore -v:q` → 0 警告 0 错误。
- `NativeTui.Tests` 全量 → **4050/4050 通过**（基线 TASK426 为 4017，净增 33），日志 `.xxx\task427_native_tests.log`。
- `NativeTui.Markdown.Tests` → **50/50**；`NativeTui.Host.Tests` → **211/211**；`Composition.Tests`（`StatuslineCommandTest` 过滤，与本轮一致的基准口径）→ **27/27**；`test/unit/host.tests/Host.Tests.csproj` → **1663/1663**。
  - 备注：全量 `Composition.Tests` 运行有 1 个与本轮无关的既有失败 `Composition.Tests.Commands.StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`（单独复跑同样失败，`/status` Hub 托管文案断言，未触及本轮文件；按 TASK426 基线门径仅要求 `StatuslineCommandTest` 过滤通过）。
- `dotnet build modules\apps\cli\JoinCode.csproj -c Debug` → 0 警告 0 错误。
- `Sync-OrgReferenceDocs.py` 已生成 `docs/reference/params.md`（TUI 参数 161 → 165）。
- `python .xxx\gates_parallel.py` → 首次 53/54，唯一红项 `Verify-FeatureFlagCatalog`（见 3.2 第 4 条）；修复后复跑结果见第 4.1 节（提交前最终全绿）。

### 4.1 门禁结果

- `python .xxx\gates_parallel.py`：**54/54 通过 / 红 0 / 超时 0**（`StyleGate`、`NullForgivingBudget`、`ConstClassification`、`LineEndings`、`TaskNumbering`、`DocMetadata`、`FeatureFlagCatalog` 等）。
- 所有新增/修改 `.cs`、测试与本文档为 UTF-8 无 BOM + CRLF；`.xxx` scratch 未入库。

## 5. 真机验收（Windows Terminal + SendInput + mock rich）

环境：Windows Terminal Preview（Campbell 深色），mock 端点 `mock_418_demo.py 34567 rich`，脚本 `.xxx/wt_rec427.py`（复用 `wt_rec418` 录制链与 `wt_rec423.launch`；鼠标 hover/drag 用相对 `mouse_event` 位移，见下）；抽帧在 `.xxx/shots/t427-*.png`，GIF/MP4 在 `.xxx/shots/task427-*`。

| 场景 | 动图 / 录像 | 观察（抽帧逐张核对） |
|---|---|---|
| 主场景 120×36（`JCC_TUI_PARAM_REPLVIEW_JUMPTOBOTTOMPILL=1`，36s） | `.xxx/shots/task427-main.gif`（MP4 `task427-main.mp4`，8fps） | ① rich 回合填充长会话；② Shift+Tab 真 SendInput：`bypass` → `unattended` 右下角高优先级 toast `✦ 权限模式 · 无人值守`，再次 → `标准模式`、`权限模式 · 计划模式`，footer 模式指示同步；③ 滚轮上滚 8 档：右侧 gutter 出现全高暗轨 `│` 与较亮滑块 `┃`（`t427-main-scrolled.png` / `t427-main-scrolled-more.png`），滑块随 ScrollTop 上移，回底胶囊 `↓ 回到底部` 出现在消息区右下；④ 鼠标移入回底胶囊：前景由 RGB(204,204,204) 切换为 `Suggestion` RGB(177,185,249)（`t427-main-pill-hover.png`），试点击胶囊可回底并恢复钉底（探针 `t427-probe-clicked.png`）；⑤ 在普通 Markdown 表格行 `补全列表` 拖拽：选区反色高亮，Release 后 toast `已复制选中文本 · 19 字符`（`t427-main-copy.png`）；选区保留时再按 Ctrl+C：选区清除、toast 合并为 `已复制选中文本 · 19 字符 x2`（`t427-main-ctrlc.png`）。 |
| 快捷键场景 60×30（26s） | `.xxx/shots/task427-shortcuts.gif`（MP4 `task427-shortcuts.mp4`，8fps） | ① `/` 打开斜杠补全（`t427-shortcuts-slash.png`），Down/Up 移动焦点，Tab 补全为 `/add-dir ` 并显示参数提示（`t427-shortcuts-tab.png`），Esc 关闭；② Backspace 清空后 `?` 打开帮助面板，Esc 关闭（`t427-shortcuts-help.png`）；③ 输入 `hi` Enter 发送，rich 流式回合并完成（`t427-shortcuts-enter.png`）；④ 窗口由 543px 拉宽到 800px 重排正常（`t427-shortcuts-resize.png`）；⑤ Ctrl+D 在 800ms 确认窗内显示 `再按一次 ctrl+d 退出`（`t427-shortcuts-ctrld.png`）。 |
| 降低动态对比 120×36（`JCC_TUI_PARAM_MOTION_REDUCEDMOTION=1`，24s） | `.xxx/shots/task427-reduced.gif`（MP4 `task427-reduced.mp4`，8fps） | 运行中抽帧 `t427-reduced-running.png` 思考态 glyph 恒为 `●`（首帧静态），与主场景正常模式 `t427-main-running.png` 的旋转 glyph `✳` 形成对比；无逐字流式预览，回合完成后正常展示完整回复（`t427-reduced-done.png`）。 |

- **真机联调记录（均非产品缺陷）**：
  1. 首轮探针用 `SetCursorPos` + 零位移 `mouse_event(MOVE)`，WT 不向应用上报 hover motion/drag 事件，只上报 Press/Release 坐标；改用相对 `mouse_event(0x0001, dx, dy)` 小步位移后 hover 与 drag 正常（与 TASK418 真机脚本的滚轮注入一致）。
  2. 拖选坐标最初落在可点击的折叠工具组行，Press 被 `TryDispatchHitTestClick` 命中消费并展开工具组（符合既有点击展开语义）；改在普通 Markdown 正文/表格行拖选后选区与复制 toast 正常。

## 6. 风险与回退

- 所有新开关均可逐项回退且不破坏既有文本/布局/命中：`Motion.ReducedMotion=0` 保持原有动效；`Interaction.CopyFeedback=0` 静默复制；`Interaction.ModeSwitchToast=0` 静默；`ReplView.ScrollIndicator=0` 关闭滚动指示器（默认 1，仅在内容可滚动且右侧有 gutter 时绘制）；`ReplView.JumpToBottomPill` 默认仍为 0，hover 仅影响已开启胶囊样式。
- 滚动指示器潜在回归面：默认开启后宽屏可滚动历史末列会出现 `│/┃`；既有宽屏布局测试均为不可滚动内容或 transcript 路径，全量 4050 测试通过；若外部脚本对末列做整行字节断言需设 `JCC_TUI_PARAM_REPLVIEW_SCROLLINDICATOR=0`。
- 复制反馈为 Medium 优先级/8s 默认超时（与既有复制文案一致），不会抢占信息流；模式切换 Ask/Bypass/Unattended 用 High 优先级，Plan/Auto 用 Medium。复制 toast 展示期间随后切换模式时，高优先级模式 toast 仍受既有通知队列显示顺序约束（真机观察到先展示中的复制 toast 到期后模式 toast 才显示）；如需立即抢占可在后续调整 `NotifySelectionCopied` 优先级或模式通知入队策略。
- 降低动态仅覆盖 TASK427 接线面：`SpinnerItem` 既有 reduced 路径、工具/聚合组 blink、权限加载点、全局搜索 spinner、逐字流式预览与输入框边框流光；TASK418 新增的其他动效若未来新增需统一经 `TuiMotion` 门面。
- `ReplBridgeDriver` 模式 toast 超时复用 `UiStateController.NoPromptNoticeMs`（3000ms），未拆分独立时长参数；若产品要独立调时可后续新增 `Interaction.ModeSwitchToastMs` 并更新 params 文档。

## 7. 未覆盖 / 后续方向

- 面板级/悬浮层的全局 reduced-motion 审计（如引导动画、Toast 入场动画等）不在本轮范围；
- 滚动指示器当前不支持点击跳转/拖拽 thumb，仅作位置感知；如需可点击拖动可后续接入 `HitTests` 与 `MouseController`；
- 副本 toast 与模式 toast 的队列抢占策略可进一步按产品口径细化；
- 全量 `Composition.Tests` 中既有 Hub 状态文案失败（`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`）非本轮改动引入，待相应模块/环境单独处理。
