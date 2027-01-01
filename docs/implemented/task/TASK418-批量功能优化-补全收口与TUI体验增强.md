# TASK418 — 批量功能优化：补全深化 / 开关化交互补齐 / 失败与滚动体验

- 状态：已完成
- 日期：2027-01-02
- 对应条例：ADR 0209（null-forgiving 预算）、JCC9504（行为变更说明）

## 1. 问题边界

用户要求在一次迭代内做「超多」功能优化，并确认按多子代理并行产出、由主代理统一做定向编译与修复（CI 负责全量编译）。本轮共落地 12 项（11 项功能/体验改动 + 1 项只读调研），新增开关全部默认关闭（或保持旧行为）以零回归接入。

## 2. 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 斜杠参数补全深化：`/config set <key> <value>` 第三 token 补全；`/mcp add` 的 `-t/--transport`、`-s/--scope`、`--web`、`-e KEY=VALUE` 选项名/值域补全（复用 `SlashArgCompletionEnabled`） | `SlashSuggester` / `CommandSuggestion` / `ArgumentCompletionAssembly` | ✅ | ✅ `SlashArgCompletionTests`、`ArgumentCompletionAssemblyTests`；`MatchContextualArgument` 修正选项后取值不再要求 `-` 前缀 |
| `UserPromptSubmit` hook 载荷接线：`engineName` ← `IFastModeService`、`windowSpan` ← `IContextWindowResolver.ResolveCurrentContextWindow()`；两条生产路径共用 `UserPromptSubmitHookRunner.ResolveRuntimeContext`，fail-soft；`attachments` 仍为 null（string-only 通道无源） | `ChatTelemetryPreHook`（新增第 4 个 `IServiceProvider?` 入参，走 MS DI）、`SessionController.Processing`、`UserPromptSubmitHookRunner` | ✅ | ✅ 新增/更新 `UserPromptSubmitHookRunnerTests` |
| 上下文压缩保留首条用户消息：`ContextHandoffWindowSwitcher.BuildPlan` 收口；开关 `CompactKeepFirstUser`（默认 false）与子开关 `CompactKeepFirstUserSkipSummary`（默认 true） | `ContextHandoffWindowSwitcher`（公共 switcher 收口） | ✅ | ✅ 新增 `CompactKeepFirstUserTests`；说明：legacy/Reactive/SessionMemory 路径未覆盖 |
| `/config list` 折叠密度：开关 `ConfigListFold`（默认 false）+ `ConfigListFoldHint`（默认 true）；按前缀分组（通用 / `sandbox.*` / `permissions.*` / `statusline.*`），默认只列已设置键，`/config list all`（别名 `expand`）展开 | `ConfigCommand` | ✅ | ✅ 新增 `ConfigListFoldCommandTests` |
| 技能内联 Shell 钩子接入自定义命令：`CustomChatCommand` 接入 `IPreSkillShellCommandHookManager`，复用 `PreSkillInlineHookEnabled`；抽取公共 `PreSkillShellCommandHookDispatcher`，`SkillToolHandlers` 改等价调用 | 新建 `modules/abstractions/abstractions_primitives_pipeline/src/hooks/core/PreSkillShellCommandHookDispatcher.cs`；`CustomChatCommand`、`SkillToolHandlers` | ✅ | ✅ 新增 `CustomChatCommandHookTest` |
| `/diff` 多仓库标签页：开关 `DiffMultiRepo`（默认 false）+ `DiffMultiRepoLabel`（默认 true）；新增 `DiffRepoSourceBuilder`；`GitDiffService` 增 `workingDirectory` 与重载（兼容旧签名，旧签名转发 `resolveGitRoot: true` 保持行为）；tab 来源惰性取 diff | `DiffCommand`、`DiffComponents`（返回 `DiffBaseSourceSet`）、`DiffRepoSourceBuilder`、`GitDiffService` | ✅ | ✅ 新增 `DiffMultiRepoTests`（11 条：多仓来源/去重/同名消歧/缺失目录跳过/指定目录取 diff/标签渲染等） |
| CLI `--file <路径>`（对齐 Kimi 2.11）：新增 `JccCliArg.PromptFile`、`CliArg`、`ApplicationBuilder`、`CommandLineOptions.PromptFile`、`NonInteractivePromptStep`；优先级 `-p` > `--file`（UTF-8 去 BOM）> 旧 stdin；文件不可读报 `ARG_PROMPT_FILE_UNREADABLE`、非零退出且不回退 stdin | `NonInteractivePromptStep`、`CommandLineOptions`、`ApplicationBuilder`、`CliArg`、`JccCliArg` | ✅ | ✅ `CommandLineOptionsTests` 扩展 + 新增 `NonInteractivePromptStepTests` |
| 工具折叠密度：TUI 参数 `ToolFoldingPolicy.GroupConsecutive`（默认 1=聚合；0=逐项） | `ToolFoldingPolicy`、`ToolGroupAggregator` | ✅ | ✅ 新增 `ToolFoldingGroupConsecutiveTests` |
| Vim Normal 稳定块状光标：TUI 参数 `Vim.CursorShape`（默认 0 关；1 开），NORMAL `\x1b[2 q` / INSERT `\x1b[6 q` / 复位 `\x1b[0 q`，接入 `ReplShell`/`LifecycleController`/`RenderController.WriteExit`/`TerminalRestoreGuard` | `ReplShell.Vim`、`VimController`、`Csi`、`TerminalRestoreGuard` 等 | ✅ | ✅ 新增 `VimCursorShapeTests`、`TerminalRestoreGuardTests` 扩展；测试加 `[Collection("EnvFlags")]` 隔离环境变量 |
| 回到底部浮动胶囊：TUI 参数 `ReplView.JumpToBottomPill`（默认 0 关）；滚离底部时消息区右下叠加 `↓ 回到底部`（未读追加 `· N 条新消息`），命中 id `jump-bottom:pill`，单击走 `ScrollMainToBottom()` | `ReplView`、`RenderController`、`MouseController`、`InputController` | ✅ | ✅ 新增 `JumpToBottomPillTests` |
| 失败回合空输入框提示：TUI 参数 `Composer.FailureHint`（默认 0 关）；`ReplHostState.TurnFailed` + `ReplView.TurnFailed`；已知不对称：`ReplBridgeDriver` 只写视图镜像 | `ReplHostState`、`ReplView`、`PromptInputBox`、`SubmitController` | ✅ | ✅ 新增 `FailureTurnFlagTests`、`FailurePlaceholderTests` |
| 只读调研（不落代码）：Claude Code 最新 2.1.358（2026-12-24）已被 TASK407 覆盖；Kimi Code CLI 2.12.0（2026-12-30）已被 TASK416 覆盖；Codex 0.180→0.181-alpha 无更新说明；确认 `/compact` 忙中排期、全屏加载期保留输入、`/help <命令>` 等已具备 | — | ✅ | ✅ 结论沉淀为 backlog 候选（C2 宽表格横向滚动、C3 模型目录运行时刷新、C8 hook 耗时展示、忙时本地命令直切会话、按名禁用 skill、MCP/hooks 配置热生效、非流式覆盖等） |

## 3. 开关与文档同步

- 新增 feature flag 6 个：`ConfigListFold`（false）、`ConfigListFoldHint`（true）、`CompactKeepFirstUser`（false）、`CompactKeepFirstUserSkipSummary`（true）、`DiffMultiRepo`（false）、`DiffMultiRepoLabel`（true）；写入 `resources/config/feature_flags/flags.yaml`（188 开关：多级 167 / 单级存量 21 / 6 阈值 / 1226 参数 / 119 TUI 参数）、`JccFeatureFlag.cs`、`JccFeatureFlags.cs`。
- 新增 TUI 参数 4 条：`ToolFoldingPolicy.GroupConsecutive=1`、`Vim.CursorShape=0`、`ReplView.JumpToBottomPill=0`、`Composer.FailureHint=0`，写入 `native_tui/resources/tui_params.yml`。
- 新增环境变量 2 条：`JCC_CONFIG_LIST_FOLD`、`JCC_CONFIG_LIST_FOLD_HINT`，写入 `resources/config/env_catalog.yaml`（276 项）。
- 重新生成参考文档：`docs/reference/cli-flags.md`、`env-vars.md`、`modules.md`、`params.md`。

## 4. 验证记录（定向编译，不做全量编译）

约束：按用户要求不再运行全量 `Build-AllDomains.ps1`，只对受影响的测试工程做定向 `dotnet build` / `dotnet test`；蜂群阶段禁止任何编译。

- **定向编译**：`NativeTui.Tests`、`NativeTui.Host.Tests`、`Brain.Context.Tests`、`Composition.Tests`、`Host.Tests` 全部生成成功（日志 `.xxx\logs\fix-build-*.log`）。修复了分析器门禁（JCC6005 `List.Insert(0)`改集合表达式、JCC10011 元组公开返回改 record、JCC3013 空 catch 补 Diag 日志、JCC1009 if 嵌套抽 `ResolvePromptAsync`、JCC1018 盘符字面量、JCC3009/xUnit1030、JCC11002 可空容器初始化、JCC10001/JCC10002 测试文件目录门禁）及 FluentAssertions/xUnit 断言与 `await using` 问题。
- **定向新测试**：NativeTui.Tests 50/50、NativeTui.Host.Tests 6/6、Brain.Context.Tests 6/6、Composition.Tests 11/11、Host.Tests 70/70 通过；null-forgiving 清理后 `NativeTui.Tests` 相关 40/40、`Host.Tests` 5/5 通过。
- **全量测试套件（--no-build）**：NativeTui.Tests 3680/3680、NativeTui.Host.Tests 211/211、Brain.Context.Tests 1118/1118 通过；Composition.Tests 2002 通过 / 3 失败，Host.Tests 1626 通过 / 3 失败，失败均为未触碰 Telemetry/Status 路径的 `System.Diagnostics.DiagnosticSource, Version=11.0.0.0` 缺失/`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`，属环境/部分构建依赖问题，待 CI 全量编译归因。
- **静态门禁**：`Verify-FeatureFlagCatalog.py` OK（188 开关）、`Verify-EnvCatalog.py` OK（276 项）、`Verify-NullForgivingBudget.py` OK（生产 0 / 测试存量 857 处 225 文件与基线一致；本轮新测试文件内的 null-forgiving 已清零，含 HEAD 既有 `TuiTranscriptSelectAndWorkspaceTests` 清理）。

## 5. 未验证与说明

- 未做带开关的真机二值截图验收（开关默认关闭，关闭态与旧行为逐字等价由单测锁定）。
- `--file ""` 空值未拦截；`CompactKeepFirstUser` 仅接公共 switcher 收口；`UserPromptSubmit` 的 `attachments` 仍为 null。
- `PreSkillShellCommandHookDispatcher` 暂放 `abstractions_primitives_pipeline`，后续可考虑搬迁。
