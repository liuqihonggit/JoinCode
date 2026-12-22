# 0231. 工具瞬态失败由托管层重试与 AI 可见面纵深防御

> 根因：RunAsync 改为 attempt 循环：只有终态（成功或耗尽重试）才完成 Completion；退避期间任务保持 Running、快照暴露 LastRetryError / NextRetryAt、心跳随 MarkRetry 刷新（看门狗不误判卡死）。前台仍只做50ms 短捕获窗口或 bounded 预算等待，故重试不会卡前台。
> 触发条件：涉及「工具瞬态失败由托管层重试与 AI 可见面纵深防御」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-20 实现，DSG066 / TASK323；已随 PR #1121 squash 合入 main `54f1d1cb5`；验收表中的施工期短哈希为 squash 前本地提交）
- 日期：2026-12-20
- 上游：[ADR 0173](../../component_strategy/0173-tool-execution-semantics.md)、[ADR 0220](../../component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)、[ADR 0221](0221-all-background-admission-and-bounded-wait-hook.md)、[ADR 0225](0225-tool-task-watchdog-evidence-probes-recovery-and-escalation-ticket.md)、[DSG066](../../../proposed/design/DSG066-工具瞬态失败托管重试与AI可见面纵深防御.md)
- 影响面：`ToolTaskHost`、`IToolTaskRetryPolicy` / `ToolTaskRetryPolicy`、`ToolCallProtocol`（协议 v1 装饰层）、`IToolRetryLedger` / `ToolRetryLedger`（失败台账）、`CiFailureLogExporter`（CI 失败日志并行落盘）、`ToolErrorCodes.IsTransient`、`GitHubApiFailures`、`ToolExecutionPolicy`（`retry` 字段）、`ToolExecutionClassText`、`ToolInfo`、`QueryEngine.ToolExecution`（协议解析 + 同 WaitKey 守门）、`BackgroundEventMetrics` / `BackgroundEventTexts` / 提示词与现状投影

## 1. 行为流程图

```mermaid
flowchart TD
    A["ToolTaskHost.RunAsync 第 N 次尝试"] --> B{"结果是否失败且错误码为结构化瞬态？"}
    B -->|否| C["终态：Completed / 原样 Failed（不重试）"]
    B -->|是| D{"工具声明 retry: transient 且开关开启？"}
    D -->|否| C
    D -->|是| E{"次数 < MaxAttempts 且未超 TotalBudget？"}
    E -->|否| F["终态 Failed：耗尽文案（已尝试 N 次 + 不要原样重发）"]
    E -->|是| G["快照写 LastRetryError / NextRetryAt，Attempt+1，按退避等待（刷新心跳，可被取消）"]
    G --> A
    A -.-> H["AI 可见面：描述/提示词/帮助/列表/完成回灌/现状投影/测试门禁 七层同源"]
    A -.-> I["QueryEngine 同 WaitKey 守门：已有 Running 任务则复用既有 task_id 返回 Pending，不再 host.Start"]
```

## 2. 决策

- **D1 — 重试在 `ToolTaskHost` 的后台任务内部完成，不是新起一层对外可见的任务。**
  `RunAsync` 改为 attempt 循环：只有终态（成功或耗尽重试）才完成 `Completion`；退避期间任务保持 `Running`、
  快照暴露 `LastRetryError` / `NextRetryAt`、心跳随 `MarkRetry` 刷新（看门狗不误判卡死）。前台仍只做
  50ms 短捕获窗口或 bounded 预算等待，故重试不会卡前台。
- **D2 — 只有「结构化瞬态错误码 + 工具显式声明」双条件同时满足才重试。**
  瞬态判据是 `ToolErrorCode.UpstreamTransient(EF005)` / `UpstreamRateLimited(EF006)`（`ToolErrorCodes.IsTransient`），
  由 GitHub 侧 `GitHubApiFailures`（0/408/425/5xx→EF005；429 或含限流文案的 403→EF006）统一产出；
  `tool_execution.yaml` 的 `retry: transient` 是唯一声明面（当前仅 `gh_pr_wait` / `gh_run_wait` / `gh_run_watch`）。
  非瞬态错误、未声明工具永远不重试 —— 不做“猜幂等”。
- **D3 — 退避与预算全部参数化，硬上限防无限挂起。**
  `MaxAttempts=3`（含首次）、`BaseDelayMs=2000`、`MaxDelayMs=30000`（指数 2s/4s/8s 封顶 30s）、
  `TotalBudgetMs=300000`（按活跃耗时计，不含系统睡眠）；总开关 `JCC_TOOL_TRANSIENT_RETRY` 默认 true，
  关闭或未装配策略时完全退回改造前行为（单次执行）。
- **D4 — 重试状态只由托管层与结构化字段驱动，七层 AI 可见面同源渲染，不另立登记面。**
  - L1 描述/帮助五通道：`ToolExecutionClassText.DescriptionSuffix` 在 `执行位：` 后追加 `重试：…`（`BaseToolRegistry`、MCP 桥、`ToolInfo.RetryLabel`、`/tools`、`CliNodeRunner -h`、`CliToolHelp` 的 `〔重试〕` 记号），N 由参数动态渲染；
  - L2 提示词：`tools.yml` 执行位图例与全后台图例追加瞬态重试规则段；
  - L3 运行中详情：`tool_task_list` / `tool_task_wait` 展示 `attempt` / `last_retry_error` / `next_retry` 与「重试中」行；
  - L4 完成回灌：`BackgroundEventTexts.ToolTaskCompleted` 带 `attempts` / `retried`，正文写「已自动重试 N-1 次后得到」；
  - L5 现状投影：`BackgroundStatusDigestProvider` 任务行内附「重试中第 N 次，上次 …」（旧渲染逐字不变）；
  - L6 同 WaitKey 守门：`QueryEngine.ExecuteHostedAsync` 在 `host.Start` 前查同会话 `Running && WaitKey 相同` 的任务，命中则不启动、`AdmitOffloaded` 投影 Pending 并返回既有 task_id，文案「已在等同一目标，勿重复发起；需要结果用 tool_task_wait」；
  - L7 测试门禁：`BaseToolRegistryTests.ToToolDefinitions_RetryDeclarationMatchesPolicyLabel` 断言每个工具描述里的重试标签与策略声明一致。
- **D5 — 耗尽重试的终态文案面向模型决策，不只是报错。**
  `BuildRetryExhaustedResult` 明写「工具已尝试 N 次（自动重试 N-1 次）仍失败：…；不要原样重发同一调用」，并保留原错误 JSON 供程序化消费。
- **D6 — 工具调用协议 v1 + 装饰层「两者都做」，控制键在统一执行入口剥离。**
  `ToolCallProtocol` 定义所有工具通用的 `_` 前缀控制键：`_retry`（`"auto"` 默认 | `"none"` 本次不重试）、`_retry_max_attempts`（1~10，本次尝试次数上限，1 等价不重试）；未知控制键返回 SV002、非法取值返回 SV003/SV004，直接返回协议错误而不执行工具。`QueryEngine.ExecuteByExecutionClassAsync` 是所有工具调用的统一装饰层：先解析协议、剥离控制键，再把干净参数与 `ToolRetryOverride` 交给托管层；协议解析不依赖具体工具类，gh/shell/read 等全部工具一视同仁。可见面由 `ToolExecutionClassText.RetryControlHint`、`CliNodeRunner -h`、`tools.yml` 两套图例共同暴露（不新增登记面）。
- **D7 — 失败台账把「历史失败次数」变成下一次调用的建议，而不是让 LLM 自己猜。**
  `IToolRetryLedger`（`ToolRetryLedger`，`ConcurrentDictionary` 不可变条目，窗口 600s / 上限 256 条）按 `WaitKey` 记录瞬态失败、重试耗尽与成功；托管启动前查询并附到 Pending 结果（「历史失败建议：…」）：频繁瞬态失败提示可继续自动重试或带 `_retry="none"`，重试耗尽建议下次带 `_retry_max_attempts=5`（1~10）提高上限。快照与列表展示 `attempt=N/max`（`RetryMaxAttempts`）。
- **D8 — CI 失败时默认把失败 job 日志并行落盘，AI 直接读文件而不是自己拼 gh 命令。**
  `CiFailureLogExporter` 在 `gh_run_wait`（普通 + fail-fast）/`gh_run_watch`/`gh_pr_wait` 失败分支并行拉取失败 job 日志（`GhCiFailureLogs.MaxConcurrency=4`、`MaxJobs=6`、`MaxBytesPerJob=5242880`，受 `JCC_GH_CI_FAILURE_LOGS` 默认 true 控制），写到 `{workingDir}/.jcc/ci-logs/run-{runId}/{jobId}-{job名}.log`，返回段列出绝对路径与大小并明确「直接用 FileRead 读取上述文件…无需再执行 gh run view --log」；单 job 拉取失败只标注该 job 不翻错，仍保留其余文件与既有内联摘录。

## 3. 替代方案（已拒绝）

| 方案 | 拒绝原因 |
|---|---|
| 各 gh 工具内部各写重试循环 | 口径漂移、观测分散，且工具内重试占着执行体不放；托管层统一后前台等待语义不变 |
| 对所有失败或所有工具都重试 | 写入/未知副作用双写风险；只认结构化瞬态码 + 显式 `retry: transient` 声明 |
| 重试时完成 `Completion` 再重新发起任务 | 会多路唤醒 LLM、产生多个 task_id，正是要消除的 token 浪费来源 |
| 靠提示词口头约定“失败别慌” | 模型看不到或记不住就没有纵深；七层同源可见面 + 同 WaitKey 守门才是工程层兜底 |
| 重复发起时抛错误拒绝 | 模型可能换工具/换参数重试；返回既有 task_id 的 Pending 才让它自然等待既有结果 |
| 每个工具自己解析 `_retry` 参数 | 638 个工具口径必然漂移；统一装饰层在 `QueryEngine` 入口一次剥离 + 校验，工具本体零改动 |
| 只在提示词写控制键 / 只做协议不做可见面 | 模型探索不到就只会反复失败；协议（硬校验）+ 提示词 + `-h` + 结果文案（纵深防御）同时给，才不靠猜 |
| CI 失败让 AI 再跑 `gh run view --log` | 多一轮往返且可能撞限流；默认并行落盘 + 给绝对路径 + 提示 `FileRead`，一轮就能读日志 |

## 4. 开关与参数

| 开关 / 参数 | 默认 | 作用 |
|---|---|---|
| `JCC_TOOL_TRANSIENT_RETRY`（`ToolTransientRetry`） | `true` | 托管层瞬态重试总开关；关闭即退回单次执行 |
| `ToolTaskRetry.MaxAttempts` | `3` | 最大尝试次数（含首次） |
| `ToolTaskRetry.BaseDelayMs` / `MaxDelayMs` | `2000` / `30000` | 指数退避起点与上限 |
| `ToolTaskRetry.TotalBudgetMs` | `300000` | 重试总预算（活跃耗时），耗尽即终态失败 |
| `tool_execution.yaml` `retry` | `none` | 工具级 `transient` / `none`，组默认可继承、工具可覆盖；非法值解析抛错，`Verify-ToolExecutionPolicy.py` 门禁校验 |
| `ToolTaskRetry.MaxOverrideAttempts` | `10` | 协议控制键 `_retry_max_attempts` 允许的上限 |
| `ToolTaskRetry.LedgerWindowMs` / `LedgerMaxEntries` | `600000` / `256` | 失败台账保留窗口与条目上限 |
| `JCC_GH_CI_FAILURE_LOGS`（`GhCiFailureLogs`） | `true` | CI 失败日志并行落盘开关 |
| `GhCiFailureLogs.MaxJobs` / `MaxConcurrency` / `MaxBytesPerJob` | `6` / `4` / `5242880` | 落盘 job 数上限、并行度、单 job 字节截断上限 |

## 5. 验收

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| EF005/EF006 + `ToolErrorCodes.IsTransient` + `GitHubApiFailures` | gh 等待类工具、`GitHubRunPoller` | ✅ | ✅ `Gh.Tests` 全量 890 passed（502 轮询继续、PrWait 前置 502→EF005、RunWatch 非限流 403 终态） |
| `IToolTaskRetryPolicy` / `ToolTaskRetryPolicy` + `ToolTaskHost` attempt 循环 | `ToolTaskHost.Start/RunAsync`、`TryRestart` | ✅ | ✅ `ToolTaskHostRetryTests` 等（成功/耗尽/非瞬态/退避/取消/无策略/调用方 `_retry=none`/上限覆盖/台账记录），`Hands.ToolHandlers.Tests` 全量 847 passed |
| `tool_execution.yaml` `retry` 声明面 | 三个 gh 等待工具 | ✅ | ✅ `ToolExecutionPolicyTests`；`Verify-ToolExecutionPolicy.py` OK（13 分组 638 工具） |
| 观测三计数与 L2–L5 文案 | `BackgroundEventMetrics` / `tool_task_*` / 完成回灌 / 现状投影 / 提示词 | ✅ | ✅ `Hands.ToolHandlers.Tests` 847 passed、`Brain.Prompts.Tests` 232 passed、`Composition.Tests` 过滤 51 passed、`Verify-PromptYamlConsistency.py` OK（88 个 yml） |
| L1 五通道 `重试：` 标注 | `ToolExecutionClassText` / `BaseToolRegistry` / `ToolsSection` / MCP 桥 / `-h` / `/tools` / `GhSubCommand.RenderToolHelp` | ✅ | ✅ `Abstractions.Primitives.Tools.Tests` 193 passed（含 `ToToolDefinitions_RetryDeclarationMatchesPolicyLabel`）、`Mcp.Tests` 17 passed；真机 `jcc gh run wait --help` 输出 `执行位` / `重试` / `控制参数` 行，`jcc gh run list --help` 输出 `重试: 不自动重试`（TASK323 §3.6） |
| L6 同 WaitKey 重复发起守门 | `QueryEngine.ExecuteHostedAsync` | ✅ | ✅ `QueryEngineExecutionClassTests` 过滤 20 passed（含 `DuplicateWaitKey_WhileSameTargetRunning_ReusesExistingTaskWithoutStartingAgain`） |
| 工具调用协议 v1 + 装饰层（P6） | `ToolCallProtocol` / `QueryEngine.ExecuteByExecutionClassAsync` / 可见面 | ✅ `f215dfd39` | ✅ `ToolCallProtocolTests` 9 例、`QueryEngineExecutionClassTests` 2 例协议用例、`Hands.ToolHandlers.Tests` 847 passed；Mock LLM 真机 E2E `Dsg066ProtocolE2ETests` 通过（合法控制键剥离后 read 成功、`_retry=bogus` 返回「取值非法」且工具失败） |
| 失败台账 + 建议 + `attempt=N/max`（P7） | `IToolRetryLedger` / `ToolRetryLedger` / `ToolTaskHost` / `BuildPendingResult` / `tool_task_*` | ✅ `f215dfd39` | ✅ `ToolRetryLedgerTests` 4 例、`RetryExhausted_RecordsLedger_AndSuggestsNextCall`、`Hands.ToolHandlers.Tests` 847 passed |
| CI 失败日志并行落盘（P8） | `CiFailureLogExporter` / `RunWait` / `RunOther` / `PrWait` | ✅ `ee05399c9` | ✅ `RunWait_Failed_ExportsFailedJobLogsToDisk_AndHintsFileRead`、`CiFailureLogBundle_FormatSection_ListsPathsAndMarksFailures`、`Gh.Tests` 全量 890 passed |
| 合并前 CI 修复与合入收尾 | `CiFailureLogExporter`（锁原语门禁）/ 参数目录测试 / 参考页 | ✅ `411874a77` | ✅ `Verify-NoLockPrimitives.py` 28 文件 64 处通过；`FeatureFlagCatalogParametersTests` 8 passed；`Sync-OrgReferenceDocs.py --check` 通过；PR #1121 最终 30/30 checks 通过，squash 合入 `54f1d1cb5` |
| 全仓全量编译 + 门禁 | 16 功能域 | ✅ | ✅ `Build-AllDomains.ps1` 通过 239 项目 02:04.32；`Verify-ToolExecutionPolicy.py` / `Verify-PromptYamlConsistency.py` / `Verify-FeatureFlagCatalog.py`（22 开关 / 6 阈值 / 1148 参数 / 97 TUI 参数）/ `Verify-ErrorCatalog.py` / `Verify-LineEndings.py` 全部 OK |
