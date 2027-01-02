# TASK428 — TUI 稳定帧与交互深化：toast 浮层、inline 底部锚定、scrollback 保留、滚动条交互、页脚收敛与降低动态收口

- 状态：已完成
- 日期：2027-01-03
- 对应条例：ADR 0241 第十三条（UI 变更须真机截图验收）/ 第二十五条（行为变更须说明）；ADR 0080（真机验收与关键快捷键必测清单）；ADR 0194（测试只守关键点）
- 关联：TASK427（TUI 交互手感/滚动指示/复制反馈/模式提示）、TASK423（窄屏长文本折行）、TASK422（留白栅格）、TASK418（补全/输入框会话区）、TASK415（Ctrl+C 选区复制）

## 1. 背景与目标

TASK427 检查暴露 9 项 TUI 稳定帧与交互/美感缺口：toast 会撑高页脚、inline 短会话悬顶/实时与浏览帧高度切换跳变、退出浏览清空终端 scrollback、scrollback 非布局差异触发 FullReset、补全浮层顶起输入框与 shrink 残影、回底胶囊默认关闭/滚动条不可交互/翻页键语义缺失、通知 High 不抢占、页脚占行过多、部分动效未纳入降低动态门面。本轮一次性收口全部 9 项，不新建分支（仓库 `D:\project\w3`，`w3` 分支，基线 `f18525d07`），P0 为缺陷修复、其余新增行为提供 `TuiParam` 回退开关。

## 2. 决策

### 2.1 P0-1 toast 浮层不撑高页脚（`FooterBar`）

- 动态通知 `ReplNotifications.Current` 与静态 `FooterState.Notification` 均移出高度链，右对齐叠加在模式行（行 0）右侧作为浮层槽；`FooterBar.MeasureHeight` 只计算常驻来源：StatusLine、ContextWarning、块条/费用合并行、TokenWarning、后台任务计数。
- 浮层优先级：动态 toast > 静态引导；动态保留既有分级着色（Immediate ⚠ error / High ✦ warning，Medium/Low dim），队列与超时语义不变。
- 宽屏 `LoginError` 占模式行最右，浮层贴其左侧排布（`RenderRightAligned` 新增 `rightBound`）；窄屏 `LoginError` 独立行（既有 N3 语义），浮层占模式行右侧。toast 出现/消失不改变 footer 高度与输入框基线。
- 窄屏（`<82` 列）动态 toast 出现时左侧模式串 compact（仅 `{symbol} {title} 已开启`）并按 `overlayLeft - 1` 干净截断；静态配置引导仅在 `leftEnd + 1 <= overlayLeft` 完整放得下时显示，否则隐藏，避免 60 列与长模式串互压。

### 2.2 P0-2 inline 底部锚定与 live/browse/补全高度稳定

- `RenderController.EnsureScreens` 实时 inline 分支帧高由 `Math.Max(8, MeasureContentHeight(cols))` 改为 `Math.Max(8, Math.Max(rows - 1, MeasureContentHeight(cols)))`（`Inline.BottomAnchor` 门控，0=回退旧公式）。短会话输入框贴底；内容超视口仍取内容全高，history 吸收语义不变。
- 补全建议 `SuggestionBox` 改为消息区底部 overlay（`ReplView.RenderSuggestionOverlay`），`ChromeHeight/MeasureContentHeight/TailHeightOf/InputCursorPos` 不再计建议行；`/` 开合、上下选择、Tab 补全均不顶起输入框。
- 修复 compact 阈值边界：`ReplView` 新增 `ViewportRows`（`RenderController` 每帧注入终端真实行数），`compact = ViewportRender && realRows < CompactRowsThreshold`。此前直接拿帧 `screen.Rows` 判定，inline 浏览态帧高 = rows−1 会在 24 行终端从 24 误落到 23 切入 compact，footer 2 常驻行压成 1 行导致输入框基线跳一行（真机 60 列录像 frame277→309 19px 位移的根因）；修复后 60 列浏览/翻页/回底全程无基线跳变。
- 退出浏览统一 `SoftReanchor`（见 2.3），不再用 `ForceFullReset`；`UiStateController.ScrollMain` 连续滚轮进入浏览首帧前 `InlineBrowsePendingWheel != 0` 时累加 pending 并返回，退出条件要求位移 > 0，避免首帧 `MaxScroll=0` 往返误退出。

### 2.3 P0-3 退出浏览/回底不清 scrollback（不输出 ED3）

- `ReplRenderState` 新增 `SoftReanchor`：ED2 清可见视口 + CUP(1,1) 归位 + 整帧重绘，**不发 ED3**；与 `ForceFullReset`（Ctrl+L / `/clear` 显式清屏保留 ED3）并列。
- `UiStateController.ExitInlineBrowse` 由 `ForceFullReset` 改为 `SoftReanchor`；滚轮回底、点回底胶囊、Ctrl+End、浏览态打字、Shift+Tab 全部汇聚该处。
- `RenderController.RenderInlineFrame` 先消费 ForceFullReset，再新增 SoftReanchor 分支调用 `InlineComposer.Reanchor`；终端高度变化也由 ForceFullReset 改为 SoftReanchor（保留历史）。
- 折中：终端**宽度**变化因 reflow 失同步，仍走 `InlineComposer` 列数分支 FullReset（ED2+ED3），保留兼容性。

### 2.4 P0-4 scrollback 非布局变化不触发 FullReset

- 删除 `InlineComposer.HasScrollbackChange` 及其 FullReset 兜底；差量循环跳过 `row < scrollbackRows` 的不可达行，同行数时 scrollback 区字符/样式/图标/闪烁相位差异直接忽略，可视区照常差分。
- `IsShrinkBeyondViewport` 守卫改为两个 disjunct：被清首行落进 scrollback，或上一帧顶行已在 scrollback（`scrollbackRows > 0`）。

### 2.5 P0-5 补全 overlay 与 shrink 无残留

- `InlineComposer.RepaintViewport` 移除「帧高 ≥ 视口回退 FullReset」分支，统一走 `ReanchorFrame`；新增公开 `Reanchor` 供 `RenderController` 调用。可达区内收缩仍走 `ClearBottomRows`（2K 擦底）+ 差量；不可达收缩走软重锚定（ED2+CUP），`next.Rows < prev.Rows` 且 ≥/＜ viewportRows 两条路径均无残影、不发 ED3。
- 补全建议浮层按覆盖区先清后画，关闭后恢复消息区背景，无残留。

### 2.6 P1-6 回底胶囊默认开启 + 滚动条交互 + 键盘翻页

- `ReplView.JumpToBottomPill` yml 默认由 0 改为 1（`ReplView.JumpToBottomPill=0` 回退关闭）。
- 滚动条复用既有 gutter 轨道 `│` / 滑块 `┃`，新增 `ReplView.ScrollbarInteractive`（默认 1，0=仅绘制不注册命中）；`ReplView` 注册 `scrollbar:track` / `scrollbar:thumb` 命中，`MouseController` 处理 Press/Drag/Release/hover：点击轨道按视口翻页，拖拽 thumb 按比例 `ScrollBy`，滑块 hover 高亮。
- 键盘：`InputController` 中 Shift+PageUp/PageDown 始终滚动历史；非 Shift PageUp/PageDown 在空输入/单行且可滚历史时翻页（多行仍保持行首/行尾语义）；`InputController.ScrollKeyEligibleInRealtimeInline` 以 `Messages.MaxScroll > 0 || View.MeasureContentHeight(cols) > rows - 1` 判定实时 inline 可滚动。`HelpPanel` 新增 `pageup/pagedown 翻页历史 · shift+pageup/pagedown 翻页`（60 列自然折两行，不溢出）。

### 2.7 P1-7 通知 High 抢占与 3s 时长

- `ReplNotifications` 新增 `ReplNotifications.PreemptHigh`（默认 1；0=回退 High 排队）：High 入队时若当前展示为 Medium/Low，立即替换当前条目，原条目回队尾保留计数/超时；High 之间仍按队列顺序。
- 选中文本复制反馈在 `MouseController.NotifySelectionCopied` 中由默认 8s 改为读取既有 `UiStateController.NoPromptNoticeMs`（3000ms），优先级 Medium；未新增时长字面量（`Verify-FeatureFlagCatalog` 绿）。

### 2.8 P2-8 页脚收敛

- 上下文块条/百分比与会话费用合并到同一常驻行右对齐：`██████░░░░ 60% · 费用 $0.1001`；分段着色（块条/百分比按用量色阶，费用段 dim）。
- 退化顺序：完整（块条+空格+百分比+分隔+费用）→ 去块条（百分比+费用）→ 仅百分比；告警在位/无用量数据时费用单独成行；告警压制块条时费用仍单独成行。
- 常驻行优先级（自上而下）：StatusLine > ContextWarning > 块条/费用合并行 > TokenWarning > 后台计数。默认 120×36 空闲态 = 模式行 + 合并行 2 常驻行；动态 toast 不增第三行。`Footer.Compact`（默认 1，0=回退费用单独成行；toast 仍浮层不撑高）。

### 2.9 P2-9 TuiMotion 降低动态收口

- `TuiMotion.ShouldAnimate` 新增，门控 Footer、回底胶囊、滚动指示等的时间动画；`FooterBar` 本身无内置动效/位移/闪烁，静态浮层本帧即稳态；未引入新动画路径。
- 新增 reduced-motion 一致性测试：`Motion.ReducedMotion=1/0` 两态 + 多帧逐格比对 `Value/StyleId`，env 经 `TuiParams.EnvNameOf` 读取并还原。

## 3. 参数

`native_tui/resources/tui_params.yml` 末尾追加 4 个 TASK428 参数，并将既有 `ReplView.JumpToBottomPill` 默认 0→1：

| 参数 | 默认 | 作用 |
|---|---:|---|
| `Footer.Compact` | 1 | 1=上下文块条/百分比与费用合并到同一常驻行（窄宽退化）；0=回退费用单独成行（toast 仍浮层不撑高） |
| `ReplView.ScrollbarInteractive` | 1 | 1=滚动条注册 track/thumb 命中，支持 hover/点击轨道翻页/拖 thumb；0=仅绘制不交互 |
| `Inline.BottomAnchor` | 1 | 1=inline 实时帧高 `max(rows−1, 内容高)` 底部锚定；0=回退帧高=内容高 |
| `ReplNotifications.PreemptHigh` | 1 | 1=High 通知抢占正在展示的 Medium/Low（原条目回队尾保留计数/超时）；0=回退排队 |
| `ReplView.JumpToBottomPill` | 1（原 0） | 1=滚离底部显示回底胶囊并支持点击；0=关闭 |

既有相关参数：`UiStateController.NoPromptNoticeMs`=3000（复制/模式 toast 复用）、`Motion.ReducedMotion`=0、`Interaction.CopyFeedback`=1、`Interaction.ModeSwitchToast`=1、`ReplView.ScrollIndicator`=1、`Footer.ContextMeter`=1、`ReplNotifications.PriorityColor`=1。`docs/reference/params.md` 已由 `Sync-OrgReferenceDocs.py` 再生；`docs/README.md` task 计数 283 → 284。

## 4. 改动明细

### 4.1 源码

- **回底胶囊/滚动条交互/补全浮层/复制时长**：`ReplView.cs`、`MouseController.cs`。
- **页脚浮层/收敛/窄屏 compact**：`FooterBar.cs`、`FooterState.cs`（文档注释）。
- **inline 底部锚定/软重锚定/scrollback 保留/shrink**：`RenderController.cs`、`UiStateController.cs`、`ReplShellUiState.cs`、`InlineComposer.cs`、`ReplShell.cs`（注释）。
- **通知抢占/键盘翻页/帮助/动效收口**：`notifications/ReplNotifications.cs`、`InputController.cs`、`HelpPanel.cs`、`TuiMotion.cs`。
- **参数**：`native_tui/resources/tui_params.yml`。
- **门禁相关既有项**：`modules/abstractions/abstractions_protocol_tests/ProtocolRuntimeTests.cs`（`record = found!` 改 `found ?? new ProtocolObjectRecord()`）、`non_deliverables_tools/null_gate/null-forgiving-baseline.txt`（`ReplShellResizeTests` 9→8）。

### 4.2 测试

- **新增 10 个测试文件**：
  - `repl/FooterStabilityTests.cs`（浮层不撑高、静态引导不占行、告警不挤、窄屏 LoginError、reduced-motion 多帧一致）；
  - `repl/FooterCompactionTests.cs`（120 列合并行、仅 meter、告警压制块条、60 列不覆盖模式行、12 列仅百分比、toast 不增第三行）；
  - `terminal/InlineStabilityTests.cs`（scrollback 样式翻转忽略无重置、高帧收缩软重锚定无 ED3、增长追加、Reanchor ED2+CUP）；
  - `repl/InlineScrollbackPreservationTests.cs`（5 条退出路径 + 高度变化无 ED3、短会话底部锚定、24 行 compact 阈值边界不压 footer）；
  - `repl/ScrollInteractionTests.cs`（track 点击翻页、thumb 拖动、hover）；
  - `repl/SuggestionOverlayTests.cs`（建议浮层定位于消息区底、不参与高度、开合不顶输入框）；
  - `repl/JumpToBottomPillInteractionTests.cs`（胶囊默认开启/点击回底）；
  - `repl/NotificationPreemptionTests.cs`（High 抢占 Medium/Low、原条目回队尾、开关 0 排队）；
  - `repl/ScrollKeyboardTests.cs`（Shift/非 Shift PageUp/PageDown、空/单行翻页、多行保行首/行尾、inline 实时可滚）；
  - `repl/MotionAuditTests.cs`（ShouldAnimate 门控、reduced 帧一致）。
- **既有测试按新语义更新**：`FooterBarDynamicTests`、`FooterStatus418Tests`、`ReplComponentTests`、`ReplViewTests`、`RendererEnhancementsTests`、`ReplShellResizeTests`、`ReplShellIntegrationHelpTests`、`StartupLineRetireTests`、`WideConversationCenterLayoutTests`、`HitTestWiringTests`、`NotificationQueueTests`、`ModeSwitchToastTests`、`HelpPanelWrap423Tests`、`SelectionCopyFeedbackTests`、`JumpToBottomPillTests`、`InlineComposerTests`、`InlineShrinkGhostTests`（保留覆盖，仅调整期望/断言）。

## 5. 验证

- `dotnet build modules\apps\cli\JoinCode.csproj -c Debug --no-restore` → **0 警告 0 错误**（最终源码，含 compact 阈值修复；日志 `.xxx\task428_build2.log`）。
- `dotnet test native_tui\tests\NativeTui.Tests\NativeTui.Tests.csproj -c Debug --no-restore` → **4111/4111 通过**（基线 4050，净增 61；日志 `.xxx\task428_native_tests2.log`）。
- `NativeTui.Markdown.Tests` → **50/50**；`NativeTui.Host.Tests` → **211/211**；`test/unit/host.tests/Host.Tests.csproj` → **1663/1663**；`Composition.Tests`（`StatuslineCommandTest` 过滤，与 TASK427 同口径）→ **27/27**。
  - 备注：全量 `Composition.Tests` 仍有与本轮无关的既有失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`（按基线口径仅要求 `StatuslineCommandTest` 过滤通过）。
- `python .xxx\gates_parallel.py` → 见 5.1 最终复跑（提交前全绿）；首次 53/54 唯一红 `Verify-NullForgivingBudget` 已处理并同步基线。
- `docs/reference/params.md` 由 `Sync-OrgReferenceDocs.py` 再生；`docs/README.md` task 计数 283→284。

### 5.1 门禁结果

- `python .xxx\gates_parallel.py`：**54/54 通过**（`StyleGate`、`NullForgivingBudget`、`ConstClassification`、`LineEndings`、`TaskNumbering`、`DocMetadata --check-index`、`FeatureFlagCatalog` 等；日志 `.xxx\task428_gates2.log`）。
- 所有新增/修改 `.cs`、测试与本文档为 UTF-8 无 BOM + CRLF；`.xxx` scratch 未入库。

## 6. 真机验收（Windows Terminal + SendInput + mock rich）

环境：Windows Terminal Preview（Campbell 深色），mock 端点 `mock_418_demo.py 34567 rich`，脚本 `.xxx/wt_rec428.py`（复用 `wt_rec418`/`wt_rec423.launch` 与 `wt_rec427` 录制链）；最终二进制重录 main 120×36（36s）与 shortcuts 60 列（28s），媒体在 `.xxx/shots/task428-main.{mp4,gif}`、`task428-shortcuts.{mp4,gif}`，抽帧 `.xxx/shots/t428-*.png`。

| 场景 | 录像 / 动图 | 观察（抽帧逐张核对） |
|---|---|---|
| 主场景 120×36（384 帧，1116×628） | `.xxx/shots/task428-main.mp4` / `task428-main.gif`（1117KB，8fps） | ① 首屏空闲 footer 2 常驻行（模式行 + 块条/费用合并行在首轮 usage 后出现），toast `✦ 权限模式 · 无人值守` 叠加模式行右侧不增行；② `/` 打开/关闭建议浮层位于消息区底，不顶起输入框；③ 滚轮上滚出现右侧滚动条 gutter + 回底胶囊，`t428-main-scrolled.png`；④ hover 胶囊高亮（`t428-main-pill-hover.png`），点击回底并恢复钉底（`t428-main-pill-click.png`）；⑤ 拖拽复制 toast `已复制选中文本 · 20 字符`（`t428-main-copy.png`）；再次 Ctrl+C 合并 `x2`（`t428-main-ctrlc.png`）；⑥ 连续 Shift+Tab 到 High 模式 toast `✦ 权限模式 · 询问模式` 立即抢占复制 toast（`t428-main-preempt.png`）。 |
| 快捷键场景 60 列（336 帧，544×516） | `.xxx/shots/task428-shortcuts.mp4` / `task428-shortcuts.gif`（2777KB，8fps） | ① `/` 开合不顶起输入框，60 列长模式串不再被配置引导覆盖（`t428-shortcuts-slash-open.png`：静态引导放不下时隐藏）；② 帮助面板新增 pageup/pagedown 行（`t428-shortcuts-help.png`，60 列自然折两行不溢出）；③ 长输出运行/完成；Shift+Tab toast 左侧 compact `▶▶ 无人值守 已开启` + 右侧 `✦ 权限模式 · 无人值守` 不重叠（`t428-shortcuts-toast.png`）；④ 滚轮上滚 / PageUp / Ctrl+End 浏览与回底：滚动条 + 回底胶囊正常，页脚与输入框基线不跳（`t428-shortcuts-scrolled/pageup/ctrland.png`）。 |
| 折中/未覆 | — | 60 列拖拽复制未在 shortcuts 录到稳定 toast（彩色整块工具叶子易变成 hover/ClickExpand）；复制反馈证据见 main 120×36 的 `t428-main-copy.png`/`t428-main-ctrlc.png`。 |

### 6.1 ROI 基线稳定性（`.xxx/analyze_task428_roi.py`）

脚本以 ffmpeg raw gray 抽帧，取最下方两条长横线为输入框下/上边框，并测其下 footer 文本首末行。修复后对最终二进制两份录像结果：

- **main 120×36（384 帧）**：`inputTop` 120 帧 514 → 后 264 帧恒 495；`inputBottom` 120 帧 553 → 后 264 帧恒 534；`footerBottom` 全 384 帧恒 599。唯一几何 transition 在 frame120（首轮回复完成、usage/费用首次出现 → 页脚常驻合并行从无到有，属预期状态变化）；此后 toast/到期/`/` 开合/滚动/胶囊 hover/点击回底/复制/Ctrl+C/High 抢占期间输入框顶底与 footer 底完全不变。`footerTop` 有 7 帧 564 vs 563 的 ±1px 差异为文本首亮像素阈值（字形内容变化），非行几何位移。
- **shortcuts 60 列（336 帧）**：修复前 frames277–309 出现 `inputTop 381→400→381` 的 19px 跳变（根因：24 行终端浏览态帧高 rows−1=23 误触 compact）；引入 `ReplView.ViewportRows` 后重录，唯一 transition 在 frame167（首轮回复完成费用行出现），此后 169 帧 `inputTop=381 / inputBottom=420 / footerBottom=485` 恒定，覆盖 toast、滚轮上滚、PageUp、Ctrl+End 全链路。

## 7. 风险与回退

- 新增回退开关：`Footer.Compact=0`（费用单独成行）、`ReplView.ScrollbarInteractive=0`（滚动条只画不点不拖）、`Inline.BottomAnchor=0`（inline 实时帧高回退内容高）、`ReplNotifications.PreemptHigh=0`（High 回退排队）、`ReplView.JumpToBottomPill=0`（关闭胶囊，恢复原默认）；既有 `Motion.ReducedMotion`、`Interaction.CopyFeedback`、`Interaction.ModeSwitchToast` 等继续生效。P0 缺陷修复类行为（toast 不撑高、退出浏览不清 scrollback、scrollback 非布局变化不重置、补全 overlay/shrink 无残留、compact 阈值锚定终端行数）无专属回退开关。
- **宽度变化仍 FullReset/ED3**：终端列数变化触发 reflow 与内部滚动条失同步，保留原清屏路径兼容性；高度变化已改软重锚定（无 ED3）。
- **长会话帧高收缩**：统一走整帧软重锚定（ED2+CLEAR 无 ED3），输出字节略增但不擦历史。
- **静态配置引导**：`FooterHint` 配置引导仍每帧作为浮层（120 列常驻显示；60 列长模式串放不下时隐藏），未改成仅首帧/短时；如后续要做需同步 `StartupLayoutTests` 的 `FooterHint` 状态契约。
- **60 列拖拽复制**：未在 shortcuts 真机录到稳定 toast，非功能缺失（main 120×36 已验）；`PageUp/PageDown` 帮助行在 60 列自然折两行（不溢出）。
- **测试口径变化**：`StartupLineRetireTests` 一条实现序列 `Contains("\x1b[2K")` 断言随底部锚定/短会话不再收缩而放宽（残字清零由既有逐行一致断言覆盖）；`HitTestWiringTests` 命中数 33→35（+滚动条 track/thumb）。

## 8. 未覆盖 / 后续方向

- 静态配置引导改为短时 toast/仅首帧展示（需同步 StartupLayoutTests 契约）；
- 60 列拖拽复制在复杂折叠工具叶子上的命中语义（当前易触发 ClickExpand）可后续单独优化；
- 宽度变化 reflow 清屏（ED3）能否改软重锚定依赖终端 reflow 行为检测，后续评估；
- 全量 `Composition.Tests` 中既有 Hub 状态文案失败非本轮引入，待相应模块单独处理。
