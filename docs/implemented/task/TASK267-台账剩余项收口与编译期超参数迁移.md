# TASK267 台账剩余项收口与编译期超参数迁移

- 状态：已完成（2026-12-16）
- 关联：[ADR 0213 §11](../proposed/adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[TASK236](TASK236-参数目录下沉Shared与时长字面量白名单清零.md)、[TASK235](TASK235-全量时长与剩余可调常量YAML化.md)
- 起点：main `8eda00ffe`（PR #1038/#1039 合并后）
- 用户输入：PR 已合并后追问「是不是可以继续清?」——把 `feature_flags.yaml` 与数值常量台账里最后能迁的硬编码收口。

## 1. 盘点：还剩三类"看起来不可迁/已不可达"的欠账

TASK236 把参数目录下沉到 `Abstractions.Primitives.Shared`、白名单清零后，`Verify-FeatureFlagCatalog.py` 输出 `858 参数 / 77 TUI 参数`，`Verify-ConstClassification.py` 输出 `484 项在册（compiletime=178 / local=20 / unreachable=21 / internal=265）`。按台账 + 作用域扫描脚本复核，仍有三种逃逸：

1. **已可达但仍标 `unreachable`**：参数目录下沉后 CLI 工具节点与 `primitives_tools` 已能读目录，但 9 项仍按旧依赖边界登记（`CliToolSearch` 2、`LspCommands` 1、`FilePatchCommands` 1、`SearchCommands` 2、`SystemCommands` 1、`WebCommands` 1、`MediaCommands.steps` 1）。
2. **方法内局部 `const` 实为超参数**：15 项可调局部常量散落在 CLI/工具/管线代码（默认超时、重试次数、搜索/日志/文件/图扩展/嵌入行数上限等）；台账里另有 9 项局部常量被误标为 `compiletime`（默认参数值/特性参数理由不成立，实际是方法内 `const`，其中 6 项可调、3 项结构性）。
3. **`WorkflowConstants` 编译期超参数**：12 项时间/上限/阈值因 C# 语法约束（默认参数值、关系模式、链式 `const`）滞留 `compiletime`，但它们都是运行期最该可调的运维值（缓存容量、worktree 过期天数、QR TTL、折叠阈值、搜索条数、Dream 回合数等）。`PowerShellToolPrompt.GetPrompt` 还有 1 个内联默认参数 `maxTimeoutMs = 600000` 未参数化。

## 2. 实施

### 2.1 迁入主目录 37 项（858 → 895 参数）+ TUI 1 项（76 → 77）

- **已可达 CLI 节点（9 项）**：`CliToolSearch.TreeSummaryLimit/ResultSummaryLimit`、`LspCommands.MaxLspFileSizeBytes`、`FilePatchCommands.TruncateAt`、`MediaCommands.MoveSteps`（两处鼠标移动步数共用）、`SearchCommands.DefaultHeadLimit/MaxOutputChars`、`SystemCommands.MaxSleepSeconds`、`WebCommands.MinChunkBytes`；`file`/`search` 两个 CLI 分组 `GlobalUsings.cs` 补 `JoinCode.Abstractions.Configuration.FeatureFlags`。
- **局部/输出/性能超参数（15 项）**：`CliToolCommand.DefaultTimeoutSeconds`、`CompactCommand.MaxPtRetries`、`CodeIndexer.MmapThresholdBytes`、`GitHubRunLogFetcher.MaxNonSuccessDisplay/MaxSuccessDisplay`、`SleepToolHandlers.MaxDurationSeconds/MaxWaitSeconds`、`CodeIndexToolHandlers.FqnLimit/EdgeLimit`、`InsightsCommand.ChunkSize`、`ExecuteCommand.MaxOutputDetailChars`、`LspToolHandlers.BatchSize`、`EmbeddingIndex.MaxParentLines`、`GitHubToolHandlers.WaitLogMaxLines`、`GitHubRunLogFilterRunner.LineBatchSize`（局部 `const` → `var … FeatureFlagCatalog.GetInt/GetLong`，默认值不变）。
- **`WorkflowConstants` 编译期超参数 13 项**：`Bridge.DefaultQRTokenTtlMs`、`Cache.MaxCacheItems`、`Worktree.StaleTimeoutDays`、`ToolExecution.MaxOutputLength/PowerShellDefaultTimeoutMs/PowerShellMaxTimeoutMs`、`ContextCompression.LineCountThreshold`、`Analytics.DefaultEventHistoryLimit`、`Dream.MaxTurns`、`Limits.DefaultSearchResultLimit`、`Collapse.ShortTextThreshold/LongTextThreshold/ListItemThreshold`；由 `const` 改 `static readonly = FeatureFlagCatalog.GetInt(...)`，消费点零改动或仅做语法适配：
  - 默认参数值不能再绑定运行期常量 → `ServiceMessageBus` 构造参数、`BridgeUI.GenerateQRDataAsync` ttl、`IAnalyticsService/AnalyticsService.GetEventHistory` limit、`CronCreateToolPrompt.GetPrompt` defaultMaxAgeDays、`PowerShellToolPrompt.GetPrompt` 三个默认参数改「可空参数 + 方法内 fallback 到目录值」。
  - 关系模式 `cmd.Limit is < 1 or > …` 要求编译期常量 → `PlanModeToolHandlers` 改普通布尔比较。
  - 链式 `const`（`McpResultCollapseClassifier` 4 个别名、`DreamTaskState.MaxTurns`）改 `static readonly` 引用。
- **NativeTui（零依赖边界不变）**：`MessageRenderer.Tool` 两处方法内 `const BlinkIntervalMs = 600` 共用 `native_tui/resources/tui_params.yml` 新增 key `MessageRenderer.ToolBlinkIntervalMs`（`TuiParams.GetInt`，fail-closed，`JCC_TUI_PARAM_*` 可覆盖）。

### 2.2 台账归真（484 → 442 项）

- `--write` 清理 42 条已迁移 `const` 过期项（36 + 6）。
- 剩余 `unreachable` 21 → 3：9 项已迁移；9 项可达但结构性的常量重归 `internal`（`CliNodeRunner` 退出码协议 4 项 + `lineWidth`、`PulseOverlay.NullBrush`/`cross`、`CliArgNormalizer` 解析护栏 2 项）；仅 `simd_vector_verify/Program.cs` 3 项（零项目引用独立基准程序）保留 `unreachable`。
- 作用域误分类清零：9 项误标 `compiletime` 的局部常量中 6 项迁入 YAML、3 项按真实作用域重归（`SwissTable.Enumerators.DictEntry`、`DshTranscriptProjector.Step` → `internal`；`NodeServiceResolver.MaxSuggestions` → `local`）；其余 `local` 项原因改为具体显示/算法/生成器契约。
- 最终：**442 项在册（compiletime=151 / local=11 / unreachable=3 / internal=277）**。

### 2.3 门禁与计数

- `Verify-FeatureFlagCatalog.py`：`10 开关 / 6 阈值 / 895 参数 / 77 TUI 参数`（正向约 8s；负向临时追加孤立 key `NegativeProbe.OrphanValue` 判红并恢复）。
- `Verify-ConstClassification.py`：`442 项在册` 通过；作用域扫描脚本确认无 `compiletime` 误标局部常量（仅生成器类级局部常量按 `local` 口径保留）。
- 迁移行 `// yaml默认` 默认值均保留原字面量，未改语义；`PowerShellToolPrompt` 原有 600000 默认值落入 `WorkflowConstants.ToolExecution.PowerShellMaxTimeoutMs`。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| 已可达未迁项清零 | 主目录新增 37 参数；2 个 CLI 分组补 GlobalUsings | 24 处 CLI/工具局部声明 + 12 项 WorkflowConstants + 1 项 prompt 内联默认 | ✅ | ✅ 门禁 `895 参数 / 77 TUI 参数`；slnx 编译 0/0 |
| `WorkflowConstants` 编译期超参数运行期可调 | 12 项改 `static readonly`；默认参数改可空 fallback；关系模式改写 | `ServiceMessageBus`、`BridgeUI`、`AnalyticsService`、`CronCreateToolPrompt`、`PowerShellToolPrompt`、`PlanModeToolHandlers`、`McpResultCollapseClassifier`、`DreamTaskState` | ✅ | ✅ slnx 0/0；Bridge 7、Analytics 37、Clock 14、Composition Commands 82、Host Commands 17 全绿 |
| TUI 闪烁周期入本地目录 | `tui_params.yml` 新增 1 key；2 处 `const` 改 `var` 读取 | `MessageRenderer.Tool` | ✅ | ✅ 门禁 `77 TUI 参数`；NativeTui.Tests 3468 全绿 |
| 台账作用域归真 | 清 42 过期；9 项重归；原因细化 | `const-classification-ledger.json` | ✅ | ✅ 门禁 `442 项在册（compiletime=151 / local=11 / unreachable=3 / internal=277）`；作用域扫描 0 误标 |
| 裸写门禁不回退 | 既有 `verify_time_literals` 不变；新参数全部有 `FeatureFlagCatalog.Get*` 消费点 | `Verify-FeatureFlagCatalog.py` | ✅ | ✅ 正向 8.1s；负向孤立 key 判红 `[FAIL] parameters.NegativeProbe.OrphanValue 没有 …消费点` |
| 全量编译 | `JoinCode.slnx` + NativeTui 工程 | — | ✅ | ✅ slnx 0 警告 0 错误（2m52s / 第二批 1m48s）；NativeTui.Core 0/0、NativeTui.Host 0/0（30.44s） |
| 行为回归 | 相关模块定向测试 | — | ✅ | ✅ 合计 4838 项全绿：Abs.Core FeatureFlags 26、Composition Commands 82、Host Commands 17、Bridge 7、Analytics 37、Clock 14、McpDispatch 73、Gh 851、CliNodes 172、CodeIndex 91、NativeTui 3468 |
| 真机展示与覆盖 | `/doctor params` 读新目录；环境变量覆盖 | `jcc.exe slash_call doctor` | ✅ | ✅ `composition 27 项 — 第 1/2 页` 显示 `CompactCommand.MaxPtRetries 3`、`InsightsCommand.ChunkSize 25000`、`ExecuteCommand.MaxOutputDetailChars 4000`；`JCC_PARAM_COMPACT_COMMAND_MAX_PT_RETRIES=7` 时显示 `7` |

## 4. 测试与未验证路径

- 未验证路径：
  - 剩余 `compiletime=151` 项多为 C# 默认参数值（需要改公共签名或加重载）、特性参数（`[InlineArray]`/`[StringSyntax]`/`McpToolAttribute` 默认值）、模式匹配常量、链式 `const`；本轮只迁 `WorkflowConstants` 这组最明显的时间/上限类，其余保留并维持台账登记。后续若继续清，候选优先 `LlmAutoModeClassifier` 默认/上下界与 `WebFetchCache`/`FileStateCache` 默认容量这类"可空参数 fallback"模式。
  - 非时长内联数值字面量（重试次数、协议码、布局等）与纯算法系数（`Math.Pow(2, retry)`、`* 2`/`* 30` 等）仍按 ADR 0023 边界不迁。
  - `PowerShellToolPrompt` / `CronCreateToolPrompt` 的提示词默认文本值未做逐字回归（默认常量值未变，构建期源码生成器已通过 slnx 编译）；仅验证受影响工具类测试与编译。
  - GUI 宿主 `/doctor` 仍未实测（沿用前序边界）。
  - NativeTui.Tests 首次全量跑出现 1 项偶发失败（`TerminalQuerierTests.RepeatedQuery_ReplyRoutesToLatestOnly`），单跑通过、随后全量重跑 3468 全绿，与本轮改动无关。

## 5. 决策记录

见 ADR 0213 §11 的 Auto Decision。
