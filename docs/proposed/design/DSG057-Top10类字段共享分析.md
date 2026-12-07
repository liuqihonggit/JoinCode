# DSG057 Top10 类字段共享分析

- 状态：implemented（共享提炼已实施；逻辑拆分另行立项）
- 日期：2026-12-06
- 目标：**提炼共享类型优先，逻辑优化第二**。只分析 Top10 字段大户中「相同/同义字段」的共享机会，不直接实施。
- 数据来源：`Verify-ClassFieldCount.py` 基线（`.xxx/logs/class-field-count-report.md`）+ 字段明细（`.xxx/logs/top10-fields.txt`、`.xxx/logs/top10-related-fields.txt`）。

## 0. 结论摘要（按共享价值排序）

| 优先级 | 共享类型建议 | 涉及类 | 重复规模 | 提炼方式 |
|---|---|---|---|---|
| P0 | `ColorTokens` / `ThemePalette` | Theme(71 Color) ↔ TerminalColors(70 RgbColor) | **68 个色 token 完全同值** | token 枚举 + RgbColor 单一来源；Theme 从 palette 生成 |
| P0 | `CoreServiceSet` | CommandServices(37) ↔ EngineServiceContext(26) | **23 个同名同类型服务属性** | 组合 record + 转发属性 |
| P1 | `AsyncResultQueue<T>` | ReplShell 内 4 处 | 4 组 `ConcurrentQueue<T>` 同构 | 泛型类 |
| P1 | `SdkSessionInfo` / `ResponseAccumulator` / `SdkPendingEvents` | CliEventConsumer | 8+3+3 字段同构 | 3 个 record |
| P1 | `ProcessExecutionState` / `ProcessTimers` | SystemActuatorCommandContext（ActorBase 同模式） | 2 TCS、3 Timer、Process/Cts/Stopwatch/Status | record + 生命周期封装 |
| P2 | `ToolFilter` | CommandLineOptions ↔ SubAgentOptions | AllowedTools/DisallowedTools vs AllowedTools/DeniedTools | record |
| P2 | `SuggestionState<T>` / `ScreenBuffers` / `ReplClocks` | ReplShell 内同构组 | 2+4+3 字段 | record |
| P2 | `OutputMode` / `SkipFlags` | CommandLineOptions | 6 + 7 字段 | 枚举 + record |
| P3 | 类内「私有字段 + 公开副本」清理 | ReplShell | 20+ 对 | 单一自动属性 |

## 1. P0：Theme ↔ TerminalColors（最大共享）

### 证据

- `Theme`（`native_tui/src/NativeTui.Core/Theme.cs`）：`record Theme`，71 个 `Color` 属性，`Dark` / `Light` 两个实例。
- `TerminalColors`（`modules/apps/cli/core/display/TerminalColors.cs`）：80 个 `static readonly RgbColor` 字段。
- 逐值比对：**68 个 token 语义与 RGB 完全相同**，仅命名/类型不同：
  - `JoinCode(215,119,87)` ↔ `Theme.Claude`
  - `JoinCodeShimmer` ↔ `ClaudeShimmer`
  - `SpinnerBlue` ↔ `ClaudeBlueForSystemSpinner`
  - `StatusSuccess` ↔ `Success`、`StatusError` ↔ `Error`、`StatusWarning` ↔ `Warning`
  - `SelectionBackground` ↔ `SelectionBg`、`BashMessageBackground` ↔ `BashMessageBackgroundColor`
  - `SubAgentRed..Cyan` ↔ `RedForSubagentsOnly..CyanForSubagentsOnly`
  - Rainbow 全系列、Diff 全系列、背景色系列等（完整清单见附录脚本输出）

### 共享建议

1. 新建 `ColorTokens`（如 `JoinCode.Abstractions...` 或 TUI Core）：
   - `enum ColorToken` 或 `IReadOnlyDictionary<ColorToken, RgbColor>`；
   - `ThemePalette` record：`RgbColor` 唯一数据源（Dark/Light 两套）。
2. `Theme` 保留 `Color` 类型属性（渲染层），但构造时 `Theme.Dark = ColorPalette.Dark.ToTheme()`；`Theme` 类不再重复定义 RGB 字面量。
3. `TerminalColors` 的 static readonly 改为从 palette 取值（对外签名不变，调用点零改动）。
4. 收益：68 处重复 RGB 只保留一份；调色一处生效；Dark/Light 差异集中。
5. 风险：Theme 属性被大量引用——保留全部属性名；先做「TerminalColors 从 Theme 取值」的兼容改造，再考虑反向统一。

## 2. P0：CoreServiceSet（服务集合重复）

### 证据

`CommandServices`（37 属性）与 `EngineServiceContext`（26 属性）**23 个同名同类型属性**：

```
BridgeClient, BriefModeService, ClipboardService, CronTaskStore, ExecutionSettingsProvider,
FileOperationTracker, GoalEngine, GoalRegistry, HookConfigurationManager, MemoryManagementService,
PermissionManager, PluginManager, RateLimitTracker, ServiceProvider, SessionTagService,
SimpleModeService, TaskService, ThinkingStore, TodoService, UsageTracker, WorkflowConfig,
WorkflowTaskExecutor, WorkspaceService
```

### 共享建议

- 新建 `CoreServiceSet` record（23 个可选服务属性）。
- `CommandServices` / `EngineServiceContext` 各持有 `CoreServiceSet Core { get; }`；现有属性改为转发（或批量改调用点 `services.Core.GoalEngine`）。
- 收益：消除 23×2 声明；服务装配点单一；测试可直接构造 `CoreServiceSet`。
- 风险：`CommandServices` 被命令代码大量直接访问，优先保留转发属性，避免大范围改调用点。

## 3. P1：ReplShell 内部同构字段

### 3.1 AsyncResultQueue<T>（4 处）

`_bashResults`、`_explanationResults`、`_exportFileResults`、`_clipboardImageResults` 均为 `ConcurrentQueue<T>` + 异步结果消费模式。

建议：`AsyncResultQueue<T>`（Enqueue/TryDequeue/WaitAsync），替换 4 组字段及重复取结果代码。

### 3.2 建议态 SuggestionState<T>（2 组）

`_atSuggestions + _atSuggestionIndex + _atSuppressedToken` 与 `_shellSuggestions + _shellSuggestionIndex` 同构。

建议：`SuggestionState<T>(Items, Index, SuppressedToken)` record。

### 3.3 屏幕缓冲 ScreenBuffers

`_front / _back / _blankPrev / _prevOverride` 四个 `Screen?` —— 建议 `ScreenBuffers` record。

### 3.4 时钟组 ReplClocks

`EscClock / IdleClock / WheelClock` 三个 `Func<long>` —— 建议 `ReplClocks` record。

### 3.5 私有字段 + 公开副本（20+ 对）

`_view/View`、`_input/Input`、`_permission/Permission`、`_commandDialog/CommandDialog`、`_askQuestions/AskQuestions`、`_modelPicker/ModelPicker`、`_suggester/Suggester`、`_history/History`、`_cursorNav/CursorNav`、`_transcript/Transcript`、`_alternateScreen/AlternateScreen`、`_commandUsage/CommandUsage`、`_globalSearchDialog/GlobalSearchDialog`、`_idleReturnDialog/IdleReturnDialog`、`_vimEngine/Vim`、`_helpOpen/IsHelpOpen`、`_transcriptMode/IsTranscriptMode`、`_backgroundTaskDetailOpen/IsBackgroundTaskDetailOpen`、`_externalEditorActive/ExternalEditorActive`、`_externalEditorTask/ExternalEditorTask`、`_clipboardImageTask/ClipboardImageTask`、`_inputMode/InputMode`、`_selection/Selection`、`_attachments/Attachments`。

建议：统一为 `public T X { get; private set; }`，删除私有字段副本；先做无行为变化的一对一替换。

## 4. P1：CliEventConsumer 内部聚合

| 建议类型 | 字段 | 说明 |
|---|---|---|
| `SdkSessionInfo` | `_tools/_skills/_agents/_betas/_slashCommands/_plugins/_mcpServers/_model/_version/_apiKeySource/_outputStyle/_fastModeState/_includePartialMessages` | 会话初始化信息一次性写入 |
| `ResponseAccumulator` | `_fullResponse/_thinkingContent/_isFirstToken` + `FullResponse/ThinkingContent/IsFirstToken` 转发 | 流式文本累积 |
| `SdkPendingEvents` | `_pendingBlocks/_pendingToolResults/_permissionDenials` | 待发送事件块 |

## 5. P1：ProcessExecutionState（SystemActuatorCommandContext）

- `_resultTcs` 与 `_exitTcs` 同为 `TaskCompletionSource<SystemActuatorExecutionResult>` → `ProcessCompletion` record。
- `_timeoutTimer/_assistantTimer/_sizeWatchdogTimer` 三个 `Timer?` → `ProcessTimers` record。
- `_process/_processCts/_stopwatch/_status/_isDisposed` → `ProcessExecutionState`（Process/Cts/Stopwatch/Status）。
- `ActorBase` 的 `_inputChannel/_outputChannel/_consumerTask/_cts/_backpressure/_watermarkMonitor/_idempotencyGate/_waitGraphTracker/_retryEngine/_inFlightTracker` 可按职责分为 `ActorChannels` / `ActorHealth` / `ActorGuards` —— 与 `ProcessExecutionState` 共享「生命周期状态」抽象。

## 6. P2：其余共享

- `ToolFilter`：`CommandLineOptions.AllowedTools/DisallowedTools` ↔ `SubAgentOptions.AllowedTools/DeniedTools`（同语义不同名）。
- `OutputMode`：`CommandLineOptions` 的 `JsonOutput/OutputFormat/InputFormat/IsJsonMode/IsStreamJsonInputMode/IsStructuredOutputMode` 6 字段合并为枚举，消除组合不一致。
- `SkipFlags`：7 个 `Skip*` bool → record。
- `SystemPromptProviderOptions`：`HasTodoTool/HasTaskTool/HasTeamTools/HasSendMessage` → `ToolAvailability`；`OutputStyle/OutputStyleUserDir/OutputStyleProjectDir` → `OutputStyleConfig`；`CompanionName/CompanionSpecies` → `CompanionInfo`。
- `AppDataConstants`：已是 `AppDataPaths` 的**遗留转发层**（源码注释自标遗留），不是重复数据源；建议后续删除该遗留层（需单独决策），而非新建共享类型。

## 7. 逻辑优化（第二优先，暂不展开）

1. `ReplShell`（150）按职责拆：输入/建议、对话框、渲染缓冲、后台查询、导出/搜索。
2. `CodeIndexer`（32）按组件分组：搜索、图分析、持久化、可视化。
3. `ActorBase`（32）按运行时块拆分。
4. `CommandServices`/`EngineServiceContext` 服务分组（在 CoreServiceSet 之后）。

## 8. 建议实施顺序

1. **Theme/ColorTokens 统一**（P0，纯值共享，保留属性名）
2. **CoreServiceSet**（P0，23 个重复属性）
3. **ReplShell 私有字段副本清理 + AsyncResultQueue/SuggestionState**（P1）
4. **CliEventConsumer 三聚合**（P1）
5. **ProcessExecutionState**（P1）
6. **逻辑拆分**（第二优先，另行立项）

## 附录

- 字段明细：`.xxx/logs/top10-fields.txt`
- 关联类字段：`.xxx/logs/top10-related-fields.txt`
- 色值对比脚本输出：见本文 §1 与执行记录（68/70 可对齐）

## 9. 实施记录（2026-12-06）

| 项 | 实施 | 验证 | Commit |
|---|---|---|---|
| P0-1 Theme ↔ TerminalColors | 67 个同值色 token 改为从 `Theme.Dark` 派生；TerminalColors 保留对外字段 | 70 字段值零变化；Theme 测试 76/76 | `de7568347` |
| P0-2 CoreServiceSet | 23 个共享服务属性提取；CommandServices 转发兼容、EngineServiceContext 收敛为 Core 组合 | 全仓编译；Composition 1205/1205；Host 3/3 | `bfd0c2cb2` |
| P1 CliEventConsumer | `SdkSessionInfo` / `ResponseAccumulator` / `SdkPendingEvents` 三组聚合 | CliEventConsumer 9/9 | `9f1269d49` |
| P1 SystemActuatorCommandContext | `ProcessCompletion` / `ProcessTimers` 聚合 | SystemActuator/Shell 41/41 | `0eba7ed98` |
| P1 ReplShell 队列 | 5 组 `ConcurrentQueue<T>` 统一为 `AsyncResultQueue<T>` | NativeTui 3447/3447 | `b7d90507e` |

Top5 复检（完成后）：`ReplShell 150`、`Theme 71`、`AppDataPaths 58`、`CommandLineOptions 42`、`SystemPromptProviderOptions 33`。
其中 Theme/AppDataPaths/CommandLineOptions/SystemPromptProviderOptions 为 Record/ConfigLike（巡检规则不设上限）；ReplShell 剩余字段需要**逻辑拆分**（第二优先，另行立项）。


## 10. 第二轮实施记录（2026-12-06 — 已知问题 + 深度重构）

### 已知问题
| 项 | 实施 | Commit |
|---|---|---|
| verify 脚本硬编码 `D:\project\w1` | ROOT 改为脚本相对定位（parents[3]） | `881d545b1` |
| ReasoningRound 零生产引用死组件 | 归档 `ReasoningRound.cs` 与测试 | `881d545b1` |
| mainAgent 路径无循环检测 | QueryEngine 内建检测：同签名工具连续 3 次警告、5 次强停；Guardian 经 QueryOptions 透传 | `282de13d7` |
| DSG055 文档自指污染/快照语义 | 验收记录改用仓库不存在的随机任务名；Pass 快照说明修正 | 见 DSG055 |

### 深度重构（逻辑拆分第二优先）
| 类 | 实施 | 字段变化 | Commit |
|---|---|---|---|
| ReplShell | 建议态 + 屏幕缓冲聚合 | 150 → 144 | `032ca890c` |
| ReplShell | 渲染运行态 + 交互 UI 态聚合 | 144 → 113 | `0ad9044c6` |
| ReplShell | 对话框挂载态 + 后台任务态聚合 | 113 → 94 | `ae94cb85d` |
| ReplShell | 输入协作态 + 宿主回调聚合 | 94 → 83 | `ee170ae37` |
| CodeIndexer | 组件/嵌入/自动加载三组聚合 | 32 → 9 | `2b019012b` |
| ActorBase | 通道/背压/幂等/等待图/重试/在飞跟踪聚合 | 32 → 11 | `d42a46fc8` |

验证：全仓 16 域编译通过；NativeTui 3447/3447；AsyncLock 241/241；CodeIndex 92/92；QueryEngine/Loop 233/233 + 156/156；Composition 1205/1205；真机循环检测第 3/4/5 次重复警告、第 5 次强制结束。


## 11. 第三轮实施记录（2026-12-06 — 力度加大：多行为类深度聚合）

| 类 | 聚合 | 字段变化 | Commit |
|---|---|---|---|
| SystemActuatorCommandContext | 配置 + 运行态 | 21 → 9 | `b93f73388` |
| BridgeWorkPollLoop | 依赖 + 运行态 | 23 → 2 | `75eae0522` |
| GoalEngine | 依赖 + 运行态 | 23 → 2 | `56b680b1b` |
| PluginManager | 依赖 + 运行态 | 22 → 2 | `c0aabd3d6` |
| CliSession | 依赖 + 运行态 | 18 → 6 | `1d22a3f7a` |
| ReplBridgeDriver | 视图依赖 + 流式运行态 | 23 → 2 | `91088dfa4` |
| SessionController | 依赖 + 运行态 | 20 → 3 | `ea7c1afa5` |

验证：各域定向测试通过（SystemActuator 41、Bridge 8、Goal 34、Plugin 68、Host 46、NativeTui 3447）；全仓 16 域编译通过。
Top12 复检：ReplShell 83 / Theme 71 / AppDataPaths 58 / CommandLineOptions 42 / SystemPromptProviderOptions 33 / CurrentSettings 29 / AggregatedInsightData 28 / ChatStreamEvent 26 / EngineServiceContext 26 / QueryMiddlewareContext 26 / BridgeMain 26 / QueryStreamChunk 25 —— 除 ReplShell（协作者对象）外均为 Record/ConfigLike/DTO，按规则不再计数治理。


## 12. 第四轮实施记录（2026-12-06 — ReplShell 渲染协作体）

- `ReplRenderCollaborators`：Theme/View/Spinner/Pool/Clock/InlineComposer/ViewportProbe/Composer/TokenUsage/CommandUsage/ModeReasserter/SuggestionBox 共 12 字段 → 1（`c39de6c4e`）。
- ReplShell 字段轨迹：150 → 83（PR893）→ 72（本轮）；剩余为构造注入的引擎/驱动器/输出/转录/权限等非空协作对象，需方法级拆分（第二优先、另行立项）。
- 验证：NativeTui 3447/3447；全仓 16 域编译通过。


## 13. 第五轮实施记录（2026-12-06 — ReplShell 方法级迁移）

按用户指令「把方法迁移到对应的类上面」，把 ReplShell 六个 partial 的行为迁入独立嵌套控制器（持有宿主引用，状态零暴露）：

| 源文件 | 方法数 | 迁入 | Commit |
|---|---|---|---|
| ReplShell.Mouse.cs | 8 | MouseController | `c386a11e6` |
| ReplShell.Render.cs | 9 | RenderController | `3e9942bbb` |
| ReplShell.Input.cs | 12 | InputController | `e68658267` |
| ReplShell.Dialogs.cs | 24 | DialogController | `2af453ca7` + `a3e70cadd` |
| ReplShell.Interactions.cs | 37 | InteractionController | `919f83980` |
| ReplShell Vim 组 | 6 | VimController（新文件 ReplShell.Vim.cs） | `c8cbfb460` |

共 96 个方法迁出 ReplShell 主类；ReplShell.cs 仅保留主循环/生命周期编排及转发。验证：NativeTui 3447/3447；全仓 16 域编译通过。


## 14. 第六轮实施记录（2026-12-06 — 方法迁移扩展）

在第五轮 96 方法基础上继续迁移：
| 源 | 方法数 | 迁入 | Commit |
|---|---|---|---|
| ReplShell 状态/UI 组 | 20 | UiStateController | `912c3b35a` |
| ReplShell 问答组 | 5 | AskQuestionController | `664632f07` |
| ReplShell 权限/命令组（含 BeginPermissionRequest 2 重载） | 15 | CommandFlowController | `687199c1c` |
| ReplShell 提交/后台查询组 | 6 | SubmitController | `5bdfeb2bc` |

累计方法迁移：**142 个方法 / 10 个控制器**（Mouse/Render/Input/Dialogs/Interactions/Vim/UiState/AskQuestion/CommandFlow/Submit）。ReplShell.cs 仅保留 `Run`/`SeedContent`/`SeedHistory`/`DrainEngine`/`AttachEngineServices`/`HandleEscape`/`RestoreInterruptedInput` 等核心编排作为壳。

验证：NativeTui 3447/3447；全仓 16 域编译通过。


## 15. 第七轮实施记录（2026-12-06 — Lifecycle 迁移）

- `AttachEngineServices` / `SeedHistory` / `SeedContent` / `RestoreInterruptedInput` / `HandleEscape`（5 方法）→ `LifecycleController`（`4c050ea50`）。
- 累计方法迁移：**147 方法 / 11 控制器**。
- 尝试 `BridgeMain`（26 字段）服务/运行态聚合：因其协作类（BridgeEnvironmentRegistrar/BridgeShutdownHandler/BridgeWorkHandler/BridgeLoopRunner 等）直接访问 BridgeMain 的 internal 字段，聚合会产生 264 处跨文件错误，已回退。**约束记录**：字段聚合前须先把字段访问方（协作类）改为通过统一状态对象访问。
- 验证：NativeTui 3447/3447；全仓 16 域编译通过。


## 16. 第八轮实施记录（2026-12-06 — ReplHostState）

- ReplShell 宿主 UI 状态聚合：搜索/帮助/输入模式/通知/权限/终端状态/启动行/排队输入等 13 字段 → `ReplHostState` 1 字段（`331c3fe05`）。
- ReplShell 字段轨迹：150 → 83 → 72 → 63；Top1 变为 `Theme 71`（Record/ConfigLike，按治理规则不处理）。
- 剩余 ReplShell 字段为 11 个控制器 + 构造注入协作对象（engine/driver/output/banner 等）；进一步需先迁移协作类的字段访问方式。
- 验证：NativeTui 3447/3447；全仓 16 域编译通过。


## 17. 第九轮实施记录（2026-12-06 — 类级单一职责优化）

| 类 | 优化 | 验证 |
|---|---|---|
| AgentServiceImpl | 可选依赖聚合为 `AgentServiceDependencies`，运行态聚合为 `RuntimeBundle`（23 → 12 字段） | Agents 656/656；实际启动 jcc.exe（--version / -p PONG 基线） |
| DshHostServices | 按域拆分为 5 个服务组（工作区/模型/交互/执行/流），保留转发 API | NativeGui Core 323/323、Host 46/46；实际启动 NativeGui.Host.exe（存活 4s 后正常停止） |
| BridgeMain | 服务/运行态聚合，协作类改走 `Services`/`Run` 访问面（26 → 3 字段） | Bridge 639/639；实际运行 Bridge FastRunner（10/10） |
| 巡检脚本 | 口径修正：`=>` 转发属性不计入字段（避免误报） | Top12 全部为 DTO/Config，行为类退出榜单 |
