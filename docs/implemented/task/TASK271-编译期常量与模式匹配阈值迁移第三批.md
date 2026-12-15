# TASK271 编译期常量与模式匹配阈值迁移第三批（63 项主目录 + 19 项 TUI）

- 状态：已完成（2026-12-16）
- 关联：[ADR 0213 §13](../../proposed/adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[TASK269](TASK269-编译期默认参数阈值迁移第二批.md)、[TASK268](TASK268-台账剩余项收口与编译期超参数迁移.md)
- 起点：main `ad45888ce`（PR #1043 合并后）
- 用户输入：「你好像一次性做的东西太少了,你要做一批之后再PR,不要高频PR」——把剩余可迁编译期常量攒成一大批一次清理、一次 PR。

## 1. 盘点：台账 408 项中可迁项的完整分类

`compiletime=117` 按理由分为：默认参数值 56、特性参数 47、模式匹配 11、链式 const 2、ToolResultItem 构造器默认参数 1。逐项核对后，把业务可调的超时/容量/次数/阈值/截断长度全部纳入本轮；协议/版本/数组尺寸/特性参数/独立打包组件保持不迁（见 §4）。

## 2. 实施

### 2.1 主目录新增 61 参数（929 → 990）+ TUI 新增 19 参数（77 → 96）

| 域 | 参数 key（默认值） |
|---|---|
| 抽象基建（19） | `PresencePolicy.DefaultErrorThreshold`(3)、`RoundRobinScheduler.DefaultWaterlineThreshold`(3)、`FileOperationConfig.ApiImageMaxBase64Size`(5242880)、`FileOperationConfig.ImageTargetRawSize`(3932160)、`WaitTarget.MaxSubjectChars`(40)、`CliNodeInheritanceResolver.MaxDepth`(3)、`CliNodeRunner.FullHelpEntryLimit`(20)、`CliToolHelp.ToolListPreviewLimit`(20)、`AnsiStripper.StackAllocThreshold`(4096)、`OutputInterventionPrompts.MaxConsecutiveMalformed`(3)、`RoundGatePolicy.MinChoiceNumber`(0)、`RoundGatePolicy.MaxChoiceNumber`(11)、`RoundGateSession.MaxAppealStreak`(2)、`RoundGateSession.MaxIdleStreak`(2)、`RoundGateSession.MaxSelfAcceptFailStreak`(3)、`RoundGateSession.MaxUserRejectStreak`(2)、`CasRetry.MaxSpinCount`(100)、`PendingConfirmationQueue.MaxArgumentKeys`(32)、`PendingConfirmationQueue.MaxArgumentTextLength`(512) |
| 应用/传输（3） | `OnboardingFlowController.TotalStepCount`(4)、`BridgeDebugUtils.DebugTruncateLimit`(2000)、`NdjsonParser.MaxSummaryLen`(80) |
| 认知（4） | `ShellBuildInterceptMiddleware.MaxTailLines`(15)、`ToolDurationHistory.MaxSamples`(8)、`WebContentProcessingMiddleware.MaxMarkdownLength`(100000)、`SubAgentSearchProvider.MaxHtmlLength`(50000) |
| 组合（2） | `BehaviorProbe.DefaultRequests`(60)、`SamplingCommand.MaxTemperature`(2.0) |
| 守卫（12） | `MtpPerturbationNode.AnomalyThreshold`(3)、`LlmAutoModeClassifier.BudgetEntryLimit`(1024)、`CacheEntryLimit`(512)、`DefaultMaxCallsPerTask`(10)、`DefaultTimeoutMs`(2500)、`MaxCacheDirectoryLength`(2048)、`MaxCacheIdentityLength`(256)、`MaxCacheParameterBytes`(16384)、`MaxCacheParameters`(32)、`MaxCacheReasonLength`(256)、`MaxOperationFieldLength`(256)、`MaxTimeoutMs`(3000) |
| LLM/感知（3） | `SubAgentOutputEnvelope.MaxSummaryChars`(100)、`AgentMemoryService.MaxEntrypointLines`(200)、`LspDiagnosticRegistry.MaxDiagnosticsPerFile`(10) |
| 服务/存储（7） | `BridgeMain.TitleMaxLen`(80)、`ChunkPlanner.MaxChunkSize`(16777216)、`ChunkPlanner.MinChunkSize`(1048576)、`NotebookCommands.PreviewLength`(80)、`WebCommands.FallbackExcerptChars`(5000)、`WebCommands.MaxFetchMarkdownChars`(100000)、`GitHubApiClient.LogShardMinChunkSize`(32768) |
| NativeGui（11） | `DshDirectoryBrowser.DefaultMaxEntries`(1000)、`DshFileReferenceService.DefaultMaxEntries`(50000)、`DefaultMaxResults`(20)、`DshModelDiscoveryService.ModelLimit`(500)、`DshSessionStore.ReferenceCandidateLimit`(20)、`DshTerminalService.MaxCols`(500)、`MaxRows`(200)、`MaxInputBytes`(65536)、`MaxReplayChars`(200000)、`MaxTerminals`(8)、`Scrollback`(5000) |
| TUI 19 项（`tui_params.yml`） | `CellDiffer.MergeGapThreshold`(8)、`ScrollBox.DefaultOverscanRows`(80)、`BackgroundTaskPanel.EvictAfterMs`(5000)、`MarkdownMessageItem.BodyIndentCols`(2)、`MarkdownMessageItem.MaxThinkingLines`(200)、`MessageItems.MaxThinkingLines`(200)、`UserMessageTruncator.HeadChars`(2500)、`TailChars`(2500)、`CommandUsageMemory.DefaultCapacity`(32)、`GlobalSearchDialog.DefaultVisibleResultCount`(8)、`GlobalSearchDialog.MaxResults`(100)、`QuickOpenDialog.MaxResults`(20)、`RipgrepSearcher.MaxCountPerFile`(50)、`PastedContentTracker.DefaultMaxVisibleLines`(2)、`PastedContentTracker.TruncationThreshold`(10000)、`ToolErrorJsonText.MaxDetails`(3)、`ToolTitleFormatter.MaxCommandDisplayChars`(160)、`ToolTitleFormatter.MaxCommandDisplayLines`(2)、`TranscriptLines.MaxThinkingLines`(200) |

### 2.2 编译期约束解法

- 声明 `const` → `static readonly = FeatureFlagCatalog.GetX("key")`（或 TuiParams）的批量替换 82 处（脚本按正则逐文件校验唯一命中；PithosDB 两项回退为 const）。
- 默认参数改「可空参数 = null + 方法内 fallback」：`PresencePolicy.Decide`、`RoundRobinScheduler.Advance`、`WaitTarget.TruncateTail`、`OutputInterventionPrompts.BuildMalformedXmlPrompt`、`BehaviorProbe.Fingerprint/Compare`、`ChunkPlanner.Plan`、`DshDirectoryBrowser` ctor、`DshFileReferenceService` ctor、`BackgroundTaskPanel.TickEvict`、`CommandUsageMemory` ctor/`LoadAsync`、`GlobalSearchDialog` ctor、`PastedContentTracker.RegisterPaste`、`InputBuffer.Paste`；测试工厂 `GlobalSearchDialogTests.NewDialog` 同步可空。
- 模式匹配改布尔比较：`RoundGatePolicy.TryFromNumber`、`SamplingCommand` 温度校验、`LlmAutoModeClassifier`（`ResolveTimeoutMs`/`TryCreateCacheKey`/`GetCacheDirectory`）、`DshTerminalService.ValidateDimensions`。
- env 命名：新增条目按「按段 CamelCase→UPPER_SNAKE + 单下划线拼接」生成，与既有条目一致；首次脚本生成出现双下划线（`.` 后加 `_` 与段内大写前缀叠加），已修正 61 条新 env，并还原此前被误改的 47 条既有 env（如 `JCC_DTOT`、`JCC_PARAM_DTO_TPROBES_*`）。

### 2.3 台账归真（408 → 328 项）

- `Verify-ConstClassification.py --write` 清理 80 条已迁移过期项（82 项迁移 − 2 项 PithosDB 回退）。
- 结果：**328 项在册（compiletime=37 / local=11 / unreachable=3 / internal=277）**。

### 2.4 门禁与计数

- `Verify-FeatureFlagCatalog.py`：`10 开关 / 6 阈值 / 990 参数 / 96 TUI 参数` 通过。
- `Verify-ConstClassification.py`：`328 项在册` 通过。
- `Verify-TaskNumbering.py` 通过；`Check-TaskDocStatus.py --scope all` 通过。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| 剩余可迁编译期常量运行期可调 | 主目录 +61、TUI +19；默认参数可空 fallback；模式匹配布尔化 | 60+ 源文件 + 2 份参数目录 + 1 测试工厂 | ✅ | ✅ 门禁 `10 开关 / 6 阈值 / 990 参数 / 96 TUI 参数`；slnx 编译 0 警告 0 错误（4m37s） |
| slnx 外的改动工程可编译 | 单独构建 | `Abstractions.Primitives.Tools.Tests`、`jcc_tool_code/file/web`、`NativeTui.Host`、`NativeTui.Core`、`NativeTui.Tests`、`NativeGui.Core`、`NativeGui.Core.Tests` | ✅ | ✅ 9 个工程全部 0 警告 0 错误 |
| 台账分类归真 | `--write` 清 80 条已迁项 | `const-classification-ledger.json` | ✅ | ✅ `328 项在册（compiletime=37 / local=11 / unreachable=3 / internal=277）` |
| 行为回归 | 受影响 27 个测试工程 | — | ✅ | ✅ 合计 **16060** 项通过：Abs.Core 518、Abs.Guard 125、Abs.Hands 65、Abs.Ai 113、Hands 374、AsyncLock 546、Abstractions.Primitives.Tools 172、Transport.Impl 218、Brain.Other 680、Brain.Context 981、Hands.Shell 591、Hands.ToolHandlers 748、Composition 1503(+1 环境失败)、Guard.Security 1367、Guard.Hooks 688、Agents 750、Llm 625、Eyes 78、Bridge 639、Downloader 110、GitHubClient 54、NativeGui.Core 438、NativeTui 3468、Dream 220、CodeIndex 795、NativeTui.Host 194 |
| 真机展示与覆盖 | `/doctor params` 读新目录；环境变量覆盖 | `jcc.exe slash_call doctor params ...` | ✅ | ✅ `abstractions 7` verbose 显示 `PresencePolicy.DefaultErrorThreshold → JCC_PARAM_PRESENCE_POLICY_DEFAULT_ERROR_THRESHOLD`，默认 `3`；`JCC_PARAM_PRESENCE_POLICY_DEFAULT_ERROR_THRESHOLD=9` 时显示 `9`；`guard 2` 显示 `LlmAutoModeClassifier.DefaultTimeoutMs → JCC_PARAM_LLM_AUTO_MODE_CLASSIFIER_DEFAULT_TIMEOUT_MS`（2500 ms）；`native_gui 1` 显示 `DshTerminalService.MaxCols → JCC_PARAM_DSH_TERMINAL_SERVICE_MAX_COLS`（500）；`llm` 显示 `SubAgentOutputEnvelope.MaxSummaryChars`（100） |

## 4. 未验证路径与已知边界

- 不迁 `PithosDB.Core` 两项（`LruBlockCache.EvictionSampleSize`、`S3FifoBlockCache.EvictionSampleSize`）：该工程是独立可打包组件（ADR 0187），不引入 JoinCode 项目引用，保持 `const`。
- 不迁 `ToolFoldingPolicy.MaxToolOutputLines`：仍被 `ToolResultItem` 构造器默认参数引用（编译期约束）。
- 其余 `compiletime=37` 项：特性参数/数组尺寸/协议与版本常量（`ValueCodec` 标志位、`Manifest` 魔数与版本、`ContentHash.HexLength`、`McpToolAttribute` 默认值、`TaskIdGenerator.IdLength`、`PkceGenerator.DefaultVerifierLength`、`simd_vector_verify` 等）及存储格式常量（`SSTableWriter.BlockSize`、`SubAgentOutputTruncator.ArchiveTimestampDigits`、`DshTurnRunner.Step`、`SimulatedEngine` 模拟器常量）。
- `Composition.Tests` 1 项失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`：本机 `DEEPSEEK_API_KEY` 凭据被上游拒绝，与本次改动无关（同前两轮记录）。
- GUI 宿主 `/doctor` 仍未实测（沿用前序边界）。
