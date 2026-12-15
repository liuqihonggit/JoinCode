# TASK269 编译期默认参数阈值迁移第二批（34 项）

- 状态：已完成（2026-12-16）
- 关联：[ADR 0213 §12](../../proposed/adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[TASK268](TASK268-台账剩余项收口与编译期超参数迁移.md)、[TASK236](TASK236-参数目录下沉Shared与时长字面量白名单清零.md)
- 起点：main `6d4f8e3ab`（PR #1042 合并后）
- 用户输入：PR 合并后再问「是不是可以继续清?」——继续清理常量分类台账里标注「默认参数值（C# 要求编译期常量）」且实际是业务可调阈值的项。

## 0. 前置修正：TASK267 重号

合并后本地复核发现 `Verify-TaskNumbering.py` 报 TASK267 重号：走查批次（#1041，先合入）与台账任务（#1042，后合入）同号。按先到先得把台账任务文档重命名为 TASK268，同步 ADR 0213 §11 与 `docs/README.md` 引用；门禁恢复通过（261 份任务文档唯一）。

## 1. 盘点：默认参数值是可迁的编译期逃逸

台账剩 442 项，`compiletime=151` 中 **93 项原因为「默认参数值（C# 要求编译期常量）」**。C# 默认参数值不能引用运行期读取的字段，但可以把参数改为 `可空类型 = null` + 方法内 fallback，签名调用点零改动或仅语法适配。按业务价值筛选掉协议/版本/特性/UI 布局/测试模拟器后，本轮迁 34 项。

## 2. 实施

### 2.1 迁入主目录 34 项（895 → 929 参数）

| 域 | 参数 key（默认值） |
|---|---|
| 认知（11） | `MemoryRecallMiddleware.MaxMemories`(5)、`MessageHealer.DefaultMaxToolResultChars`(50000)、`QueryEngine.LoopIntervention.MaxLoopWarnings`(3)、`QueryEngine.LoopIntervention.MaxRepeatedToolCalls`(3)、`PreRequestBudgetGuardMiddleware.PreventiveThreshold`(0.7)、`LongRunningTaskRegistry.MaxRetries`(5)、`ShellToolHandlers.DefaultTimeoutMs`(180000)、`ShellImageOutputDetector.MaxImageFileSizeBytes`(20MB)、`BashSystemActuator.MaxSnapshotCount`(200)、`WebFetchCache.MaxCacheSizeBytes`(50MB)、`WebFetchCache.MaxDomainCheckEntries`(128) |
| 组合/守卫（4） | `ToolCapabilityGate.SampleLimit`(6)、`CommandDangerClassifier.MaxIndirectDepth`(4)、`InteractiveHandler.AutoApproveConfidenceThreshold`(0.85)、`PsAstParser.MaxCacheSize`(256) |
| MCP（4） | `RemoteClientManager.MaxReconnectAttempts`(5)、`MultiFieldAnalyzer.FieldThreshold`(7)、`CronToolHandlers.MaxTasks`(50)、`NameNormalizer.DefaultMaxNameLength`(64) |
| 服务/存储（7） | `BridgePointer.MaxWorktreeFanout`(50)、`JwtUtils.DefaultExpirationSeconds`(3600)、`ClusterPlanValidator.MaxFileOverlap`(2)、`GoalEngine.Runtime.StagnationMaxTurnsThreshold`(3)、`GoalRetryPolicy.AcceptThreshold`(0.7)、`GoalRetryPolicy.MaxRetryWithPatch`(2)、`TranscriptFileWriter.MaxPastedContentLength`(1024) |
| 工具/应用（5） | `FilePatchCommands.MaxDiagnosticDiffs`(5)、`RgEngine.LineParallelThresholdLines`(1000)、`RgEngine.MmapThresholdBytes`(65536)、`HistorySeeder.MaxProjectSessions`(5)、`NotebookReader.LargeOutputThreshold`(10000) |
| 抽象基建（3） | `FileStateCache.DefaultMaxEntries`(100)、`FileStateCache.DefaultMaxSizeBytes`(25MB)、`StructuredPatchGenerator.DefaultContextLines`(4) |

### 2.2 迁移方式（全部保持默认值原字面量）

- 类内 `const` → `static readonly = FeatureFlagCatalog.GetInt/GetLong/GetDouble("key"); // yaml默认 V`：约 29 项（方法内/多方法引用场景）。
- 默认参数值 → 可空参数 + 方法内 fallback（调用点兼容）：
  - `MessageHealer.Heal(int? maxToolResultChars = null)`；
  - `InteractiveHandler.ShouldAutoApprove(double confidence, double? threshold = null)`；
  - `JwtUtils.GenerateToken/RefreshToken(int? expirationSeconds = null)`；
  - `FileStateCache(int? maxEntries = null, long? maxSizeBytes = null)`；
  - `StructuredPatchGenerator.Generate(int? contextLines = null, ...)`；
  - `NameNormalizer.NormalizeForMcp(int? maxLength = null)`。
- `modules/guard/guard_danger_classification/GlobalUsings.cs` 补 `JoinCode.Abstractions.Configuration.FeatureFlags` 全局 using；其余被改工程均已具备。

### 2.3 台账归真（442 → 408 项）

- `Verify-ConstClassification.py --write` 清理 34 条已迁移过期项。
- 结果：**408 项在册（compiletime=117 / local=11 / unreachable=3 / internal=277）**。

### 2.4 门禁与计数

- `Verify-FeatureFlagCatalog.py`：`10 开关 / 6 阈值 / 929 参数 / 77 TUI 参数` 通过。
- `Verify-ConstClassification.py`：`408 项在册` 通过。
- `Verify-TaskNumbering.py` 通过；`Check-TaskDocStatus.py --scope all`：0 fail / 4 warn。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| 默认参数值阈值运行期可调 | 主目录新增 34 参数；6 个默认参数改可空 fallback；1 个 GlobalUsings 补齐 | 29 个源文件 + 1 个 GlobalUsings（认知/守卫/MCP/桥/Goal/转录/rg/Infra/CLI 补丁/NativeTui 宿主） | ✅ | ✅ 门禁 `929 参数 / 77 TUI 参数`；slnx 编译 0 警告 0 错误（3m20s） |
| slnx 外的改动工程可编译 | 单独编译 CLI 工具节点与 NativeTui.Host | `jcc_tool_file`、`NativeTui.Host` | ✅ | ✅ `jcc_tool_file` 0/0（2.09s）、`NativeTui.Host` 0/0（19.98s） |
| 台账分类归真 | `--write` 清 34 条已迁项 | `const-classification-ledger.json` | ✅ | ✅ `408 项在册（compiletime=117 / local=11 / unreachable=3 / internal=277）` |
| 行为回归 | 受影响 19 个测试工程 | — | ✅ | ✅ 合计 **11919** 项绿：Brain.Context 981、Brain.Other 680、Hands.Api 332(+1 skip)、Hands.Shell 591、Hands.ToolHandlers 748、Composition 1497、Guard.Hooks 688、Guard.Security 1367、Guard.Config 1533、Mcp 442、McpToolDispatch 540、Bridge 639、Clock 530、Vault.Other 403、Rg 154、Infra.IO 338、Mcp.Unique 34、McpToolDispatch.Unique 228、NativeTui.Host 194 |
| 真机展示与覆盖 | `/doctor params` 读新目录；环境变量覆盖 | `jcc.exe slash_call doctor params composition 2` | ✅ | ✅ 显示 `能力门禁诊断展示的被裁工具名样本数: 6`；`JCC_PARAM_TOOL_CAPABILITY_GATE_SAMPLE_LIMIT=11` 时显示 `11` |

## 4. 未验证路径与已知边界

- `Composition.Tests` 1 项失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`：输出读取了本机 `DEEPSEEK_API_KEY`（凭据被上游拒绝），与本次阈值改动无关（未触碰 Status/凭据链路），属环境依赖既有失败；同工程其余 1497 项通过。
- 其余 `compiletime=117` 项：特性参数/数组尺寸/模式匹配/接口默认值/协议结构常量（`ValueCodec` 标志位、`Manifest` 魔数与版本、`GraphPersistence.CurrentVersion` 等），按 ADR 0023 不迁。
- `LlmAutoModeClassifier` 的 11 项仍待下批（模式匹配多为内联字面量边界与缓存护栏，改造面比纯默认参数大）。
- GUI 宿主 `/doctor` 仍未实测（沿用前序边界）。
