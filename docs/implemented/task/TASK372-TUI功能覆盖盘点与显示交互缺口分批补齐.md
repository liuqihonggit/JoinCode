# TASK372 TUI 功能覆盖盘点与显示交互缺口分批补齐

- 状态：已完成（批次 1–6 已提交；台账 9 维持「不猜语义不接线」，10–13 已逐一核实并收口）
- 日期：2026-12-26
- 编号说明：原占用 TASK371，因 w1 的 PR #1175 已先合并 TASK371（全前台执行方案开关与 AB 实验落地）进 main，为避免 main 上出现重号导致 `Verify-TaskNumbering` 红，本台账改为 TASK372（内容不变）。
- 范围：`modules/apps/native_tui_host/`、`modules/apps/engine/adapters/BackgroundTaskEventPump.cs`、`modules/apps/engine/adapters/BridgeEventConsumer.cs`、`modules/apps/engine/adapters/SessionController.cs`、`modules/apps/engine/bridge/BridgeProtocol.cs`、`modules/abstractions/abstractions_primitives_interfaces/src/IEventConsumer.cs`、`modules/apps/cli/core/commands/core/BridgeServeCommand.cs`、`native_tui/src/NativeTui.Core/`、`native_tui/tests/`、`test/unit/host.tests/`、`resources/config/feature_flags/flags.yaml`、`native_tui/resources/tui_params.yml`

## 目标

先盘点 CLI 暴露的全部功能面，再对照 TUI 的显示与交互，找出「引擎有、TUI 看不到 / 摸不到」的缺口，按 显示断链 → 丢弃字段 → 交互空分派 的顺序分批补齐。每批独立编译、测试、真机验收、提交。

## 功能面盘点（数量快照）

| 面 | 数量 | 单一真相 |
|---|---|---|
| 入口级子命令 | 21 个节点 + 诊断入口 | `CliSubCommand.cs`、`CliCommandNodes.cs`、`resources/profiles/base/commands.yaml` |
| 斜杠命令 | 94 个 `[ChatCommand]`（16 分类） | `ChatCommandName.cs`、`SlashCommandCatalog.cs` |
| AI 工具节点 | 14 组约 680 个（最大为 github 173、agent 78、system 79） | `resources/tools/cli_groups.yaml`、`tool_catalog.yaml` |
| 全局标志 | 约 50 个（模式/输出/会话/权限/模型/超时/诊断） | `JccCliArg.cs`、`CliArg.cs` |
| TUI 斜杠命令 | 引擎目录全量注入；本地处理 5 类（`!cmd`、`/theme`、`/export`、`/exit`、`/model` `/vendor` 选择器） | `SlashCommandSource.cs`、`SubmitController.cs` |
| TUI 按键动作 | 105 个 Action，默认表 116 条绑定 | `KeybindingAction.cs`、`default_keybindings.yml` |
| 桥接事件 | 引擎→TUI 27 个 type，两侧一一对应，无未知丢弃 | `BridgeEvent.cs`、`modules/apps/engine/bridge/BridgeProtocol.cs` |

## 缺口台账

「已核实」指本人读源码或跑命令确认；「待核实」为盘点线索，动代码前必须先核实。

| # | 缺口 | 核实 | 批次 |
|---|---|---|---|
| 1 | `InProcessEventConsumer` 与 `BridgeEventConsumer` 的 `OnBackgroundTask` 被误删，泵的全部推送静默落入接口空实现，后台任务面板零数据；`NativeTui.Host.Tests` 编译失败 | 已核实（`CS1061`） | 1 |
| 2 | `PublishSwarmSnapshotsAsync` 无调用方，TUI 泵未注入 `ISwarmService` 与会话 ID，`swarm_updated` 实际不发 | 已核实 | 1 |
| 3 | TUI 泵缺 `IAgentWaker` / `ISteerInputMailbox` / 会话 ID，取消后台任务后不回灌主代理；会话 `/clear` 换代后按旧会话寻址 | 已核实 | 1 |
| 4 | `Demo.AutoSwarmDelayMs` 裸写时长，`Verify-FeatureFlagCatalog` 红 | 已核实 | 1 |
| 5 | `Retry.Reason`、`ToolResult.errorCode`、`OnDone.modelId/stopReason` 被丢弃，重试只显示次数不显示原因 | 已核实（进程内消费者） | 2 |
| 6 | 压缩只有完成事件，`OnStatus("compacting")` 无实现，压缩进行中不可见 | 已核实 | 2 |
| 7 | `BridgeProtocol` 未知类型诊断的合法清单只列 14 个（实际 27 个） | 已核实 | 2 |
| 8 | 默认键位表 `meta+p` / `meta+o` 命中 `ChatModelPicker` / `ChatFastMode`，`DispatchCtrlAction` 无对应分支，按键无反应 | 已核实 | 3（已接线） |
| 9 | `meta+t`（`ChatThinkingToggle`）、`ctrl+t`（`AppToggleTodos`）、`ctrl+shift+o`（`AppToggleTeammatePreview`）有绑定无分派，且无语义对应的命令或面板 | 已核实 | 待定（需先决定语义，见批次 3 判定表） |
| 10 | 主视图点击链接未接线（仅转录视图分派）；对话框打开期间鼠标事件被吞 | 已核实（①不成立：主视图点击链接已接线且有测试；②成立，已改为滚轮→↑↓ 路由） | 4（已收口） |
| 11 | 常驻区不显示费用与后台任务计数（费用仅 `/statusline` 模板与 `/cost`） | 已核实（且 `{cost}` 在 TUI 实际为空串——无数据源；已补 `session_cost` 真源） | 5（已收口） |
| 12 | `AppToggleBrief` / `AppToggleTerminal` / `VoicePushToTalk` 等仅声明未绑定 | 已核实：默认表不绑（与基准条件键一致）；`AppToggleBrief` 语义=`/brief` 已补分派；另两个无语义对应不接 | 4（已收口） |
| 13 | hook 执行、速率限制、会话状态变化、文件持久化、工具使用摘要有引擎回调但 TUI 未消费 | 已核实：速率限制与 Hook 三事件已补消费；会话状态/落盘/工具摘要经判定不消费（见批次 6 判定表） | 6（已收口） |

已排除：停止后台任务有 UI 入口（`x` / 后台面板经 `OnStopTask` → `StopBackgroundTask`），非缺口。
顺带修复：`NativeTui.Host.Tests.SlashCommandSourceTests.Load_GeneratedCatalog_ArgumentValuesFromEngineTruth` 为 main 遗留红测（DSG070 在 `ConfigAction` 新增 `where`/`check` 后断言仍为 4 值），已对齐引擎真值 6 值，见独立 fix 提交。

## 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 两侧消费者恢复 `OnBackgroundTask` 显式实现 | `BackgroundTaskEventPump` 全部快照与完成事件路径 | ✅ | ✅ 修复前 `NativeTui.Host.Tests` 编译失败（`CS1061`）；修复后 `InProcessEventConsumer*` 43/43、`BridgeEventConsumer*` + `BackgroundTaskEventPump*` 57/57 |
| 泵新增 `swarmService` 与 `sessionProvider` 注入、`CurrentSessionId`；`PublishSnapshotAsync` 回合结束边界追加蜂群快照 | `EngineSession.CreateBackgroundPump`、`BridgeServeCommand.CreateBackgroundTaskPump` | ✅ | ✅ 全仓编译 240 项目通过 |
| 子开关 `SwarmFormationTuiSnapshot`（父 `SwarmFormation`，默认开，fail_safe） | `PublishSwarmSnapshotsAsync` | ✅ | ✅ 单测 `SwarmSnapshot_FlagOffPushesNothing_FlagOnPushesTree`、`SwarmSnapshot_UsesLiveSessionFromProvider` |
| TUI 泵补注入 `IAgentWaker` / `ISteerInputMailbox` / 会话 ID | 取消后台任务回灌主代理、托管任务按当前会话过滤 | ✅ | ⚠️ 回灌路径需真实模型回合，未真机验证 |
| 真机自检入口 `--selftest-tui-background` | `jcc.exe --selftest-tui-background` | ✅ | ✅ 原样输出见下 |
| `Demo.AutoSwarmDelayMs` 登记 `tui_params.yml` | `NativeTui.Demo --auto-swarm` | ✅ | ✅ `Verify-FeatureFlagCatalog.py` 通过（65 开关 / 98 TUI 参数） |
| 桥接事件新增 `status`（`StatusChanged.Status`，null = 阶段结束），两侧协议与消费者（进程内 / stdio）实现 `OnStatus` | 自动压缩进行中：`SessionController.RunAutoCompactAsync` 与 `CompactCommand` | ✅ | ✅ `OnStatus_EnqueuesStatusChangedEvent`、`OnStatus_EmitsStatusEventLine`；真机自检收到 2 条 `[compacting, null]` |
| `ReplBridgeDriver` 把 `status=compacting` 路由为 spinner 文案「正在压缩上下文…」，阶段结束清除；显示开关 `JCC_NO_STATUS_MESSAGE` | spinner 行 | ✅ | ⚠️ 开关二值在单测层完成（`Apply_StatusCompacting_FlagOffKeepsVerb_FlagOnShowsAndClears`）；真机只验证到事件链，未在交互终端里目视 spinner 文案 |
| 重试提示追加失败原因：`Retry.Reason` 压单行并按 `Spinner.MaxReasonChars`（默认 80）截断，空原因不追加 | spinner 行 | ✅ | ✅ `Apply_Retry_EmptyReasonOmitted_MultilineReasonClipped` 等 4 条；⚠️ 需真实请求失败才能在终端触发，未目视 |
| `BridgeProtocol.SupportedEventTypes` 由 14 项补全为全部 28 项 | 未知事件类型的诊断提示 | ✅ | ✅ `BridgeProtocolTests` 通过 |
| `ChatModelPicker` / `ChatFastMode` 分派为等价键入 `/model` / `/fast`（`SubmitController.SubmitShortcut` 走 `SubmitCore` 全链） | 默认键位 `meta+p` / `meta+o`（此前表命中但无分派，按键无反应） | ✅ | ✅ 真机 TUI 窗口投递真实按键，修复前后对比见下 |
| 真机 TUI 驱动器支持 `alt+x`（直写 ESC + 字符，对齐真实终端的 Alt 组合） | `tui_driver.py key alt+p` | ✅ | ✅ 本次验收即其消费点 |
| 模态对话框滚轮路由：`MouseController.IsDialogModalOpen` 判定内滚轮合成 `UpArrow`/`DownArrow` 经既有模态按键链（权限/问答/命令确认/模型选择器/导出/快速打开/全局搜索/会话选择器/历史搜索/后台任务选中态，Help 保持主视图滚动） | `MouseController.HandleMouseEvent` | ✅ | ✅ 单测 3 条：模型选择器滚轮移焦点且主视图不滚、权限对话框滚轮移焦点、`PermissionPending_WheelEventsSwallowed` 回归仍绿 |
| `DispatchCtrlAction` 新增 `AppToggleBrief` → `/brief`（`SubmitShortcut` 全链；用户键位表可绑，默认表仍不绑）；`AppToggleTerminal`/`VoicePushToTalk` 不接 | `KeybindingAction.AppToggleBrief` | ✅ | ✅ `SlashShortcutKeybindingTests` 增 1 theory 分支（alt+b → /brief 上屏提交） |
| `IEventConsumer` 新增 DIM `OnSessionCost(decimal)` → `SessionController.RecordUsageForSession` 在 `RecordUsage` 后上报 `ICostTracker.GetSessionStatistics(sessionId).TotalCostUsd` | 两侧消费者 `OnSessionCost` 显式实现 → `BridgeEvent.SessionCost`（`session_cost`） | ✅ | ✅ `SessionControllerTests` 新测（Mock `ICostTracker`，验证上报在记账之后）；`InProcessEventConsumerTests`、`BridgeEventConsumerTests`、`BridgeEventExtensionContractTests` 契约锁定 |
| `ReplBridgeDriver` 路由 `SessionCost` → `FooterState.SessionCostUsd`；`FooterBar` 新增「后台任务 N 个运行中」「费用 $x.xxxx」两行（`FooterState.FormatCost` 与 `/cost` 同口径）；`BackgroundTaskPanel.RunningCount` 每帧由 `RenderController` 同步；`statusline {cost}` 接真源 | 常驻区右列、`/statusline` 模板 | ✅ | ✅ `FooterBarDynamicTests.BackgroundCountAndSessionCost_StackOnSeparateRows`、`ReplBridgeDriverTests.Apply_SessionCost_UpdatesFooterCost`、`SimulatedEngineExtensionTests`（Demo 费用累加） |
| 桥接事件新增 `rate_limit` / `hook_started` / `hook_progress` / `hook_response`（两侧 DTO 逐字段镜像；`SupportedEventTypes` 28→32 项）；两侧消费者实现 `OnRateLimit`/`OnHookStarted`/`OnHookProgress`/`OnHookResponse` | `SessionController` 既有 Hook/RateLimit 桥接回调 | ✅ | ✅ `RateLimitAndHookCallbacks_EmitEventLines`（JSON 行逐字节）、`RateLimitAndHookCallbacks_EnqueueEvents`、`RateLimitAndHookEvents_SerializeAndRead_Roundtrip` |
| `ReplBridgeDriver` 路由：`allowed` 静默、`allowed_warning`/`rejected` 入通知槽（含类型与本地 HH:mm 重置）；Hook 开始写 spinner「Hook {event}: {name} 运行中…」，结束清匹配文案，失败/取消入通知槽（含 outcome 与 exit code） | spinner 行、常驻区通知槽 | ✅ | ✅ `Apply_RateLimit_RejectedAndWarning_EnqueueNotification_AllowedSilent`、`Apply_HookStartedThenSuccessResponse_SetsAndClearsSpinner`、`Apply_HookResponseFailure_EnqueuesNotificationWithExitCode` |

## 验证记录

- 修复前复现：`dotnet test native_tui/tests/NativeTui.Host.Tests` → `error CS1061: "InProcessEventConsumer"未包含"OnBackgroundTask"的定义`。
- 修复后：`InProcessEventConsumer*` → `已通过! 失败: 0，通过: 43`；`host.tests --filter BridgeEventConsumer|BackgroundTaskEventPump` → `已通过! 失败: 0，通过: 59`。
- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 02:02.74`。
- 门禁：`Verify-JccaRegulation.py` 通过；`Verify-DocMetadata.py` 通过；`Verify-FeatureFlagCatalog.py` 通过。
- 真机 `JCC_ALLOW_DIRECT_FALLBACK=1 jcc.exe --selftest-tui-background` → exit=0，原样输出：

```
[bg] 接口投递 background_task → 收到 1 条
[bg]   kind=shell id=selftest-shell-1 desc=ping -n 30 state=running detail=已运行 3s
[bg] 影子蜂群提交 accepted=True shadow=True state=Queued | 影子模式：蜂群 swarm_B0_1_20261226125834 校验通过并已落记录，不启动蜜蜂、不发终态事件
[bg] SwarmFormationTuiSnapshot=0 → swarm_updated 0 条
[bg] SwarmFormationTuiSnapshot=1 → swarm_updated 1 条
[bg]   swarm=swarm_B0_1_20261226125834 formation=dag nodes=[bee-1:explore:pending] elapsedMs=66
[bg] BACKGROUND SELFTEST OK — 后台任务事件 1 条；蜂群快照 关=0 / 开=1
```

- 未验证路径：真实 TUI 画面内后台任务面板渲染（需真实模型回合产生后台任务）；取消后台任务后的主代理回灌。
- 批次 2：`NativeTui.Tests --filter ReplBridgeDriverTests|BridgeProtocolTests` → `失败: 0，通过: 101`；`host.tests --filter BridgeEventConsumer` → `失败: 0，通过: 30`；`Verify-EnvCatalog.py` → `环境变量词典通过：178 项`。
- 批次 2 真机（同一自检新增阶段状态一步）原样输出：

```
[bg] 接口投递 OnStatus(compacting)/(null) → 收到 status 2 条: [compacting, null]
```

- 批次 2 未验证路径：自动压缩与自动重试都需真实模型请求触发，spinner 文案未在交互终端目视。

## TUI 测试基线转绿

接手时 `NativeTui.Tests` 全量 34 条失败，分两类根因，均已处理：

| 根因 | 影响面 | 处理 |
|---|---|---|
| `KeyPressParser.TryParseNormal` 把 `TryParseControlCase` 对 ESC 的「不完整前缀」结果（false）落入下方控制字母兜底：ESC 被当 Ctrl 字母吞掉并返回 true，破坏「不完整前缀返回 false 且不消耗」契约 | 转义序列跨块到达时（快速连按、网络延迟、kitty 协议）ESC 被吃，剩余部分（如 `[97;5u`）作为普通字符泄漏进输入框；32 条按键/鼠标/Kitty 解析器与 `RawStdinPump` 测试 | ESC 在进入 `TryParseControlCase` 前单独分派并原样透传结果 |
| `ApplyCodeHighlight` 给色段样式带上代码块底色、刷帧层对比度护栏按格底色修正前景，测试仍写死修正前的样式/RGB | `MarkdownHighlightTests` 2 条、`MessageCursorTests` 1 条 | 期望改为表达意图：色段 = 前景 + 代码块底色且三色段互不相同；指针前景属于 suggestion 族（原色或护栏修正色）且不属 subtle 族 |

复现证据（修复前，真实解析器对同一输入的输出）：`1B,5B,31,3B -> ok=True kind=Unknown remaining=3`、`1B,5B,5B -> ok=True kind=Unknown remaining=2`、`1B,5B,3C -> ok=True kind=Unknown remaining=2`——四种不完整前缀都只吃掉 ESC 并返回 true。

## 验证记录（续）

- 解析器修复后 `NativeTui.Tests` 全量 → `已通过! - 失败: 0，通过: 3495`（修复前失败 34）。
- 解析器修复真机对比（真实 `jcc.exe --selftest-input`，同一 9 键原始字节流经 stdin 喂入；`split` = 逐字节写出、每字节间隔 30ms，强制每个转义序列与多字节字符跨读块到达）：

| 输入方式 | 修复前（已提交版本） | 修复后 |
|---|---|---|
| 连续字节流 | 未单独采集 | `INPUT SELFTEST OK — stdin 原始流 VT 全链（解码/前缀攒齐/paste 整块/修饰组合）全部通过` |
| 逐字节切分 | exit=1：`✖ 方向键 ESC[D → LeftArrow：实际 Unknown:`、`✖ 修饰组合 ESC[1;5D → Ctrl+LeftArrow：实际 Char:[`、`✖ 键总数：期望 9 实际 33（多余键：Char:;、Char:5、Char:D、Unknown:、Char:[、Char:2、Char:0、Char:0、Char:~、Char:中、Char:文、Char:粘、Char:贴、Char:内、Char:容…）` | `INPUT SELFTEST OK — stdin 原始流 VT 全链（解码/前缀攒齐/paste 整块/修饰组合）全部通过` |

原样输出：`.xxx/logs/si-split-before.txt`、`.xxx/logs/si-split-after.txt`、`.xxx/logs/si-final-plain.txt`、`.xxx/logs/si-final-split.txt`；喂入脚本 `.xxx/selftest_input_feed.py`。
- 未验证路径：真实终端（非管道 stdin）下的目视验收；`Win32ConsoleInputPump` 通道（控制台 API 读取，不经 `RawStdinPump`）未覆盖，其解析器与 `RawStdinPump` 共用同一 `KeyPressParser`。

## 批次 3：键位空分派接线

| 动作 | 默认键 | 判定 | 依据 |
|---|---|---|---|
| `ChatModelPicker` | `meta+p` | 已接线 → `/model` | `CommandPickerEngine` 拦截 `/model` 打开选择器 |
| `ChatFastMode` | `meta+o` | 已接线 → `/fast` | `FastCommand`：「切换快速模式」 |
| `ChatThinkingToggle` | `meta+t` | 不接 | 没有语义对应的命令（`/thinkback` 是另一功能），不猜 |
| `AppToggleTodos` | `ctrl+t` | 不接 | TUI 没有待办面板 |
| `AppToggleTeammatePreview` | `ctrl+shift+o` | 不接 | TUI 没有队友预览面板 |
| `ChatKillAgents` | `ctrl+x ctrl+k` | 不接 | 未核实引擎侧对应能力 |

验证：

- `NativeTui.Tests` 全量 → `已通过! - 失败: 0，通过: 3498`（新增 `SlashShortcutKeybindingTests` 3 条：绑定即提交等价命令、未绑定不触发）。
- 真机（`tui_driver.py launch` 独立控制台窗口启动真实 `jcc`，仓库外工作目录；对照：普通字符 `x` 出现在输入框，证明按键送达；修复前 `alt+p` 后输入框无孤立 `p`，证明 ESC+p 被当作 Meta 组合）：

| 按键 | 修复前（批次 3 之前的产物） | 修复后 |
|---|---|---|
| `alt+p` | 屏幕不变（仅输入框与页脚） | 对话区 `❯ /model`，下一行 `⎿  命令未执行：未登录 · 更新 DEEPSEEK_API_KEY 后重启 jcchub` |
| `esc` 后 `alt+o` | 屏幕不变 | 对话区 `❯ /fast`，下一行 `⎿  命令未执行：未登录 · 更新 DEEPSEEK_API_KEY 后重启 jcchub` |

原样屏幕缓冲：`.xxx/logs/tui-b3-before-0.txt`、`tui-b3-before-p.txt`、`tui-b3-before-po.txt`、`tui-b3-after-0.txt`、`tui-b3-after-p.txt`、`tui-b3-after-po.txt`。
- 覆盖路径：登录门拦截路径已覆盖（当前环境未登录）；登录后 `/model` 打开选择器、`/fast` 实际切换快速模式的路径未验证（需已登录会话）。
- 覆盖路径说明：成功路径（事件到达、开关两态）已覆盖；`background_task` 无失败分支（纯转发）；蜂群提交被拒分支自检会原样打印并返回 1。

<!-- 🤖 Auto Decision: 蜂群快照在回合结束边界随 PublishSnapshotAsync 一并推送而非另起定时器 / 增加独立请求类型；原因: 两个宿主已在回合 finally 调用该出口，零新增装配，且蜜蜂完成事件会唤醒新回合从而自然刷新；替代方案: ISwarmService 增加 变更事件 由泵订阅（改动契约层且需处理 Actor 线程到 UI 线程的交接，留待批次 3 按需做）；验证: 全仓编译 240 项目通过，泵单测 59/59，真机自检关=0 开=1。 -->

<!-- 🤖 Auto Decision: 后台任务断链按回归修复处理、不加开关；原因: 恢复的是被误删的既有契约方法，加开关等于给缺陷留后门；替代方案: 新开关包住 OnBackgroundTask（否决）；验证: 测试项目由编译失败转 43/43，真机接口投递收到 1 条。 -->

## 批次 4：交互遗漏收口（对话框滚轮 + AppToggleBrief）

台账 10 前半核实为「不成立」：`MouseController.HandleMouseEvent` 在 `IsMouseBlocked` 之前先走 `TryDispatchHitTestClick`，其内 `TryDispatchLinkClick` 先于 HitTest（主视图与 inline/视口两态渲染都把链接写入 `FrontBuffer.Links`），既有 `MouseWiringTests.ClickLink_InvokesOpenUrl_AndRespectsClickExpandSwitch` / `ClickInlineCodeFilePath_InvokesOpenFile` 全绿 → 无需改动。后半「对话框打开期间鼠标事件被吞」成立 → 改为对话框内滚轮合成 `UpArrow`/`DownArrow` 经既有模态按键链路由（点击/拖拽仍模态互斥）。

| 项 | 判定 | 依据 |
|---|---|---|
| 主视图点击链接 | 已接线（非缺口，台账销账） | `MouseController.TryDispatchHitTestClick` + 既有链接测试 |
| 对话框内滚轮 | 已接线 | `IsDialogModalOpen` 覆盖权限/问答/命令确认/模型选择器/导出/快速打开/全局搜索/会话选择器/历史搜索/后台任务选中态；帮助面板静态无滚动面保持主视图滚动 |
| `AppToggleBrief` | 已接线 → `/brief` | `BriefCommand`「切换简要消息模式」语义一致（`SubmitShortcut` 全链） |
| `AppToggleTerminal` / `VoicePushToTalk` | 不接 | TUI 无终端面板；`/voice` 是开关式语音输入，不等价于按键通话（不猜语义） |

验证：

- `NativeTui.Tests` 全量 → `已通过! - 失败: 0，通过: 3501`（新增 3 条：模型选择器滚轮移焦点且主视图 `ScrollTop` 不变、权限对话框挂起滚轮移动焦点档位、`alt+b` → `/brief`）。
- 真机：`NativeTui.Demo`（SimulatedEngine）经 `tui_driver.py launch --exe ...` 在真实控制台窗口启动并截图（`.xxx/logs/demo-launch.png`）；本次自动化会话内 `AttachConsole` 返回 err=6，tui_driver 的键鼠注入不可用，滚轮/按键交互未在真机窗口目视，由单测覆盖。登录后选择器/滚轮路径同样依赖已登录会话，未目视。

## 批次 5：常驻区可见性（后台任务计数 + 会话费用）

- 费用真源：`IEventConsumer` 新增 DIM `OnSessionCost(decimal)`（既有实现方零改动）→ `SessionController.RecordUsageForSession` 在 `RecordUsage` 之后读取 `ICostTracker.GetSessionStatistics(_sessionId).TotalCostUsd` 上报（含恢复的会话累计与本回合费用）。
- 协议：两侧 `BridgeEvent.SessionCost(decimal CostUsd)`（`session_cost`），`SupportedEventTypes` 28 项。
- 展示：`ReplBridgeDriver` → `FooterState.SessionCostUsd`；`FooterBar` 追加「费用 $x.xxxx」行（`FooterState.FormatCost` 与 `CostCommand.FormatCost` 同口径：≥$0.5 两位小数，否则四位小数）；`statusline {cost}` 由恒空改为真值。
- 后台任务计数：`BackgroundTaskPanel.RunningCount`（遍历无分配）→ `RenderController` 每帧写 `FooterState.BackgroundRunningCount` → `FooterBar` 追加「后台任务 N 个运行中」行（0 不渲染）。
- Demo：`SimulatedEngine` 每回合完成在 `token_usage` 后追加 `SessionCost`（每回合 +$0.0123，跨回合累加），Demo 窗口可直接目视费用行。

验证：

- `NativeTui.Tests` → `已通过! - 失败: 0，通过: 3509`；`NativeTui.Host.Tests` → `198/198`；`Host.Tests --filter "BridgeEventConsumer|SessionControllerTests"` → `73/73`。
- 新增测试：`FooterBarDynamicTests.BackgroundCountAndSessionCost_StackOnSeparateRows`（含 `FormatCost` 边界 0.4999/0.5/1.5）、`ReplBridgeDriverTests.Apply_SessionCost_UpdatesFooterCost`、`BridgeEventExtensionContractTests.SessionCost_SerializeAndRead_Roundtrip`、`InProcessEventConsumerTests.OnSessionCost_EnqueuesSessionCostEvent`、`BridgeEventConsumerTests.OnSessionCost_EmitsSessionCostEventLine`、`SessionControllerTests.StreamResponseAsync_MainAgentPath_EmitsSessionCostAfterRecordingUsage`、`SimulatedEngineExtensionTests.Advance_ToCompletion_EmitsAccumulatedSessionCostBeforeCompleted`。
- ⚠️ 未目视：Demo 窗口的真实回合费用行渲染（同上，自动化会话内键鼠注入不可用）；`/cost` 与常驻区数值同源（同一 `ICostTracker` 会话累计），但未在真实登录会话中截图对照。

## 批次 6：引擎回调消费（速率限制 + Hook 生命周期）

| 引擎回调 | 判定 | 说明 |
|---|---|---|
| `OnRateLimit(status, resetsAt, type)` | 消费 | `rate_limit` 事件；`allowed` 静默，`allowed_warning`/`rejected` 入通知槽（含限制类型与本地 HH:mm 重置时刻） |
| `OnHookStarted/Progress/Response` | 消费 | `hook_started`/`hook_progress`/`hook_response` 事件；开始写 spinner「Hook {event}: {name} 运行中…」，结束清匹配文案；`outcome != success` 入通知槽（含 outcome 与 exit code）；`hook_progress` 无独立展示面，消费以保事件链完整 |
| `OnSessionStateChanged` | 不消费 | TUI 回合状态由 `turn_started`/`turn_completed`/`turn_interrupted` 驱动，等价状态机已存在（`IsBusy`），再加一份会双写冲突 |
| `OnFilesPersisted` | 不消费 | 引擎内部落盘确认，无用户可见价值（当前 TUI 也不展示持久化细节） |
| `OnToolUseSummary` | 不消费 | 内容为工具名摘要（每回合完成拍发），TUI 已逐条渲染 `tool_call`/`tool_result` 行，上屏只重复 |

验证：

- `NativeTui.Tests` → `已通过! - 失败: 0，通过: 3509`（新增 4 条：3 条 Driver 路由 + 1 条契约 roundtrip）；`NativeTui.Host.Tests` → `198/198`（新增 1 条 InProcess 映射）；`Host.Tests --filter "BridgeEventConsumer|SessionControllerTests"` → `73/73`（新增 1 条 JSON 行逐字节断言）。
- 协议两侧字段逐字节对齐：`RateLimit(status,resetsAt,rateLimitType)`、`HookStarted(hookId,hookName,hookEvent)`、`HookProgress(...,stdout,stderr)`、`HookResponse(...,output,stdout,stderr,exitCode,outcome)`，`HookId` 取 `Value` 字符串化。
- ⚠️ 未真机目视：速率限制与 Hook 事件需要真实限流/已配置 hook 的模型回合，当前未登录环境无法触发；链路正确性由两侧消费者映射测试 + Driver 单测覆盖。

## CI 收口（PR #1176）

首轮 CI 3 红及根因：

| 失败 job | 根因 | 修复 |
|---|---|---|
| `Module order (CLI)` / `Module order (CLI + GUI)` | 数值常量分类台账门禁报 4 个未登记常量（前序 TUI 批次新增的布局/无障碍阈值与蜂群空壳守卫） | 台账补登 `MarkdownLayout.minColWidth`（表格列宽收缩保底）与 `ReplView.minDimContrast` / `minNormalContrast`（WCAG 2.1 AA 3:1 / 4.5:1 阈值）为 `internal`；删除 `SwarmGroupItem` 被 `RegisterVisibleHitTargets` 取代的无调用空壳 `RegisterHitTargets` 及其 `screenRowsGuard` 常量；`Verify-ServiceClassification.py --write` 基线抬到 1097（`OnSessionCost` 新接口声明） |
| `Unit - apps-tools` | `SessionControllerMainAgentPersistenceTests.MainAgentPath_CompleteUsage_RecordsCostWithSessionAndFallbackModel` 红：`RecordUsageForSession` 假定 `ICostTracker.GetSessionStatistics` 必返回非空，未配置统计的 mock/精简实现返回 null → 回合完成 NRE | `RecordUsageForSession` 改为统计非空才调用 `OnSessionCost`；补回归测试 `StreamResponseAsync_MainAgentPath_NullCostStatistics_DoesNotThrowOrEmitSessionCost` |

验证：`NativeTui.Tests` 3509/3509；`NativeTui.Host.Tests` 198/198；`Host.Tests` 全量 1598/1598；Module order 门禁 10 项脚本全部 exit=0（`Verify-ConstClassification.py` 378 项在册）。
