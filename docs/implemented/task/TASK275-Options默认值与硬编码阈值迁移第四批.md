# TASK275 Options 默认值与硬编码阈值迁移第四批（127 项主目录 + 1 项 TUI）

- 状态：已完成（2026-12-16）
- 编号说明：合并后复核发现与走查第三十五批（#1048，先合并）同占 TASK274，按先合并先占用规则改号为 TASK275（文档、标题、ADR §14、README 同步）。
- 关联：[ADR 0213 §14](../../proposed/adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[TASK271](TASK271-编译期常量与模式匹配阈值迁移第三批.md)、[TASK268](TASK268-台账剩余项收口与编译期超参数迁移.md)
- 起点：main `3f7ecc3ee`（PR #1046 合并后，工作区按用户要求先 `reset --hard origin/main`）
- 用户输入：「继续,你要先reset」——先回到最新主干，再把上一批（编译期/默认参数）之外的最大一类未迁移项一次清完。

## 1. 盘点：剩余项从哪来

前 9 个阶段主要清的是 `const` 与默认参数（C# 要求编译期常量）。本轮换角度全量扫描生产代码后，发现**从未被台账覆盖的一大类**：

1. **Options / Config 类的属性与字段默认值**：`public int X { get; init; } = 4000;` 形态——属性默认值不是 `const` 声明，故不在编译期台账里，但同样是写死的业务阈值（推理 DAG 上限、压缩预算、SSH 重连、桥轮询间隔、自动做梦阈值、Shell 超时等）。
2. **方法体/构造内的内联阈值字面量**：`new SerialBatchUploaderOptions { MaxBatchSize = 500, ... }`、退避基数/指数、LSP 展示上限、容器创建/执行超时、内存目录扫描与预览上限等。
3. **接口/实现的方法默认参数**：`int timeoutMs = 10_000`、`int maxAgeDays = 30`、`int maxResults = 10` 等，仍以字面量形式固定。
4. **TUI 侧唯一剩余的可迁编译期项**：`ToolFoldingPolicy.MaxToolOutputLines`（上一轮因其被 `ToolResultItem` 构造器默认参数引用而暂留）。

可达性核对（脚本遍历 csproj 依赖图）：所有候选工程均可到达 `Abstractions.Primitives.Shared`；其中 `Brain.ContextCollapse`、`Abstractions.Brain` 两个工程未引 `JoinCode.Abstractions.Configuration.FeatureFlags`，补 `GlobalUsings.cs` 一行。`NativeTui.Core` 走 `TuiParams`。

## 2. 实施

### 2.1 主目录新增 127 参数（990 → 1117）+ TUI 新增 1 参数（96 → 97）

| 域 | 参数 key（默认值） |
|---|---|
| Reasoning（11） | `ReasoningOptions.MaxNodes`(100)、`MaxEvidencePerClaim`(20)、`MaxDepth`(10)、`MaxTokens`(10000)、`DefaultLlmMaxTokens`(2000)、`MaxPromptTokens`(4000)、`DagSummarizationThreshold`(30)、`RoundOverheadTokens`(100)（8 属性 + 4 Builder 私有字段） |
| 压缩/上下文折叠（15） | `CompressionOptions.MaxOutputTokens`(4000)、`MaxSummaryLength`(500)、`CompressionTimeoutMs`(5000)；`ContextCollapseOptions.MaxSegmentsToCollapse`(10)、`MinSegmentTokenCount`(100)、`MaxSummaryLength`(200)；`ContextFoldThresholds.SnipHeadLines`(40)、`SnipTailLines`(40)、`SnipHeadChars`(8000)、`SnipTailChars`(8000)、`PruneProtectTokens`(40000)、`PruneMinimumTokens`(20000)；`ContextHierarchyOptions.TokenThreshold`(4000)、`MaxLayers`(3)；`ReferenceResolutionOptions.SearchDepth`(10)、`MaxResults`(50) |
| 循环干预（13） | `ShannonEntropyConfig.WindowSize`(10)；`OutputLoopConfig.WindowSize`(2000)、`MinPatternLength`(10)、`RequiredRepeats`(10)、`MaxPatternLength`(500)、`CheckInterval`(50)、`CooldownChars`(500)；`LogicFingerprintConfig.FingerprintPrefixLen`(200)、`FingerprintSuffixLen`(200)；`LoopPatternDetectorConfig.WindowSize`(100)；`OutputLoopDetector.WindowSize`(2000)、`MinPatternLength`(10)、`MaxPatternLength`(500)、`RequiredRepeats`(10)、`CheckInterval`(50)、`CooldownChars`(500) |
| 配置/执行（19） | `CacheSettings.ExpirationMinutes`(60)、`ToolExecutionSettings.ToolCacheExpirationMinutes`(60)、`LlmExecutionSettings.MaxTokens`(4096)、`LlmExecutionSettings.TimeoutSeconds`(120)、`SearchScopeSettings.SearchCommandTimeoutSeconds`(30)；`ShellExecutionConfig.MaxOutputBytes`(30000)、`DefaultTimeoutSeconds`(180)、`SearchCommandTimeoutSeconds`(30)、`AbsoluteTimeoutSeconds`(180)、`ResumeTimeoutSeconds`(600)、`TimeoutKeywordBufferSeconds`(30)；`SshSessionConfig.ConnectionTimeoutMs`(30000)、`KeepAliveIntervalMs`(30000)、`MaxReconnectAttempts`(10)、`ReconnectDelayMs`(1000)、`MaxReconnectDelayMs`(30000) |
| 桥接（38） | `V2BridgeConfig.InitRetryMaxAttempts`(3)、`InitRetryBaseDelayMs`(500)、`InitRetryMaxDelayMs`(4000)、`HttpTimeoutMs`(10000)、`UuidDedupBufferSize`(2000)、`HeartbeatIntervalMs`(20000)、`TokenRefreshBufferMs`(300000)、`TeardownArchiveTimeoutMs`(1500)、`ConnectTimeoutMs`(15000)、`SessionKeepaliveIntervalV2Ms`(120000)；`BridgePollIntervalConfig.PollIntervalMsNotAtCapacity`(2000)、`PollIntervalMsAtCapacity`(600000)、`MultisessionPollIntervalMsNotAtCapacity`(2000)、`MultisessionPollIntervalMsPartialCapacity`(2000)、`MultisessionPollIntervalMsAtCapacity`(600000)、`ReclaimOlderThanMs`(5000)、`SessionKeepaliveIntervalV2Ms`(120000)；`BridgeWorkPollOptions.IdlePollIntervalMs`(5000)、`AtCapacityPollIntervalMs`(30000)、`HeartbeatIntervalMs`(20000)、`ErrorRetryBaseDelayMs`(2000)、`ErrorRetryMaxDelayMs`(60000)、`MaxEnvironmentRecreations`(3)、`UuidDedupBufferSize`(2000)、`ReclaimOlderThanMs`(5000)；`SerialBatchUploaderOptions.MaxBatchSize`(500)、`MaxQueueSize`(100000)、`BaseDelayMs`(500)、`MaxDelayMs`(8000)、`JitterMs`(1000)；`V1ReplBridgeTransport.BatchSize`(500)、`MaxQueueSize`(100000)、`BaseDelayMs`(500)、`MaxDelayMs`(8000)、`JitterMs`(1000)；`V2ReplBridgeTransport.EventBatchSize`(100)、`EventMaxQueueSize`(10000)、`EventBaseDelayMs`(100)、`EventJitterMs`(500)、`DeliveryBatchSize`(100)、`DeliveryMaxQueueSize`(10000)、`DeliveryBaseDelayMs`(50)、`DeliveryJitterMs`(500)；`BridgeWorkHandler.SessionTimeoutFallbackMs`(86400000)、`HeartbeatIntervalFallbackMs`(30000) |
| 异步锁/Actor（8） | `ActorBackpressure.MaxRetries`(16)、`RetryQueueCapacity`(1024)；`ActorBase.AskTimeoutMs`(10000)、`RetrySingleTimeoutMs`(10000)、`RetryMaxRetries`(16)、`BackoffBaseDelayMs`(100)、`BackoffMaxDelayMs`(5000)、`BackoffMaxExponent`(10) |
| 定时/做梦（6） | `AutoDreamConfig.MinHours`(24)、`MinSessions`(5)、`SessionScanIntervalMs`(600000)；`CronJitterConfig.RecurringCapMs`(900000)、`OneShotMaxMs`(90000)、`RecurringMaxAgeMs`(604800000) |
| MCP/守卫（6） | `LspToolHandlers.MaxCompletionSuggestions`(20)、`MaxWorkspaceSymbols`(30)、`MaxDocumentationChars`(100)；`DockerSandboxProvider.ContainerCreateTimeoutMs`(30000)、`ContainerRemoveTimeoutMs`(10000)、`ExecuteTimeoutMs`(30000) |
| 清理/存储（6） | `HousekeepingService.DefaultRetentionDays`(30)；`MemoryManagementToolHandlers.DefaultScanLimit`(10)、`MaxContentPreviewChars`(100)、`ProcessedIdsDisplayLimit`(10)；`MemorySearchHistory.DefaultPastConversationResults`(10)、`DefaultRecentSearches`(20) |
| TUI（1） | `ToolFoldingPolicy.MaxToolOutputLines`(3) |

### 2.2 迁移模式

- **属性/字段默认值**：`public int X { get; init; } = V;` → `= FeatureFlagCatalog.GetInt("key"); // yaml默认 V`；`set;` 访问器同样处理；Builder 私有字段同法。36 个文件按正则逐项断言唯一命中替换。
- **构造内联配置**：`V1ReplBridgeTransport` / `V2ReplBridgeTransport` 内联 `new SerialBatchUploaderOptions { ... }` 的每个成员改读目录，event/delivery 两组用独立 key 前缀。
- **方法体阈值**：`ActorBase` 退避基数/上限/指数、`LspToolHandlers` 展示与截断上限、`DockerSandboxProvider` 容器创建/移除超时、`MemoryManagementToolHandlers` 已处理 ID 展示上限、`BridgeWorkHandler` 兜底时长等改局部 `FeatureFlagCatalog.GetInt`。
- **默认参数改可空 fallback**：`ActorBackpressure` 构造、`IHousekeepingService` 接口 7 方法与 `HousekeepingService` 实现、`OutputLoopDetector` 构造 6 参数、`MemorySearchHistory` 接口与实现 4 处、`DockerSandboxProvider.ExecuteInContainerAsync`、`MessageItems.ToolResultItem` 构造（`int? x = null` + `x ?? FeatureFlagCatalog.GetInt("key")`），显式传值仍以传入值为准。
- **编译期常量**：`ToolFoldingPolicy.MaxToolOutputLines` 从 `const` 改 `static readonly = TuiParams.GetInt("ToolFoldingPolicy.MaxToolOutputLines")`，`ToolResultItem` 构造器默认参数改为可空 fallback，解掉上一轮的编译期约束。
- **GlobalUsings**：`Brain.ContextCollapse`、`Abstractions.Brain` 补 `global using JoinCode.Abstractions.Configuration.FeatureFlags;`。
- **env 命名**：继续用「按 `.` 分段、段内 CamelCase→UPPER_SNAKE、单下划线拼接」，新增脚本内置 key/env 唯一性与 `JCC_PARAM_` 前缀断言。

### 2.3 台账归真（328 → 327 项）

- `Verify-ConstClassification.py --write` 仅清理 1 条已迁过期项（`ToolFoldingPolicy.MaxToolOutputLines`，其余新迁项本就不在编译期台账内）。
- 结果：**327 项在册（compiletime=36 / local=11 / unreachable=3 / internal=277）**。

### 2.4 门禁与计数

- `Verify-FeatureFlagCatalog.py`：`10 开关 / 6 阈值 / 1117 参数 / 97 TUI 参数` 通过。
- `Verify-ConstClassification.py`：`327 项在册` 通过。 `Verify-TaskNumbering.py`、`Check-TaskDocStatus.py --scope all` 通过。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| Options/Config 默认值与硬编码阈值运行期可调 | 主目录 +127、TUI +1；属性/字段默认值直读目录；方法体阈值改读目录；默认参数可空 fallback；`ToolFoldingPolicy` 改 `static readonly` | 34 个生产源文件 + 2 份参数目录 + 1 台账 | ✅ | ✅ 门禁 `10 开关 / 6 阈值 / 1117 参数 / 97 TUI 参数`；slnx 编译 0 警告 0 错误（3m27.81s） |
| slnx 外 UI 工程可编译 | 单独构建 | `NativeTui.Core.csproj`、`NativeTui.Tests.csproj`、`NativeTui.Host.Tests.csproj` | ✅ | ✅ 3 个工程全部 0 警告 0 错误 |
| 台账分类归真 | `--write` 清理已迁项 | `const-classification-ledger.json` | ✅ | ✅ `327 项在册（compiletime=36 / local=11 / unreachable=3 / internal=277）` |
| 行为回归 | 受影响 18 个测试工程 | — | ✅ | ✅ 合计 **10428** 项通过：Reasoning 385、Abs.Ai 113、AsyncLock 546、Transport.Impl 218、Bridge 639、Dream 220、Vault.Memdir 493、Brain.Context 981、Brain.Other 680、McpToolDispatch 540、Abs.Core 518、Abs.Hands 65、Abs.Guard 125、NativeTui 3468、Hub 66、Hands.Shell 591、Infra.IO 338、Infra.Services 442 |
| 真机展示与覆盖 | `/doctor params` 读新目录；环境变量覆盖 | `jcc.exe slash_call doctor params ...` | ✅ | ✅ `llm 3` 显示「推理引擎 DAG 最大节点数: 100  [ReasoningOptions.MaxNodes → JCC_PARAM_REASONING_OPTIONS_MAX_NODES]」，设 `JCC_PARAM_REASONING_OPTIONS_MAX_NODES=120` 后显示 120；`abstractions 1` 显示 `ActorBase.AskTimeoutMs`（10000 ms），设 `JCC_PARAM_ACTOR_BASE_ASK_TIMEOUT_MS=15000` 后显示 15000；`services 5` 显示 `V2BridgeConfig.HttpTimeoutMs → JCC_PARAM_V2_BRIDGE_CONFIG_HTTP_TIMEOUT_MS`（10000 ms），设 `JCC_PARAM_V2_BRIDGE_CONFIG_HTTP_TIMEOUT_MS=12000` 后显示 12000 |

## 4. 未验证路径与已知边界

- 迁移过程两处脚本失误已修：① `HousekeepingService` 批量替换把刚插入的 `var effectiveMaxAgeDays = maxAgeDays ?? ...` 二次改写为自引用，触发 7 个 `CS0841`，已精确还原声明行并复编通过；② `DockerSandboxProvider` 替换串 `TimeoutMs = timeoutMs` 是 `var effectiveTimeoutMs = timeoutMs ?? ...` 的子串导致双命中，改为带换行的精确串后唯一。
- 同项目同名属性（`MaxTokens`、`TimeoutSeconds`、`SearchCommandTimeoutSeconds`）在不同 record/class 中重名，key 一律带类名前缀（`CacheSettings.` / `LlmExecutionSettings.` / `ShellExecutionConfig.` 等）。
- 未迁移：`PithosDB.Core` 保持独立打包边界（不迁）；台账剩余 `compiletime=36` 为协议/版本/数组尺寸/特性参数与存储格式常量；`local=11`、`unreachable=3`（基准程序）、`internal=277` 按口径保留。
- GUI 宿主 `/doctor` 未实测（沿用前序边界）。
