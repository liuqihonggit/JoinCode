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
| 工具折叠密度：TUI 参数 `ToolFoldingPolicy.GroupConsecutive`（默认 1=聚合；0=逐项） | `ToolFoldingPolicy`、`ToolGroupAggregator` | ✅ | ✅ 新增 `ToolFoldingGroupConsecutiveTests`；真机验收发现并修复真机小写工具名（`read/grep/glob`）不聚合缺陷（见 §6） |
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

- ~~未做带开关的真机二值截图验收~~ → 已在合并后补齐真机验收（见 §6），并发现/修复 1 处真机缺陷（`ToolGroupAggregator` 未兼容桥接事件小写工具名 `read/grep/glob`，导致 `ToolFoldingPolicy.GroupConsecutive` 真机不生效）。
- `--file ""` 空值未拦截；`CompactKeepFirstUser` 仅接公共 switcher 收口；`UserPromptSubmit` 的 `attachments` 仍为 null。
- `PreSkillShellCommandHookDispatcher` 暂放 `abstractions_primitives_pipeline`，后续可考虑搬迁。

## 6. 真机验收补记（2026-01-02，合并后）

环境：Windows 11，仓库 `D:\project\w2`，合并后重新定向构建真实 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`；独立 `mock_llm.py`（端口 34568，`rich` 场景）与本轮临时分组 mock（端口 34571，连续 3 次 `read`）；截图存于 `.xxx/shots/`（gitignore，不入库）。

| 项 | 真机操作 | 结果与证据 |
|---|---|---|
| 默认首屏 | 启动真实 `jcc.exe`（WT 120×36） | 正常渲染 banner / 输入框 / footer；`accept418-launch.png` |
| `/config list` 折叠 | 默认 vs `JCC_CONFIG_LIST_FOLD=1` 执行 `/config list`；再执行 `/config list all` | 关：全量清单（`accept418-config-list-off.png`）；开：`通用（12 项，0 已设置）` 等分组摘要 + `查看完整清单: /config list all`（`accept418-config-list-fold-on.png`）；`all` 展开全量（`accept418-config-list-all.png`） |
| 斜杠参数补全 | `JCC_SLASH_ARG_COMPLETION=1` 输入 `/mcp add -t `、`/mcp add ` 的选项、`/config set theme ` | `/mcp add -t ` 弹出 `stdio/sse/http/websocket`（`accept418-mcp-add-transport-completion.png`）；`/mcp add -` 弹出 `-t/--transport/-s/--scope/-e/...`（`accept418-mcp-add-option-completion.png`）；`/config set theme ` 弹出 `dark/light/auto/...`（`accept418-config-set-value-completion.png`） |
| 回到底部胶囊 | `JCC_TUI_PARAM_REPLVIEW_JUMPTOBOTTOMPILL=1`，提交 hello 等 rich 回复完成后 Ctrl+P 上滚；随后鼠标点击胶囊 | 滚离底部右下显示 `↓ 回到底部` 且 footer 显示 `↑ 已向上滚动 · Ctrl+End 回底`（`accept418-pill-visible.png`）；点击后回底、胶囊消失、footer 恢复 `? 查看快捷键`（`accept418-pill-clicked-bottom.png`） |
| 失败回合占位提示 | `JCC_TUI_PARAM_COMPOSER_FAILUREHINT=1`，提交后忙时 Ctrl+C 中断（中断会还原输入），清空输入框 | 空输入框占位变为「上次请求失败 — 可直接重试、修改描述后发送，或 /status 查看诊断」（`accept418-failhint-interrupted.png`） |
| Vim 模式 / 光标形状开关 | `JCC_TUI_PARAM_VIM_CURSORSHAPE=1`，`/vim on` 后按 `i` / `Esc` | `/vim on` 启用成功并提示 hjkl/i/Esc（`accept418-vim-cursor-on.png`），INSERT/NORMAL 切换正常（`accept418-vim-insert-mode.png`、`accept418-vim-normal-mode.png`）；DECSCUSR 字形本身由终端解释、截图无法客观判定，仅由 `VimCursorShapeTests` 单测锁定 |
| CLI `--file` | 真实 `jcc.exe --file missing`；`--file` 指向 UTF-8 BOM 文件；`-p ... --file ...` | 缺文件非零退出（exit 3）并输出「提示词文件不可读…（文件不存在）」（`ARG_PROMPT_FILE_UNREADABLE` 路径）；BOM 文件内容送达模型且无 `\uFEFF`；同时给 `-p` 与 `--file` 时请求仅含 `-p` 文本（`-p` 优先） |
| 工具折叠密度 | 连续 3 次 `read`：默认（GroupConsecutive=1）vs `JCC_TUI_PARAM_TOOLFOLDINGPOLICY_GROUPCONSECUTIVE=0` | **发现缺陷**：修复前默认态仍渲染 3 条独立 `Read(...)`（`accept418-tool-group-on.png`），根因 `ToolGroupAggregator` 用大小写敏感匹配规范名 `Read/Grep/Glob`，而真机桥接事件传小写槽位 id（`read/grep/glob`）；修复后默认态聚合为单行 `• 读取 3 个文件`（`accept418-tool-group-on-fixed.png`），开关关时逐项显示 3 条完整 `Read(...)`（`accept418-tool-group-off-fixed.png`）；新增 `GroupingOn_AcceptsLowercaseRuntimeToolIds`、`GroupingOn_DriverAggregatesLowercaseConsecutiveReads_SingleGroup` 回归单测，定向测试 6/6 通过 |
| `/diff` 多仓库标签页 | 附加目录 `/add-dir repoB` 后执行 `/diff`（`JCC_DIFF_MULTI_REPO=1`，WT/conhost 均试） | TUI host 恒置 `ForceNonInteractive=true`，`/diff` 走非交互列表输出（仅当前仓 `a.txt`，`accept418-diff-multirepo.png`、`accept418-diff-multirepo-wt.png`）；多仓库交互标签页仅由 `DiffMultiRepoTests` 11 条单测覆盖，未获真机交互截图 |

未做真机专项（仅单测/既有门禁覆盖）：`CompactKeepFirstUser`、`UserPromptSubmit` hook 载荷接线、技能内联 Shell 钩子、`/diff` 多仓库交互标签页（受 TUI host `ForceNonInteractive` 限制）。
