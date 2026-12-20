# TASK323 — 工具瞬态失败托管重试与 AI 可见面纵深防御

- 状态：done（2026-12-20，源自 DSG066，已按 v2 设计完成 P0–P9）；已随 PR #1121 squash 合入 main（`54f1d1cb5`）。文内 P0–P8 短哈希为 squash 前本地提交，仅作施工顺序追溯。
- 上游：DSG066（工具瞬态失败托管重试与 AI 可见面纵深防御 v2）、ADR 0173、ADR 0172、ADR 0220、ADR 0221、ADR 0224、ADR 0225、ADR 0198、DSG058、ADR 0036、ADR 0180、ADR 0213、ADR 0231
- 目标：按 DSG066 P0–P9 施工：结构化瞬态信号 → `ToolTaskHost` 内 attempt 循环（预算/退避/取消/不卡前台）→ gh 等待类三工具 `retry: transient` 接入 → 观测与七层 AI 可见面 → 同 `WaitKey` 重复发起守门与门禁 → 工具调用协议 v1 + 装饰层（`_retry` / `_retry_max_attempts`）→ 失败台账与重试建议 → CI 失败日志并行落盘 → 文档（ADR 0231 + 本表）与 mock LLM 真机验收。
- 决策（DSG066 §11 推荐默认值，已拍板）：
  1. `MaxAttempts=3`、`BaseDelay=2000ms`、`MaxDelay=30000ms`、`TotalBudget=300000ms`（活跃时长）。
  2. `retry` 字段放 `resources/tools/tool_execution.yaml`（组级默认 + 工具级覆盖，默认 `none`）。
  3. L1 文案「最多 N 次」从参数动态渲染。
  4. 同 `WaitKey` 重复发起返回既有 Pending 句柄（不新建任务）。
  5. 只接 github 三工具（`gh_pr_wait`、`gh_run_wait`、`gh_run_watch`），其他后续按声明逐个评估。

## 1. 任务清单

- [x] TASK323 文档落盘（基线：分支 `w2`，`738379d2f`）
- [x] P0 结构化瞬态信号：`ToolErrorCode.UpstreamTransient(EF005)` / `UpstreamRateLimited(EF006)` + `ToolErrorCodes.IsTransient` + `resources/errors/catalog.yaml`；`GitHubApiFailures` 统一分类；`FailFromResponse`；`GitHubRunPoller.ClassifyApiFailure` 扩瞬态集合；`GhRunWatch` 收敛同一分类；`PrWait` 前置 / `ResolveRunId*` 失败出口改走 `FailFromResponse`；单测 + 编译 + 提交（`87434fbb0`）
- [x] P1 托管层重试执行器：`IToolTaskRetryPolicy` + `ToolTaskRetryPolicy`；`ToolTaskHost` attempt 循环（预算/退避/取消/心跳/终态先写者胜）；快照 `LastRetryError` / `NextRetryAt`；开关 `JCC_TOOL_TRANSIENT_RETRY` + `ToolTaskRetry.*` 参数；`tools.yaml` 装配；单测 + 编译 + 提交（`8b92d8c3e`）
- [x] P2 gh 接入：`tool_execution.yaml` 增 `retry` 字段（解析严格 + `Verify-ToolExecutionPolicy.py`）；github 三工具声明 `retry: transient`；FakeClient 接入测试 + 编译 + 提交（`8b92d8c3e`）
- [x] P3 观测与 AI 可见面 L2–L5：`BackgroundEventMetrics` 三计数；`tool_task_list` / `tool_task_wait` Running 重试详情；`BackgroundEventTexts` `attempts` / `retried`；`BuildPendingResult` 补一句；`BackgroundStatusDigestProvider` 重试信息；`tools.yml` / `round_gate.yml`；单测 + 编译 + 提交（`2dfd80a17`）
- [x] P4 工程守门与 L1 / L7：`ToolExecutionClassText` 重试标注五通道（`BaseToolRegistry` / `ToolsSection` / MCP 桥 / `-h` / `/tools`）；同 `WaitKey` 重复发起守门；`BaseToolRegistryTests` 同款断言；`Verify-*` 门禁；单测 + 编译 + 提交（`a0c8da24b`）
- [x] P6 工具调用协议 v1 + 装饰层：`ToolCallProtocol`（`_retry` / `_retry_max_attempts`，未知键 SV002、非法值 SV003/SV004）；`QueryEngine.ExecuteByExecutionClassAsync` 统一剥离与校验；`ToolRetryOverride` 传入 `ToolTaskStartOptions`；`ToolExecutionClassText.RetryControlHint` / `CliNodeRunner -h` / `tools.yml` 两套图例；单测 + 编译 + 提交（`f215dfd39`）
- [x] P7 失败台账 + 建议 + `attempt=N/max`：`IToolRetryLedger` / `ToolRetryLedger`（窗口 600s / 上限 256 / `ConcurrentDictionary` 不可变条目）；`ToolTaskHost` 记录瞬态失败/耗尽/成功；`BuildPendingResult` 追加「历史失败建议」；耗尽文案给 `_retry_max_attempts=5` 建议；`tool_task_*` 展示 `Attempt/Max`；单测 + 编译 + 提交（`f215dfd39`）
- [x] P8 CI 失败日志并行落盘：`CiFailureLogExporter` + `GhCiFailureLogs` 开关/参数 + `RunWait` / `GhRunWatch` / `PrWait` 失败分支接入；落盘 `.jcc/ci-logs/run-{id}/{jobId}-{job}.log`，文案给绝对路径与 `FileRead` 提示；单测 + 编译 + 提交（`ee05399c9`）
- [x] P5/P9 全量编译（`Build-AllDomains.ps1` 239 项目通过）、受影响测试组全绿、Mock LLM 端到端真机验收（`Dsg066ProtocolE2ETests`）、`jcc prompt --section tools` 协议段真机核对、ADR 0231、本表回写、最终提交与 PR

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ToolErrorCode` EF005/EF006 + `ToolErrorCodes.IsTransient` + catalog 对账 | `ToolTaskRetryPolicy` / `GitHubRunPoller` / `GitHubToolHandlers.FailFromResponse` | ✅ `87434fbb0` | ✅ `Gh.Tests` 全量 886 passed；`Verify-ErrorCatalog.py` 33 ErrorCode / 27 ToolErrorCode 通过 |
| `GitHubApiFailures` 统一瞬态分类 + `FailFromResponse` | `GitHubRunPoller.ClassifyApiFailure`、`GhPrWait` / `GhRunWait` / `GhRunWatch` / `ResolveRunId*` | ✅ `87434fbb0` | ✅ `GitHubApiFailuresTests` 分类映射（0/408/425/5xx→EF005；429/限流 403→EF006；401/403/404/422→无码）；`GitHubRunWaitTests` 502 轮询继续、PrWait 前置 502→EF005、RunWatch 非限流 403 终态 |
| `IToolTaskRetryPolicy` + `ToolTaskRetryPolicy` 零件（YAML 装配） | `ToolTaskHost`（可空构造注入，未装配/开关关闭退回现状） | ✅ `8b92d8c3e` | ✅ `ToolTaskRetryPolicyTests`：EF005/EF006 + 声明 transient → true；非瞬态码/未声明工具(shell_bash)/无策略 → false；退避 2s/4s/8s 封顶 30s；次数 3 与活跃总时限 300s 耗尽 |
| `ToolTaskHost` attempt 循环 + 预算/退避/取消/心跳 + 快照 `LastRetryError` / `NextRetryAt` | `Start` / `TryRestart` / `tool_task_*` / `BackgroundStatusDigestProvider` | ✅ `8b92d8c3e` | ✅ `ToolTaskHostRetryTests`：瞬态重试后成功、耗尽文案含尝试/重试次数、非瞬态不重试、退避期间 Running+Completion 未完成、退避中取消即时生效且 NextRetryAt 清空、无策略退回现状；`ToolTaskHostTests` 原 10 例全绿 |
| 开关 `JCC_TOOL_TRANSIENT_RETRY` + 参数 `ToolTaskRetry.*` | `flags.yaml` / `params-tools.yaml` / `ToolTaskRetryPolicy` / 启动诊断 | ✅ `8b92d8c3e` | ✅ `Verify-FeatureFlagCatalog.py`：21 开关 / 6 阈值 / 1142 参数 通过；`ToolTaskHost` 构造输出 `[TOOL-RETRY]` 诊断行 |
| `tool_execution.yaml` `retry` 字段 + `ToolExecutionPolicy` 解析 + 门禁 | github 三工具 `retry: transient` | ✅ `8b92d8c3e` | ✅ `Verify-ToolExecutionPolicy.py` OK；`ToolExecutionPolicyTests`：真实注册表仅 gh_pr_wait/gh_run_wait/gh_run_watch 为 transient（read/gh_pr_checks 为 none）、组默认继承+工具覆盖、非法值抛错 |
| 观测三计数 + `tool_task_*` / 完成回灌 / 现状投影文案 | `BackgroundEventMetrics` / `ToolTaskToolHandlers` / `BackgroundEventTexts` / `BackgroundStatusDigestProvider` / `QueryEngine.ToolExecution` | ✅ `2dfd80a17` | ✅ `Hands.ToolHandlers.Tests` 847 passed（含重试完成回灌 attempts/retried、Running 重试详情、现状投影 RetryNote）；`Brain.Prompts.Tests` 232 passed |
| 提示词 L2（`tools.yml` / `round_gate.yml`） | `jcc prompt --section tools` 可验证 | ✅ `a0c8da24b` + 本轮补全 all-background 协议段 | ✅ `Verify-PromptYamlConsistency.py` OK（88 yml）；真机 `jcc prompt --section tools` 输出首段「瞬态失败…由托管层自动重试…」与「工具调用协议 v1（所有工具通用）…`_retry`…`_retry_max_attempts`…SV002/SV003/SV004」 |
| L1 五通道 `重试：` 标注 | `ToolExecutionClassText` / `BaseToolRegistry` / `CliNodeRunner` / `ToolsSection` / `ToolsCommand` / MCP 桥 | ✅ `a0c8da24b` | ✅ `Abstractions.Primitives.Tools.Tests` 193 passed（`ToToolDefinitions_RetryDeclarationMatchesPolicyLabel`）；`Mcp.Tests` 过滤 `McpToolBridgeTests` 17 passed |
| 同 `WaitKey` 重复发起守门 | `QueryEngine.StartHostedExecution` / `TryReuseRunningWaitTarget` | ✅ `a0c8da24b` | ✅ `QueryEngineExecutionClassTests` 过滤 20 passed（`DuplicateWaitKey_WhileSameTargetRunning_ReusesExistingTaskWithoutStartingAgain`），返回既有 task_id 的 Pending 且不重复 host.Start |
| 工具调用协议 v1 + 装饰层（P6） | `ToolCallProtocol` / `QueryEngine.ExecuteByExecutionClassAsync` / `ToolRetryOverride` / 可见面 | ✅ `f215dfd39` | ✅ `ToolCallProtocolTests` 9 例 + `ToolTaskRetryPolicyTests` 新签名用例 + `QueryEngineExecutionClassTests` 协议 2 例；Mock LLM 真机 E2E `Dsg066ProtocolE2ETests.ProtocolControlKeys_StripValid_RejectInvalid` 通过 |
| 失败台账 + 建议 + `attempt=N/max`（P7） | `IToolRetryLedger` / `ToolRetryLedger` / `ToolTaskHost` / `BuildPendingResult` / `ToolTaskToolHandlers` | ✅ `f215dfd39` | ✅ `ToolRetryLedgerTests` 4 例、`RetryExhausted_RecordsLedger_AndSuggestsNextCall`、`EffectiveMaxAttempts_HonorsCallerOverride`、`ShouldRetry_WhenCallerDisabled_IsFalse`；`Hands.ToolHandlers.Tests` 847 passed |
| CI 失败日志并行落盘（P8） | `CiFailureLogExporter` / `GitHubToolHandlers.RunWait/RunOther/PrWait` | ✅ `ee05399c9` | ✅ `RunWait_Failed_ExportsFailedJobLogsToDisk_AndHintsFileRead`、`CiFailureLogBundle_FormatSection_ListsPathsAndMarksFailures`；`Gh.Tests` 全量 890 passed（rebase 后） |
| gh 宿主 CLI 帮助补齐执行位/重试/控制参数 | `GhSubCommand.RenderToolHelp` | ✅ | ✅ 真机 `jcc gh run wait --help` 输出 `执行位: backend…`、`重试: 瞬态失败自动重试（最多 3 次…）`、`控制参数: … _retry="none" … _retry_max_attempts=1~10 …`；`jcc gh run list --help` 输出 `重试: 不自动重试` |
| 全仓编译与门禁 | 16 功能域 + 5 个门禁脚本 | ✅ | ✅ `Build-AllDomains.ps1` 239 项目通过（rebase 后 01:55.92）；`Verify-ToolExecutionPolicy.py` / `Verify-PromptYamlConsistency.py` / `Verify-FeatureFlagCatalog.py`（22 开关 / 6 阈值 / 1148 参数 / 97 TUI 参数）/ `Verify-ErrorCatalog.py` / `Verify-LineEndings.py` / `Verify-NoLockPrimitives.py` 全部 OK；PR #1121 最终 30/30 checks 通过 |

## 3. 验收记录

### 3.1 P0 结构化瞬态信号（提交 `87434fbb0`）

- 编译：`dotnet build modules\tools\gh_tests\Gh.Tests.csproj -c Debug --no-restore --nologo -v minimal` → `已成功生成。 0 个警告 0 个错误`（29.69s）
- 测试：`dotnet test modules\tools\gh_tests\Gh.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `已通过! - 失败: 0，通过: 886，已跳过: 0，总计: 886`
- 门禁：`python non_deliverables_tools/scripts/Verify-ErrorCatalog.py` → `[OK] 错误词典通过：33 个 ErrorCode / 27 个 ToolErrorCode`；`Verify-LineEndings.py` → `[OK] 索引中的文本文件全部为 LF`

### 3.2 P1 托管重试执行器 + P2 retry 声明面（提交 `8b92d8c3e`）

- 编译：`dotnet build modules\cognition\hands_tool_handlers_tests\Hands.ToolHandlers.Tests.csproj -c Debug --no-restore --nologo -v minimal` → `已成功生成。 0 个警告 0 个错误`；主工程 `dotnet build modules\apps\cli\JoinCode.csproj -c Debug --no-restore --nologo -v minimal` → `已成功生成。 0 个警告 0 个错误`（01:30.85，验证 YAML 装配 `service/IToolTaskRetryPolicy` + 可选构造参数注入通过）
- 测试：`Hands.ToolHandlers.Tests` 过滤 ToolTaskHostRetry/ToolTaskRetryPolicy/ToolTaskHost → `已通过! - 失败: 0，通过: 24`；`Abstractions.Primitives.Tools.Tests` 过滤 ToolExecutionPolicyTests → `已通过! - 失败: 0，通过: 19`
- 门禁：`Verify-ToolExecutionPolicy.py` → `[OK] node.yaml 与执行语义注册表一致`；`Verify-FeatureFlagCatalog.py` → `[OK] 开关目录通过：21 开关 / 6 阈值 / 1142 参数 / 97 TUI 参数（分域 16 文件）`；`Verify-LineEndings.py` → LF OK

<!-- 🤖 Auto Decision: 重试循环内联在 ToolTaskHost.RunAsync，拆出 HandleTransientFailureAsync/FinishFailed 满足 NASA 函数 ≤60 行与嵌套 ≤2 层分析器；替代方案是独立重试执行器类（多一层转发且取消/终态先写者胜语义要双份）；验证：ToolTaskHostRetryTests 6 例 + 原 ToolTaskHostTests 10 例。 -->
<!-- 🤖 Auto Decision: 退避等待通过 entry.MarkRetry 刷新 _lastProgressTicks 心跳，看门狗不把重试等待误判为卡死；NextRetryAt 在 TryCancel/Cancel/Fail/Complete 四条终态路径都清空，LastRetryError 终态后保留供排查；验证：CancellationDuringRetryBackoff 断言 NextRetryAt==null 且终态 Cancelled。 -->
<!-- 🤖 Auto Decision: retry 字段放 tool_execution.yaml 且 ToolExecutionResolution 增第三可选位置参数（默认 None）保持既有 new(Execution, Budget) 调用点全部兼容；替代方案是单独 retry.yaml（又一处登记面漂移）；验证：ToolExecutionPolicyTests 新增 3 例 + 全仓主工程编译通过。 -->
<!-- 🤖 Auto Decision: 前置解析失败出口从字符串错误改为 ToolResult（FailFromResponse），保留 FIX011 既有的 StatusCode==0 工具内有限重试，同时让 5xx/限流等剩余瞬态带 EF005/EF006 交给托管层；替代方案是全部下沉工具内重试（20+ 工具口径漂移）；验证：RunWait_ResolveTransientFailure_RetriesAndContinues / ResolveTransientExhausted / ResolveHttpStatusError 原用例全绿 + 新增 PrWait_PreflightHttp502_ReturnsTransientCode。 -->
<!-- 🤖 Auto Decision: GitHub 限流 403 的识别放在 GitHubApiFailures.IsRateLimited，兼容真实客户端（已归一为 429）与测试替身直接透传 403 的情形，只用 GitHub 限流文案信号，不把普通权限 403 当限流；替代方案是给 GitHubApiResponse 加 headers 字段（改动跨域契约、收益低）；验证：GitHubApiFailuresTests 403 限流/非限流两例、RunWatch 非限流 403 终态。 -->

### 3.3 P3 观测可见面 + P4 L1 标注与守门（提交 `2dfd80a17` / `a0c8da24b`）

- 测试：`Hands.ToolHandlers.Tests` 全量 847 passed；`Abstractions.Primitives.Tools.Tests` 193 passed；`Brain.Prompts.Tests` 232 passed；`Composition.Tests` 过滤 51 passed；`Mcp.Tests` 过滤 `McpToolBridgeTests` 17 passed；`Brain.Other.Tests` 过滤 `QueryEngineExecutionClassTests` 20 passed
- 编译：`Build-AllDomains.ps1` 239 项目通过；主工程 `JoinCode.csproj` 0 错误
- 门禁：`Verify-ToolExecutionPolicy.py` / `Verify-PromptYamlConsistency.py` / `Verify-FeatureFlagCatalog.py` / `Verify-ErrorCatalog.py` / `Verify-LineEndings.py` 全部 OK

### 3.4 P6 协议 v1 + 装饰层 + P7 失败台账与建议（提交 `f215dfd39`）

- 核心：`ToolCallProtocol`（`_retry` / `_retry_max_attempts` 解析、未知键 SV002、非法取值 SV003/SV004、剥离控制键）；`QueryEngine.ExecuteByExecutionClassAsync` 统一装饰层；`ToolRetryOverride` 进入 `ToolTaskStartOptions`；`ToolRetryLedger`（`ConcurrentDictionary` 不可变条目，600s 窗口 / 256 条上限）给出「历史失败建议」；`ToolTaskHost` 记录瞬态失败/耗尽/成功，耗尽文案带 `_retry_max_attempts=5` 建议；列表与快照显示 `attempt=N/max`
- 测试：`Hands.ToolHandlers.Tests` 过滤 35 passed（含 `RetryDisabledByCaller_StopsAfterFirstAttempt`、`RetryMaxAttemptsOverride_RaisesAttemptCapForThisCall`、`RetryExhausted_RecordsLedger_AndSuggestsNextCall`、`EffectiveMaxAttempts_HonorsCallerOverride`、`ShouldRetry_WhenCallerDisabled_IsFalse`），全量 847 passed；`Hands.ToolHandlers.Tests` 内新增 `ToolCallProtocolTests` 9 例 + `ToolRetryLedgerTests` 4 例；`Abstractions.Primitives.Tools.Tests` 193 passed；`Brain.Prompts.Tests` 232 passed；`Composition.Tests` 过滤 51 passed；`Brain.Other.Tests` 过滤 `QueryEngineExecutionClassTests` 20 passed（含 `ToolCallProtocol_StripsControlKeys_PassesRetryOverride_AndAttachesLedgerAdvice`、`ToolCallProtocol_UnknownControlKey_ReturnsErrorWithoutStartingHostOrTool`）
- 门禁：`Verify-FeatureFlagCatalog.py` → `[OK] 开关目录通过：22 开关 / 6 阈值 / 1148 参数 / 97 TUI 参数（分域 16 文件）`；其余四项 OK

### 3.5 P8 CI 失败日志并行落盘（提交 `ee05399c9`）

- 编译：`Gh.Tests.csproj` 成功；全仓 `Build-AllDomains.ps1` → `[build] 通过：239 个项目，用时 02:04.32`
- 测试：`Gh.Tests` 过滤新增 3 例 → `已通过! - 失败: 0，通过: 3`；全量 → `已通过! - 失败: 0，通过: 888，已跳过: 0，总计: 888`；rebase 到最新 main 后全量 890 passed（含上游新增用例）
- 落盘内容：`RunWait_Failed_ExportsFailedJobLogsToDisk_AndHintsFileRead` 断言 `失败日志已并行落盘（2/2 个 job`、`FileRead`、绝对路径、两个 `.log` 文件存在且含 `error CS0001`；`CiFailureLogBundle_FormatSection_ListsPathsAndMarksFailures` 断言截断 / 单 job 失败 / 超出上限标注不吞其他文件
- 门禁：五个校验脚本全部 OK；`Verify-LineEndings.py` → `[OK] 索引中的文本文件全部为 LF`

### 3.6 P9 真机验收（Mock LLM，无真实 API Key）

- 主程序真实产物：`artifacts\bin\JoinCode\Debug\net10.0\jcc.exe` 编译 `0 个错误`（00:01:20）
- 提示词 L2 真机输出（原样摘录）：
  - `jcc prompt --section tools` 首段：`瞬态失败（网络抖动 / 5xx / 限流）由托管层自动重试（标注“重试：瞬态失败自动重试”的工具，任务保持运行，不中途重新发 Pending）；终态结果（成功或重试耗尽）才是最终结论…`
  - 本轮补全全后台图例后同命令输出：工具调用协议 v1（所有工具通用）：参数里以 _ 开头的都是控制键，由协议层校验并剥离、不会传给工具——`_retry`（`"none"` 关闭本次自动重试 | `"auto"` 默认跟随工具声明）、`_retry_max_attempts`（1~10 调整本次尝试次数上限，1 等价不重试）；非法取值会直接返回 SV002/SV003/SV004 协议错误而不执行工具。
- L1 帮助真机：`jcc gh run wait --help` 输出 `工具: gh_run_wait`、`执行位: backend｜立即返回 task_id，结果稍后自动送回`、`重试: 瞬态失败自动重试（最多 3 次，任务保持运行，无需重发）`、`控制参数: 可加控制参数 _retry="none" 关闭本次自动重试，或 _retry_max_attempts=1~10 调整本次尝试上限（控制键由协议层剥离，不会传给工具）` 及完整参数表；`jcc gh run list --help` 输出 `重试: 不自动重试`；`jcc -h GitHub` → `gh  GitHub 操作 — 扁平元动词(pr/issue/repo/release/run/branch/api)`
- Mock LLM 端到端真机（`MockServer.E2E.Tests` 启动 Pipe MockServer 模拟 OpenAI 协议 + 真实 `jcc.exe`）：
  - 命令：`dotnet test test\mock\mock_server.e2e.tests\MockServer.E2E.Tests.csproj -c Debug --nologo --filter "FullyQualifiedName~Dsg066ProtocolE2ETests"`
  - 结果：`已通过! - 失败: 0，通过: 1，已跳过: 0，总计: 1，持续时间: 3 s - JoinCode.MockServer.E2E.Tests.dll (net10.0)`
  - 覆盖路线：MockServer 返回 LLM tool_calls（第一次 `read` 带 `_retry="none"` + `_retry_max_attempts=2`）→ 真实 jcc 装饰层剥离控制键并成功读取 `docs/README.md`；第二次返回 `read` 带 `_retry="bogus"` → 协议层拒绝返回「取值非法」、工具调用失败且不执行工具；第三次最终文本回复
- 未验证路径与原因：无真实 LLM API Key，未跑真实模型对话；真实 GitHub 5xx 网络抖动未在真机触发（由单测 `GitHubApiFailuresTests` / `GitHubRunPoller` 瞬态重试 / `ToolTaskHostRetryTests` 与 Mock LLM 协议路由结合覆盖）；CI 失败日志落盘的 API 响应源用 `FakeGitHubApiClient` + `InMemoryFileSystem` 覆盖（含文件路径/截断/单 job 失败）

### 3.7 合并前 CI 红修复与合入收尾（提交 `411874a77`，squash 合入 `54f1d1cb5`）

- 首轮 PR CI 三红与修复：
  - `architecture / gate`：组织层参考页过期（`docs/reference/params.md` / `errors.md` / `modules.md`）→ 重跑 `Sync-OrgReferenceDocs.py` 生成并提交，`--check` 通过
  - `Static gates`：`JCC4008` 锁原语门禁拦截 `CiFailureLogExporter.cs` 新增 `SemaphoreSlim` → 改用 `Parallel.ForEachAsync` + `MaxDegreeOfParallelism`，`Verify-NoLockPrimitives.py` 通过（28 个文件，64 处存量）
  - `Unit - abstractions-core`：`FeatureFlagCatalogParametersTests.Default_AllSections_LoadWithoutThrow` 仍断言开关数 20（现 22）→ 更新为 22，该测试类 8 passed
- 本地补验：`Gh.Tests` 相关 CI 日志落盘 3 passed；architecture gate 关键脚本（组织层参考页、ADR 编号、NoWarn、构建覆盖、用户参考页）全部通过；`Verify-LineEndings.py` 通过
- 合入收尾：PR #1121 最终 `30 通过, 0 失败`；`w2` 已 reset 到 `origin/main`（`54f1d1cb5`）并同步远端

<!-- 🤖 Auto Decision: 控制键解析放进 `ToolCallProtocol` 并由 `QueryEngine.ExecuteByExecutionClassAsync` 统一装饰调用，而不是每个工具自己处理；替代方案是工具基类改签名（影响 638 工具且无法覆盖 CLI/MCP 直调），统一入口同时让 MCP/CLI 同享协议；验证：`ToolCallProtocolTests` 9 例 + QueryEngine 协议 2 例 + Mock LLM 真机 E2E。 -->
<!-- 🤖 Auto Decision: 控制键提示在 `ToolExecutionClassText.RetryControlHint` 用字面量渲染而不引用 Hands 的 `ToolCallProtocol`，因 `Abstractions.Primitives.Tools` 不依赖 Hands；上限值从 `FeatureFlagCatalog.GetInt("ToolTaskRetry.MaxOverrideAttempts")` 取，避免两处常量漂移；验证：协议 E2E 非法值文案与 `Verify-PromptYamlConsistency.py`。 -->
<!-- 🤖 Auto Decision: 失败台账用 `ConcurrentDictionary` + 不可变 `LedgerEntry` 替代 `lock`（JCC4008 分析器禁用 lock）；`TryGetAdvice` 用 TryGet 模式替代可空返回（JCC11005 禁止公开可空返回 null）；验证：`ToolRetryLedgerTests` 4 例全绿。 -->
<!-- 🤖 Auto Decision: CI 失败日志落盘放在 gh 等待三工具失败分支的共享 helper `BuildCiFailureLogsSectionAsync`，不放进 `ToolTaskHost`（CI 日志是 gh 领域语义，且失败分支有 job ids 上下文）；单 job 异常只标注不抛，保留内联 200 行摘录兼容旧路径；替代方案是统一托管层后处理（拿不到 gh 私有 job 列表且会拖慢其他工具）；验证：Gh.Tests 新增 3 例 + 全量 888 passed。 -->
<!-- 🤖 Auto Decision: 全后台模式提示词图例也补上工具调用协议 v1 段——真机 `jcc prompt --section tools` 证明主路径渲染的是 `execution_legend_all_background` 而非 `execution_legend`，只改后者会让 AI 在默认模式看不到控制键；验证：重建后 `jcc prompt --section tools` 实际输出协议段。 -->