# DSG066 工具瞬态失败托管重试与 AI 可见面纵深防御

> 状态：**设计稿 v2（2026-12-20，P0–P5 已施工；v2 补充 LLM 可控范围 / 工具协议与装饰层 / 失败台账 / CI 失败日志自动落盘，见 §13–§15）** · 基线：`738379d2f`（PR #1118 合并，分支 `w2`）· 编号：DSG066（DSG063 已存在两个同号文件，新编号取当前最大号 + 1）
>
> 上游：[ADR 0173](../../implemented/adr/component_strategy/0173-tool-execution-semantics-registry.md)（工具执行语义注册）、[ADR 0172](../../implemented/adr/architecture/0172-execution-ownership-background.md)（执行权归后台）、[ADR 0220](../../implemented/adr/component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)（执行位可见化与调用生命周期状态机）、[ADR 0221](../../implemented/adr/architecture/0221-all-background-admission-and-bounded-wait-hook.md)（万物皆后台与有界等待钩子）、[ADR 0224](../../implemented/adr/architecture/0224-tool-task-watchdog-and-health-fsm.md) / [ADR 0225](../../implemented/adr/architecture/0225-tool-task-watchdog-evidence-probes-recovery-and-escalation-ticket.md)（看门狗与受限自动恢复）、[ADR 0198](../../implemented/adr/architecture/0198-background-status-digest-and-await-gate-validation.md) / [DSG058](../../implemented/design/DSG058-后台投影统一设计-等待目标分组与通知压实.md)（后台投影）、[ADR 0036](../../implemented/adr/platform_transport/0036-defense-in-depth-l1-l10.md)（纵深防御）
>
> 影响面：`ToolResult` / `ToolErrorCode` / `ToolErrorCodes`、`IToolTaskHost` / `ToolTaskHost` / `ToolTaskSnapshot`、`QueryEngine.ToolExecution`、`ToolTaskToolHandlers`、`BackgroundEventTexts` / `BackgroundStatusDigestProvider` / `BackgroundEventMetrics`、`ToolExecutionPolicy` / `resources/tools/tool_execution.yaml`、`GitHubRunPoller` / `GitHubToolHandlers`（RunWait / PrWait / RunOther / RunView.Resolve）、`resources/prompts/sections/tools/tools.yml` / `workflow/round_gate.yml`、`ToolExecutionClassText`
>
> 一句话：**可恢复故障不直接唤醒 LLM —— 托管层在预算内重试瞬态失败（任务保持 Running、不阻塞前台），只有终态才回灌；同时用「提示词 + 结果文本 + 现状投影 + 工程守门 + 门禁」纵深引导 AI 必然看到这条规则。**

---

## 0. 结论（先看这里）

- **现状**：工程已有「托管执行」——`IToolTaskHost` / `ToolTaskHost`（`tooltask-*` 句柄、`tool_task_wait/output/cancel/list` 控制面、`IAgentWaker` 完成唤醒，ADR 0173 / 0220 / 0221）；但**没有「托管重试」契约**。gh 等待类工具遇到网络瞬断会在若干路径提前终态，终态会触发 `WakeWhenToolTaskCompletesAsync` 唤醒 LLM（空闲时会话直接开新轮），LLM 最自然的动作是重发同一个 `gh_run_wait` —— 白烧至少一整轮完整上下文的 token。
- **目标**：在工具任务边界上新增「瞬态失败由托管层在预算内重试、耗尽才交回 LLM」的契约，分五块落地：
  1. **D1 结构化瞬态信号**：`ToolResult` 能机器可读地标注「这是瞬态、可重试」；
  2. **D2 托管层 attempt 循环**：`ToolTaskHost` 内按预算重试，重试期间不写终态、不完成 `Completion`；
  3. **D3 gh 等待类接入**：`gh_pr_wait` / `gh_run_wait` / `gh_run_watch` 声明 `retry: transient`，补齐 5xx / 前置解析等漏口；
  4. **D4 AI 可见面纵深防御**：提示词 + 工具描述 + 运行时结果文本 + 后台现状投影 + 列表 + 工程守门 + 门禁，七层都摆着同一句真相；
  5. **D5 工程守门**：同一 `WaitKey` 已有 Running 任务时重复发起不新建第二个任务。
- **五条不变量**：不卡前台（前台仍只等 50ms 短捕获窗口 / 控制面 2s 硬超时）；只重试只读幂等工具（写入 / 未知 / MCP 不重试）；超时与确定性失败不重试（继续交回 LLM 做语义决策）；重试有界（次数 × 退避 × 总时限）且可取消；耗尽文案写明重试次数并给下一步。
- **分期**：P0 打信号 → P1 托管层 → P2 gh 接入 → P3 观测与 AI 可见面 → P4 工程守门与门禁 → P5 真机验收。

---

## 1. 问题

### 1.1 一次 502 的代价链

```
gh_run_wait（后台托管，task_id）
  → 轮询中 HTTP 502
  → Poller 判 Error（终态）→ ToolTaskHost 记 Failed
  → QueryEngine.WakeWhenToolTaskCompletesAsync → IAgentWaker.WakeAsync(BackgroundTaskCompleted)
  → 空闲会话 StartedTurn：一整轮 LLM 调用（系统提示 + 历史 / 压缩摘要）
  → LLM 推理后再次发 gh_run_wait → 新 task_id → 闸门 6 等候 → 完成再唤醒
```

每多一次「提前终态 → 唤醒」，就是一次完整模型往返 + 整段上下文 token；上下文刚被压缩过时还多一次缓存未命中。

### 1.2 现状：重试散在三处，没有一处是托管层负责（证据）

| 层 | 已经做了什么 | 缺口 | 证据 |
|---|---|---|---|
| 工具内轮询器 | `ClassifyApiFailure` 仅把 `StatusCode==0` 判为瞬态并退避重试；`PollUntilAsync` 把 `IOException` / `HttpRequestException` 当瞬态继续 | **HTTP 5xx（500/502/503/504）当终态 `Error`**；`GhRunWatchAsync` 只对 `0/429/403` 重试，502 直接 `Fail` | `modules/tools/gh/run_meta/GitHubRunPoller.cs:59-62, 85-94`；`modules/tools/gh/handlers/GitHubToolHandlers.RunOther.cs:137-147` |
| 前置解析 | FIX011 给 `ResolveRunIdAsync` 加了有限瞬态重试 `SendResolveWithTransientRetryAsync`（`GitHubToolHandlers.ResolveTransientRetries`） | **`gh_pr_wait` 开头拉 `pulls/{n}` 的 head sha，一次失败就直接 `Fail`**；fail_fast 的 `ResolveRunIdFromHeadShaAsync` 同理；`ResolveRunIdAsync` 只对非具体 run id（短数字/非数字）走前置 | `modules/tools/gh/handlers/GitHubToolHandlers.RunView.Resolve.cs:10-30, 41-52`；`modules/tools/gh/handlers/GitHubToolHandlers.PrWait.cs:32-33` |
| 看门狗受限恢复 | `ToolTaskRecoveryExecutor.TryRecover` + `IToolTaskHost.TryRestart`：Escalated 时重启只读任务（ADR 0225） | 只在卡住 ≥ Escalated（默认 `WatchdogEscalateMs=3600000`，1 小时）触发；分类是**名称启发**（`read/list/search/get/view/query/status/check/find`），`gh_run_wait` / `gh_pr_wait` 不含这些词 → `NonRetryable`，不自动恢复 | `modules/cognition/brain_query/query2/token_budget/perception/sources/ToolTaskRecoveryAdvisor.cs:34-36, 59-71` |
| 终态唤醒 | `WakeWhenToolTaskCompletesAsync` 对成功 / 失败一视同仁调 `IAgentWaker.WakeAsync` | 瞬态失败也走这条路 → 唤醒 LLM | `modules/cognition/brain_query/query2/token_budget/core/QueryEngine.ToolExecution.cs:343-382` |
| 结果契约 | `ToolResult.IsError` / `ToolResult.ErrorCode`（仅权限类有值） | **没有「瞬态可重试」的结构化信号**；gh 的 `Fail()` 默认落 `ExecutionFailed` | `modules/abstractions/abstractions_models/models/models_tools/ToolResult.cs:30-37`；`modules/tools/gh/handlers/GitHubToolHandlers.cs:119-121` |

### 1.3 为什么不继续「每个工具各改各的」

每加一个长跑工具就得重写一套瞬态判定与退避；口径不一致（5xx 算不算瞬态、不同工具结论不同）；没有统一观测（不知道重试了几次、救回没有）；LLM 看到的文案各说各话；看门狗分类靠名字猜，wait 类工具还被猜成 `NonRetryable`。需要一个落在工具任务边界上的统一契约。

---

## 2. 目标 / 非目标

**目标**

1. 瞬态失败在托管层预算内自动吸收，**不触发完成唤醒、不把中间失败结果交给 LLM**。
2. 终态语义不变（成功 / 确定性失败 / 预算耗尽 / 取消 / 放弃），只唤醒一次，且文案带重试次数。
3. **不改变任何前台等待预算**；不新增前台阻塞路径（见 §6）。
4. AI 在提示词、工具描述、结果文本、背景投影、列表、守门、门禁七处都必然看到「重试语义」（见 §5.4）。

**非目标（本设计不做）**

- 不做「所有失败都自动重试」：写入 / 未知副作用 / MCP 外部工具仍不自动重试（ADR 0225 结论）。
- 不接管语义决策：`gh_run_wait` 的 30 分钟超时、404 / 401 / 权限错依旧直接回灌 LLM（ADR 0172 执行权归主代理）。
- 不做同 `WaitKey` 任务自动融合（ADR 0198 已否决：融合会丢句柄）；只挡重复新建（§5.5）。
- 不改 `ToolCallLifecycle` 的七相状态机（ADR 0220），不新增第二台 FSM。
- 不扩展到 github 之外的组（后续按显式声明逐个评估）。

---

## 3. 边界与不变量

| # | 不变量 | 依据 |
|---|---|---|
| I1 | 只重试「瞬态可重试」——**工具显式声明 `retry: transient` 且结果带结构化瞬态码**，两者同时成立 | 本设计 |
| I2 | 写入 / 未知副作用 / MCP 外部工具永不自动重试 | ADR 0225 §D3 |
| I3 | 次数、退避、总时限三重预算，耗尽即终态 | 本设计 §5.2 |
| I4 | 重试期间 `Completion` 不完成、任务保持 Running、写进度心跳；重试退避走活跃时钟口径 | ADR 0221 / 0177 / 0224 |
| I5 | 取消（`tool_task_cancel` / `CancelSession` / 回合取消）必须能在退避等待内立即打断 | ADR 0172 阶段 B/D、0227 D5 |
| I6 | 前台等待预算不变：业务 50ms 短捕获窗口；控制面 2s 硬超时；`tool_task_wait` 单泵 1s | ADR 0221 §4、0227 D4 |
| I7 | 只有真正终态才唤醒，且只唤醒一次；文案带 `attempts` / `retried` | ADR 0171 / 0173 P5b |
| I8 | `gh_run_wait` 超时、404 / 401 / 权限类确定性失败**不重试**，继续交给 LLM 决策 | ADR 0172 |

---

## 4. 设计总览

### 4.1 目标链路

```mermaid
flowchart TD
    A["业务工具调用 (gh_run_wait)"] --> B["QueryEngine: host.Start → 50ms 短捕获"]
    B -->|50ms 内完成| Z["直接返回真实结果"]
    B -->|未完成| C["返回 Pending(task_id)，回合结束（闸门 6 等候）"]
    C --> D["ToolTaskHost.RunAsync: attempt N 执行工具"]
    D -->|成功| E["终态 Completed → Completion 完成 → WakeAsync 一次"]
    D -->|确定性失败 / 超时 / 取消| F["终态 Failed / Cancelled → WakeAsync 一次"]
    D -->|结构化瞬态 + 已声明 retry| G{"预算未耗尽?"}
    G -->|是| H["保持 Running，写 progress：第 N/M 次重试；Task.Delay(退避, CancelToken)"]
    H --> D
    G -->|否| I["终态 Failed（文案：已重试 N 次仍失败）→ WakeAsync 一次"]
```

### 4.2 改动面一览

| 模块 | 改动 | 坚决不动 |
|---|---|---|
| `ToolResult` / `ToolErrorCode` | 结构化瞬态错误码 + `IsTransient` 判定 | 现有错误码语义、传输 JSON 形态 |
| `ToolTaskHost` / `IToolTaskHost` | `RunAsync` 外 attempt 循环；快照补 `LastRetryError` / `NextRetryAt` | `Start` 立即返回、`TryCancel`、`CancelSession`、`TryRestart`、`ToolCallLifecycle` |
| `QueryEngine.ToolExecution` | 仅加重复发起守门（§5.5）与 Pending 文案一句 | 50ms 捕获窗口、控制面 2s 预算、唤醒链路、60s 等 |
| `gh` 工具 | 5xx / 限流归类、`PrWait` 前置补齐、`tool_execution.yaml` retry 声明 | 轮询器结构、超时语义、既有 `ClassifyApiFailure` 对 0 的判据 |
| prompts / 可见面 | `tools.yml`、`round_gate.yml`、`tool_task_*` 输出、`BackgroundEventTexts`、`<background-status>`、`ToolExecutionClassText` | 注入时机与不落库规则（ADR 0198） |

---

## 5. 模块设计

### 5.1 D1 结构化瞬态信号

**现状**：`ToolErrorCode` 只有参数 / 权限 / 未找到 / `EF001-EF004` / 取消几类，`ToolErrorCodes` 只认 `IsPermissionDenial` / `IsExpectedOutcome`；`GitHubToolHandlers.Fail()` 调 `ToolResultBuilder.Error().WithText(...)`，没有 error code。

**设计**：

- `ToolErrorCode` 增两个 `execution_failed` 子码：

  | 枚举 | 值 | 含义 |
  |---|---|---|
  | `UpstreamTransient` | `EF005` | 传输层失败 / 上游 5xx / 单次请求超时（可重试） |
  | `UpstreamRateLimited` | `EF006` | 429 或带限流特征的 403（可重试，可带 `Retry-After` 作为 delay hint） |

- `ToolErrorCodes` 增 `IsTransient(string? errorCode)`，只认真 `EF005` / `EF006`（**禁止对结果文本做关键词匹配**，沿用 TASK125 / TASK231 的纪律）。
- gh 侧统一出口：在 `GitHubToolHandlers` 增加 `FailFromResponse(GitHubApiResponse response)`（或等价 helper），所有「把 API 响应转错误结果」的出口用它：

  | GitHub 响应 | 归类 | 依据 |
  |---|---|---|
  | `StatusCode==0`（传输层失败 / 断连） | 瞬态 `EF005` | 现有 `ClassifyApiFailure` 判据 |
  | `408` / `425` / `500` / `502` / `503` / `504` | 瞬态 `EF005` | 上游暂时不可用 |
  | `429`；`403` 且带限流特征（`x-ratelimit-remaining: 0` / `Retry-After`） | 瞬态 `EF006` | GitHub 限流；**无限流特征的 403 保持终态**，避免把权限拒绝当限流重试 |
  | `401` / `403`（非限流）/ `404` / `422` | 终态 | 确定性失败 |
  | JSON 解析失败 | 默认终态 | 结构错误；如响应体明显是网关错误页可由调用方显式标 `EF005` |

- `GitHubRunPoller.ClassifyApiFailure` 同步扩为上述瞬态集合（`408/425/429/5xx` 与限流 403 也归 `TransientError`），`GhRunWatchAsync` 的 `0/429/403` 判断收敛到同一分类函数，消灭两处口径。

> 注：`Fail(...)` 的现有调用点很多，P0 只改「等待类工具的终态失败出口 + 公共 helper」即可满足本设计；其余工具随接触逐步接，不搞一次性全仓替换。

### 5.2 D2 托管层重试执行器

**新增零件**（沿用 0225 / 0227 的零件化 + YAML 装配风格）：

- `IToolTaskRetryPolicy`（冻结接口，可 YAML 装配实现/替换）：
  - `bool ShouldRetry(ToolTaskStartOptions options, ToolResult result)` —— `ToolErrorCodes.IsTransient(result.ErrorCode)` 且该工具在 `tool_execution.yaml` 声明 `retry: transient`（默认 `none`）且组不是写入 / 外部组；
  - `TimeSpan NextDelay(int attempt)` —— `min(BaseDelay × 2^(attempt-1), MaxDelay)`（可选 jitter），参数走 `FeatureFlagCatalog`；
  - `bool BudgetExhausted(int attempt, TimeSpan activeElapsed)` —— 次数或总时限到顶。
- 默认实现 `ToolTaskRetryPolicy`（读 yaml 参数）；`ToolTaskHost` 构造注入可空 `IToolTaskRetryPolicy`（未装配 / 开关关闭 → 现状行为）。装配点走 `resources/composition/services/*.yaml`，不写 `[Register]`（ADR 0180）。

**执行流程**（`ToolTaskHost` 内，`RunAsync` 外包 attempt 循环）：

```text
Start/Launch:  仍只做 entry 创建 + Task.Run(RunWithRetryAsync) + 立即返回句柄
RunWithRetryAsync(entry, execute):
    attempt = 1; budgetStart = activeClock.Active
    loop:
        result = await execute(entry.CancelSource.Token)   // 异常的「失败结果」映射沿用现有逻辑
        if !retryPolicy.ShouldRetry(entry.Options, result): return finalize(entry, result)
        if retryPolicy.BudgetExhausted(attempt, activeClock.Active - budgetStart): return finalizeExhausted(entry, result, attempt)
        // 关键：此处不写终态、不完成 Completion
        entry.MarkRetryAttempt(attempt, result.Error)      // 写 LastRetryError / NextRetryAt；ReportProgress 心跳
        await Task.Delay(retryPolicy.NextDelay(attempt), entry.CancelSource.Token)
        attempt++
```

**`ToolTaskEntry` / `ToolTaskSnapshot` 字段**：

- `Attempt`（已有，`IToolTaskHost.cs:101`，语义为「第几次尝试，首次 = 1」；看门狗 `TryRestart` 也 +1，共用）——重试循环每轮 `attempt++` 并投影到快照；
- 新增 `LastRetryError`（上次瞬态错误摘要）与 `NextRetryAt`（下次重试时间，可空）——只读投影，供 `tool_task_list` / `Running` 文本 / 摘要渲染；
- `Retrying` 可由 `Attempt > 1 && Status == Running` 推导，不单独存字段。

**终态与取消（先写者胜不破坏）**：

- `entry.Complete` / `entry.Fail` **只在循环最终一次执行后**调用；`ToolTaskEntry.TryCancel` 先写 Cancelled 再 `CancelSource.Cancel()`，令 `Task.Delay` 抛 `OperationCanceledException`，循环退出且不再写状态 → 保留「终态先写者胜」。
- 重试中 `Cancelled` 的文案与现有 `tool_task_cancel` 路径一致，不新增分支。
- 所有等待都是 `Task.Delay(delay, entry.CancelSource.Token).ConfigureAwait(false)`；**禁止** `Thread.Sleep` / `.Result` / `.Wait()`（仓库分析器 + 门禁会拦）。
- 重试退避期间：任务状态仍是 `Running`，快照 `Elapsed` 按活跃时钟继续涨（合理——任务确实在运行中），`LastProgressAt` 更新为最近一次重试心跳；看门狗的 Suspect（默认 5 分钟）若被长重试触发，如实上报并显示重试证据即可。

**双层不叠加规则**：

- **轮询循环内**瞬态（连接断开 / 单次请求超时 / 5xx / 限流）由 `GitHubRunPoller` 自己退避重试，保有 30 分钟总期限与轮询状态；
- **轮询循环外**的单次 IO（前置解析、失败后拉日志等）或工具提前返回的瞬态错误，才由托管层重试整次调用（wait 类只读，重跑只是重新开始轮询）；
- 托管层**不重试** `RunWaitOutcome.Timeout`（它返回 `Ok(...)` 超时文案，不是 `IsError`），也不重试确定性错误码。

### 5.3 D3 gh 等待类接入

- `resources/tools/tool_execution.yaml` 增加 `retry` 字段：取值 `transient` / `none`（默认 `none`），组级默认 + 工具级覆盖，解析规则与现有 `execution` 同构。**github 组**显式声明：`gh_pr_wait`、`gh_run_wait`、`gh_run_watch` → `retry: transient`。
  - 同步改：`ToolExecutionPolicy` 解析（严格、不静默兜底）、`Verify-ToolExecutionPolicy.py`（枚举对账）、`ToolExecutionClassText`（模型可见面，见 §5.4）。
- `GitHubToolHandlers.PrWait.cs:32-33` 的前置 `pulls/{n}` 查询：改用与 `SendResolveWithTransientRetryAsync` 相同的瞬态 helper（或依赖托管层重试整次调用，二选一，不要双层叠加）；fail_fast 的 `ResolveRunIdFromHeadShaAsync` 失败也走同一判定。
- `GitHubRunPoller.ClassifyApiFailure` 扩瞬态集合；`GhRunWatchAsync` 收敛到同一函数。
- **保持不重试**：`RunWaitOutcome.Timeout`、`RunWaitPreflightTimeout`、404 / 401 / 403（非限流）→ 继续交回 LLM。

### 5.4 D4 AI 可见面纵深防御（提示词 + 工程层引导）

**原则**：不要求模型记住规则；**每个它要做决定的位置都摆着真相**；任一层失效仍有下一层兜底。沿镜像 ADR 0220 对「执行位」的五通道做法，把「重试语义」也做成模型可见面的固定标注。

| 层 | 模型看到什么 | 落点 | 该层失效时谁兜底 |
|---|---|---|---|
| **L1 工具摘要 / 描述（静态）** | 工具摘要写「瞬态失败自动重试」；描述尾部与 `执行位：` 并列追加 `重试：瞬态失败自动重试（最多 3 次，任务保持运行，无需重发）`；未声明工具 help 写明 `重试：不自动重试`（不让模型猜） | `[McpTool]` 摘要（`gh_run_wait` / `gh_pr_wait` / `gh_run_watch`）；`ToolExecutionClassText` 同款后缀（`ToolExecutionClassText.cs:63, 86`）；走五通道：`BaseToolRegistry.Describe` → 三 Provider 原生 tools 描述、`ToolsSection`、`McpToolBridge`、CLI `<exe> <tool> -h`、`/tools`（`ToolInfo` 加 `RetryLabel`） | 模型挑选工具时即可见，无需探索实现 |
| **L2 系统提示词** | `tools.yml:31`「万物皆后台」段补规则：瞬态失败由托管层自动重试、任务保持 Running、**终态结果才是最终结论**、看到「重试中」不要 `tool_task_cancel` 也不要重发同一调用、不要用 `tool_task_wait` 反复轮询（等候走闸门 6，完成会回灌）；`round_gate.yml` 等候后台提示补同义一句 | `resources/prompts/sections/tools/tools.yml:31`、`resources/prompts/sections/workflow/round_gate.yml` | 上下文压缩可能摘要化 → L3 / L4 |
| **L3 运行时结果文本（决策点真相）** | ① `BuildPendingResult` 补一句「期间瞬态失败会自动重试，不会再发 Pending」；② `tool_task_wait` / `tool_task_output` 的 Running 写重试详情（见下方样例）；③ 完成回灌 XML 加 `attempts="N" retried="true"`，正文写「已自动重试 N 次后成功」；④ 耗尽文案写「已自动重试 N 次仍失败（最后一次错误：…）。不要原样重发；可换 …」 | `QueryEngine.ToolExecution.cs:418-442`；`ToolTaskToolHandlers.cs:181-189, 158-173`；`BackgroundEventTexts.cs:82-92` | 结果文本是模型必读项，压缩不掉 |
| **L4 后台现状投影** | `<background-status>` 行内显示 `重试 2/3`（+ 上次错误摘要 / 下次重试时间） | `BackgroundStatusDigestProvider`（DSG058 分组渲染，开关 `JCC_BG_WAIT_TARGET`） | 每回合首重注入、不落库（ADR 0198），压缩后仍在 |
| **L5 主动查询面** | `tool_task_list` 增 `attempt` / `lastError`；`shell_background_list` 末尾 `Background events:` 行增 `transient_retry=a / retry_ok=b / retry_exhausted=c` | `ToolTaskToolHandlers.cs:136-156`、`BackgroundEventMetrics.cs:141` 同型 `Interlocked` 计数 | 模型 / 用户主动查时能自证「在重试不是卡死」 |
| **L6 工程守门（不靠自觉）** | 同一 `WaitKey` 已有 Running 等待任务时，模型再发同一等待工具：**不新建第二个任务**，返回既有 `task_id` + 「已在等同一目标，勿重复发起；要结果用 tool_task_wait」 | `QueryEngine.StartHostedExecution`（`QueryEngine.ToolExecution.cs:199-212`）前查 `IToolTaskHost.List(sessionId)`，比对 `WaitKey`（`WaitTarget.FromToolCall` 已生成，`WaitTarget.cs:38`）；只在 `WaitKey` 非空时生效 | 模型忘了提示词直接重发也挡得住（**只挡重复新建，不做融合**——ADR 0198 已否决融合） |
| **L7 门禁 / 单测（防漂移）** | 每个声明 `retry: transient` 的工具 `ToToolDefinitions` 描述含 `重试：`（对照 `BaseToolRegistryTests.ToToolDefinitions_EveryBaseToolCarriesExecutionLabel`，`:54-65`）；`Verify-ToolExecutionPolicy.py` 校验 `retry` 取值；`Verify-PromptYamlConsistency.py`；真机 `jcc prompt --section tools`、`<exe> gh_run_wait -h`、`/tools` 都看得到 | 既有门禁脚本 + 测试 | 提示词 / YAML / 代码三处漂移在编译或 CI 阶段失败 |

**文案样例（给评审定稿）**：

- 工具描述后缀：`\n重试：瞬态失败自动重试（最多 3 次，任务保持运行，无需重发）`
- `tool_task_wait` Running：
  `任务 tooltask-xxx（gh_run_wait · Run 12345）仍在运行（已运行 2 分 10 秒，第 2/3 次重试，上次错误：HTTP 502；下次重试 8 秒后）。这不是失败，不要重发同一调用。`
- 完成回灌：
  `<tool-task-completed task_id="tooltask-xxx" tool="gh_run_wait" is_error="false" attempts="2" retried="true" subject="Run 12345">这是此前 task_id=tooltask-xxx 的那次调用的最终结果（已自动重试 1 次后成功，用时 5 分 10 秒）…`
- 耗尽：`已自动重试 3 次仍失败（最后一次错误：HTTP 502）。不要原样重发；可换 gh_run_view <id> 查看或稍后手动重试。`

### 5.5 D5 工程守门（重复发起）

- 位置：`QueryEngine.StartHostedExecution` 之前；条件：`sessionId` 非空、`WaitKey` 非空、`IToolTaskHost.List(sessionId)` 里已有 `Status == Running && WaitKey == 本次 WaitKey` 的任务。
- 行为：不调 `host.Start`，直接返回一条 `State = Pending` 的结果（`BackgroundTaskId = 既有 task_id`），文案「已在等同一目标（task_id=…），勿重复发起；需要结果用 tool_task_wait」；本次生命周期走 `Offloaded` 投影（与 `BuildPendingResult` 同口径）。
- 代价：一次内存字典扫描（任务数很小），无 IO、无等待，不影响前台预算。
- 明确不做：不把两个已存在的任务融合（ADR 0198 已否决），不动已有任务的归属 / 计时。

---

## 6. 不卡前台论证

### 6.1 前后台两条泳道

```
前台（QueryEngine 调用线程）              后台（ToolTaskHost 里 Task.Run 的 RunWithRetryAsync）
t=0     host.Start() → 立即返回 handle
t=0     AwaitEager(≤50ms) ────────────►  attempt 1: GitHub API … HTTP 502（EF005）
t=50ms  超时 → 返回 Pending(task_id)       退避 2s（Task.Delay + CancelSource.Token）
        （回合结束，AI 去干别的）           attempt 2 → 成功
        Completion 此刻才完成 ──────────►   IAgentWaker 唤醒（空闲才开新轮，且只一次）
```

### 6.2 ADR 0221「为什么不会卡前台」六条对照

| 现有保底 | 重试后是否变化 |
|---|---|
| `ToolTaskHost.Start` 用 `Task.Run` 启执行体、立即返回（`ToolTaskHost.cs:48-61`） | 不变 —— 重试循环必须写在 `RunWithRetryAsync` 里，不能写进 `Start` / `Launch` |
| 全后台准入，业务工具没有无界前台 `await` | 不变，业务工具仍走 `StartHostedExecution` |
| 短捕获窗口硬上限 50ms（`_allBackgroundEagerWait`，`QueryEngine.cs:66`、`QueryEngine.ToolExecution.cs:217-231`） | 不变；重试中 `Completion` 未完成 → 50ms 到点回 Pending，不多等一秒 |
| `tool_task_wait` 一次只泵一个窗口（默认 1s，`ToolTaskToolHandlers.cs:11, 91-101`） | 不变；重试期间只返回「仍在 Running（第 2/3 次重试）」，≤1s 返回 |
| `tool_task_output` 默认 `block=false`、控制面 2s 硬超时（`QueryEngine.cs:67`、`InvokeForegroundAsync` `QueryEngine.ToolExecution.cs:283-313`） | 不变；控制面工具（`tool_task_*`）是 `control` 执行位，**根本不进 `ToolTaskHost`**，天然不会被重试策略碰到 |
| 睡眠 / 挂起按活跃时钟计（ADR 0177） | 不变；退避是异步 `Task.Delay` 不占线程；重试总预算按活跃时长计（I4） |

### 6.3 必须守住的 6 条实现约束（越界才会卡前台）

1. 重试循环只在 `ToolTaskHost` 的后台任务里（`RunWithRetryAsync`），不在 `QueryEngine`、不在 `Start` 同步段、不在 `tool_task_*` 控制面。
2. `Completion` 只在真正终态完成（成功 / 确定性失败 / 重试用尽 / 取消）；绝不把「第 N 次失败」交回前台或提前唤醒。
3. 退避必须异步且可打断：`Task.Delay(delay, entry.CancelSource.Token)`；禁用 `Thread.Sleep` / `.Result` / `.Wait()`；`tool_task_cancel`、`CancelSession`、回合取消都立即生效。
4. 不把重试算进前台预算：前台只看 50ms 捕获窗口 / 控制面 2s 硬超时，重试预算只约束后台任务自己。
5. 终态先写者胜：退避中被取消后循环不得再调 `Complete` / `Fail` 改回状态（`TryCancel` 已先写 Cancelled）。
6. D5 的 `WaitKey` 守门只做启动前一次内存查询，不 IO、不阻塞。

### 6.4 验收用例（证明没卡前台）

- 单测：`ToolTaskHost.Start` 立即返回（既有用例）；瞬态失败后 `AwaitEagerBackgroundResultAsync` 仍 ≤50ms 返回 Pending；`tool_task_wait` 单泵 ≤1s 返回 Running；`TryCancel` 在退避窗口内立即结束且终态为 Cancelled；`Completion` 只在最终终态完成一次。
- 控制面 2s 硬超时回归测试照旧通过（`QueryEngine.ToolExecution.cs:295-303`）。
- 真机：MockServer 注入 502 后，主回合 50ms 内拿 Pending 并正常走闸门 6，不出现「这一轮卡了几分钟」。

---

## 7. 状态机评审

| 项 | 答案 |
|---|---|
| 是否新增状态机 | **否**。单次调用的相位仍由 `ToolCallLifecycle`（ADR 0220）唯一持有（`Declared → ForegroundWaiting / Offloaded → Completed / Failed / Cancelled / Abandoned`）；重试只是 `Offloaded` 内部的一个 attempt 循环，无跨调用存活，不上第二台 FSM |
| 新增运行态字段 | `Attempt`（已有，复用）、`LastRetryError`、`NextRetryAt`（快照只读投影，不参与迁移） |
| 非法边守护 | 终态后重试循环不得写状态（`Complete` / `Fail` 返回 false 即退出）；取消先写者胜（`TryCancel`） |
| 复用 | 看门狗 `TryRestart` 的 `Attempt+1` 与重试共用同一 `Attempt` 计数语义 |

---

## 8. 开关与参数

| 开关 / 参数 | 默认 | 位置 | 作用 |
|---|---|---|---|
| `JCC_TOOL_TRANSIENT_RETRY`（`JccFeatureFlags.ToolTransientRetry`） | `true` | `resources/config/feature_flags/flags.yaml` | 总开关；关掉退回现状（瞬态失败即终态） |
| `ToolTaskRetry.MaxAttempts` | `3` | `resources/config/feature_flags/params-tools.yaml` | 最大尝试次数（含首次） |
| `ToolTaskRetry.BaseDelayMs` | `2000` | 同上 | 首次退避 |
| `ToolTaskRetry.MaxDelayMs` | `30000` | 同上 | 退避上限 |
| `ToolTaskRetry.TotalBudgetMs` | `300000` | 同上 | 单任务重试总时限（活跃时长） |
| `tool_execution.yaml` 的 `retry` | `none`（github 三工具 `transient`） | `resources/tools/tool_execution.yaml` | 工具显式声明可重试 |

新增开关需补 XML 注释 + 启动诊断；参数需过 `Verify-FeatureFlagCatalog` / `Verify-EnvCatalog` / `Verify-ErrorCatalog`（新 `ToolErrorCode`）。

---

## 9. 替代方案

| 方案 | 放弃原因 |
|---|---|
| 只改提示词「失败了自己重试」 | 模型重试 = 新 LLM 轮 + 新 task_id；token 照样烧，且重试时机 / 预算不可控 |
| 只在每个工具内部加重试 | 20+ 个长跑工具各写一套；口径不一致（谁算瞬态）；无统一观测 / 文案；新工具必漏 |
| 托管层对所有失败自动重试 | 写入 / 未知副作用会双写；超时 / 404 被吞，主代理失去语义决策权（违反 0172 / 0225） |
| 把重试塞进 `tool_task_wait` 的前台循环 | 会让控制面工具阻塞（违背 0221 §4 / 0227 D4 控制面硬超时），直接把「不卡前台」打回原形 |
| 同 `WaitKey` 已有任务时自动融合任务 | ADR 0198 已否决：环境 / 用途不同、输出各自独立、融合会丢句柄；只挡「重复新建」 |
| 等看门狗 Escalated 才恢复 | 要等 1 小时，且瞬态失败早已终态、唤醒 LLM 了；wait 工具还被名称启发判成 `NonRetryable` |

---

## 10. 分期实施与验收

| 阶段 | 内容 | 修改面 | 验收 |
|---|---|---|---|
| **P0** 结构化瞬态 | `EF005` / `EF006` + `ToolErrorCodes.IsTransient`；gh `FailFromResponse` helper；poller 5xx / 限流归类；`PrWait` 前置补瞬态 helper | `ToolErrorCode.cs`、`ToolErrorCodes`、`GitHubToolHandlers*.cs`、`GitHubRunPoller.cs` | 分类映射表单测（0/408/429/500/502/503/504 瞬态；401/403/404/422 终态）；现有 RunWait / PrWait 测试全绿 |
| **P1** 托管层 | `IToolTaskRetryPolicy` + `ToolTaskRetryPolicy` 零件；`ToolTaskHost` attempt 循环；快照字段；开关 / 参数 / YAML 装配 | `ToolTaskHost.cs`、`IToolTaskHost.cs`、`resources/composition/services/*.yaml`、`flags.yaml`、`params-tools.yaml` | 单测：瞬态→Running→成功（completion 一次、只唤醒一次）；确定性失败即终态；耗尽文案含「已重试 N 次」；取消打断退避；未声明 retry 不重试；`Start` 仍立即返回 |
| **P2** gh 接入 | `tool_execution.yaml` 增 `retry` 字段（解析 + `Verify-ToolExecutionPolicy.py`）；github 三工具声明 `retry: transient` | `tool_execution.yaml`、`ToolExecutionPolicy`、门禁 | FakeClient 注入 502 / 断流 → 任务 Running、attempt 递增、恢复后完成；404 不重试；Timeout 不重试 |
| **P3** 观测 + AI 可见面 L2–L5 | `BackgroundEventMetrics` 三计数；`tool_task_list` / `shell_background_list`；`Running` / 完成 / 耗尽文案；`<background-status>` 重试行；`tools.yml` / `round_gate.yml` | 见 §5.4 | 文案单测；`jcc prompt --section tools` 含规则；真机 MockServer 502 看 Running 文本 |
| **P4** 工程守门 + 门禁 L1/L6/L7 | 五通道 `重试：` 标注；同 `WaitKey` 重复发起保护；`BaseToolRegistryTests` 同款断言；Verify 脚本 | `ToolExecutionClassText`、`QueryEngine.StartHostedExecution`、测试 / 门禁 | 单测：重复发起返回既有句柄且不新建；每个可重试工具描述含 `重试：`；`-h` / `/tools` 可见 |
| **P5** 真机验收 + 文档 | 文档落 ADR + TASK，真机验收原样贴输出 | `docs/` | MockServer 注入 502 → 真机只唤醒一次；`JCC_DEBUGLOG=1` 打 `[TOOL-RETRY]`；五处 AI 可见面（`prompt --section tools` / `-h` / `/tools` / `tool_task_wait` 文本 / 完成回灌 XML）逐项确认 |

**四列验收表模板（实施时落 `docs/implemented/task/TASK323-*.md`，先写文档再写代码）**：

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| （实施时填写） | | ⬜ | ⬜ |

**文档落点**：

- 本设计评审通过后，把 I1–I3 / I6 这类长期约束升为 ADR（`architecture` 主题，下一个可用编号 **0231**；先放 `docs/proposed/adr/architecture/`，接受后转 `implemented`）。
- 实施清单与四列验收表落 `docs/implemented/task/TASK323-*.md`（当前最大为 TASK320）。
- 实施时跑门禁：`Verify-ToolExecutionPolicy.py`、`Verify-PromptYamlConsistency.py`、`Verify-ErrorCatalog.py`、`Verify-FeatureFlagCatalog.py`、`Verify-LineEndings.py`、`Build-AllDomains.ps1`（跨域契约变更）。

---

## 11. 待拍板

1. 四个默认值：`MaxAttempts=3` / `BaseDelay=2s` / `MaxDelay=30s` / `TotalBudget=5min`。
2. `retry` 字段放 `tool_execution.yaml`（组 / 工具级）还是独立 `resources/tools/tool_retry.yaml`（避免对既有执行位表做字段膨胀）——推荐前者，与执行位同源便于同一份 YAML 驱动五条可见面通道。
3. L1 文案里「最多 N 次」的 N 从参数动态渲染（推荐，避免文案与参数漂移）还是写死。
4. 同 `WaitKey` 重复发起保护的返回形态：返回既有 Pending 句柄（推荐）vs 只返回提示文本。
5. `retry: transient` 是否同步扩到 github 之外的只读长跑工具（建议本设计只接 github 三工具，其他后续按声明逐个评估）。

---

## 12. 现状可复现记录

- 基线：`738379d2f`（PR #1118 合并），分支 `w2`，工作树干净；DSG 当前最大编号 063（两个同号文件），ADR 最大 0230，TASK 最大 320。
- 本轮只做设计与证据梳理：**未修改任何代码、资源或测试，未执行编译 / 单元测试 / 真机探针**。
- 本文行号均为 2026-12-20 工作树快照：`QueryEngine.ToolExecution.cs`、`QueryEngine.cs`、`ToolTaskHost.cs`、`IToolTaskHost.cs`、`ToolTaskToolHandlers.cs`、`GitHubRunPoller.cs`、`GitHubToolHandlers.{RunWait,PrWait,RunOther,RunView.Resolve,}.cs`、`ToolTaskRecoveryAdvisor.cs`、`ToolExecutionClassText.cs`、`ToolErrorCode.cs`、`ToolResult.cs`、`BackgroundEventTexts.cs`、`BackgroundEventMetrics.cs`、`tools.yml`、`tool_execution.yaml`、`WaitTarget.cs`、`BaseToolRegistryTests.cs`。

---

## 13. v2 补充 A：工具调用协议 v1 与装饰层（LLM 可控范围 / 失败台账）

> 用户追问（2026-12-20）：「LLM 想控制不重试呢？或者记录之前失败次数、建议重试保证稳定」「每个工具都可能自说自话，应该制定一个工具协议？或者做装饰层，或者都做」「从 AI 角度思考：调用工具整个流程做一个行为图，有出有入」。

### 13.1 从 AI 视角的一次工具调用行为图（入 → 出）

```mermaid
sequenceDiagram
    autonumber
    participant AI as LLM
    participant P as 协议装饰层（QueryEngine + ToolCallProtocol）
    participant H as ToolTaskHost（托管层）
    participant T as 工具本体（gh_run_wait…）
    AI->>P: tool_call(name, args + 可选 _retry / _retry_max_attempts)
    P->>P: Parse：校验并剥离控制键（绝不传给工具）；查失败台账 GetAdvice
    alt 控制键非法
        P-->>AI: Error(SV002/SV003/SV004) + 可用键与取值范围（不执行工具）
    else 合法
        P->>H: Start(ToolTaskStartOptions{ RetryOverride })
        H->>T: 第 1 次尝试（参数已剥离控制键）
        alt 成功或确定性失败
            T-->>H: ToolResult
            H-->>AI: Completed / Error（前台窗口内直接返回；否则 Pending→回灌 XML）
        else 瞬态失败 EF005/EF006 且声明 retry: transient 且未被 _retry=none 关闭
            H->>H: 记录台账；attempt+1；指数退避（心跳刷新、可取消；Completion 不完成）
            H-->>AI: （仅首次启动时）Pending：attempt=N/max、上次瞬态失败、建议、等待方式
            H->>T: 第 k 次尝试 …
            alt 恢复
                H-->>AI: 完成回灌 XML attempts=k retried=true（正文：已自动重试 k-1 次后得到）
            else 耗尽（次数或预算）
                H-->>AI: Failed：已尝试 N 次（自动重试 N-1 次）仍失败 + 台账建议（可 _retry_max_attempts 或 _retry=none）
            end
        end
    end
```

**参数（入）总表**（AI 可设置的全部旋钮）：

| 参数 | 归属 | 取值 / 默认 | 语义 | 谁消费 |
|---|---|---|---|---|
| 工具自身参数 | 各工具 schema | 见 `-h` | 原样剥离控制键后传给工具 | 工具本体 |
| `_retry` | 协议控制键 | `"auto"`（默认）\| `"none"` | `none` = 本次调用禁止托管自动重试（瞬态失败直接终态交回 AI） | `ToolTaskRetryPolicy` |
| `_retry_max_attempts` | 协议控制键 | `1..10`（默认取 `ToolTaskRetry.MaxAttempts=3`） | 本次调用的尝试次数上限（含首次，1 等价不重试）；只对声明 `retry: transient` 的工具生效 | `ToolTaskRetryPolicy` |

**输出总表**（AI 在不同阶段能拿到什么）：

| 阶段 | 载体 | 关键字段 / 文本 | AI 应做什么 |
|---|---|---|---|
| 前台完成 | `ToolResult` | `State=Completed/Failed`、`error_code`（瞬态为 `EF005/EF006`） | 按结果决策 |
| 托管中（首次返回） | `ToolResult` | `State=Pending`、`BackgroundTaskId`、`attempt=N/max`、上次瞬态失败、台账建议、`tool_task_wait/cancel` 用法 | 不要重发；可等回灌或用 `tool_task_wait` 有界泵送 |
| 运行中查询 | `tool_task_list` / `tool_task_wait` / `<background-status>` | `attempt=N/max`、`last_retry_error`、`next_retry=HH:mm:ss`、「重试中第 N 次」 | 知道在重试而非卡死 |
| 终态回灌 | `<tool_task_completed task_id attempts="N" retried="true">` | 结果正文 + 「已自动重试 N-1 次后得到」 | 直接消费结论 |
| 重试耗尽 | `ToolResult(IsError)` | 「工具 'X' 已尝试 N 次（自动重试 N-1 次）仍失败：… 不要原样重发 + 台账建议」+ 原错误 JSON、`error_code` | 换只读工具确认状态，或按建议调 `_retry_max_attempts` / `_retry=none` |

### 13.2 决策 P6 — 统一输入协议 + 装饰层（都做）

- **协议（数据契约）**：`ToolCallProtocol`（`modules/abstractions/hands/tools/interfaces/ToolCallProtocol.cs`）是唯一解析点：
  - 任何以 `_` 开头的参数都是**控制键**，由装饰层剥离，绝不进入工具参数；
  - 未知控制键 → `SV003`（`SchemaValidationUnknownField`），消息列出可用键；
  - `_retry` 非 `none|auto` → `SV004`；`_retry_max_attempts` 非整数或越界 `1..ToolTaskRetry.MaxOverrideAttempts` → `SV002`；
  - 失败时**不执行工具**（在 QueryEngine 入口直接返回协议错误）。
- **装饰层（执行点）**：`QueryEngine.ExecuteByExecutionClassAsync` 是唯一入口（前台、bounded、backend、allBackground 全部经过）：
  1. 解析协议并替换为剥离后的干净参数（权限预检、WaitTarget、工具本体都只看到干净参数）；
  2. 托管路径把 `ToolRetryOverride(Disabled, MaxAttempts)` 放进 `ToolTaskStartOptions.RetryOverride`（可选位置参数，旧调用零改动）；
  3. `ToolTaskRetryPolicy`：`EffectiveMaxAttempts(options)` 与 `ShouldRetry(options,result)` 优先看 override；`_retry=none` → 永不重试；`_retry_max_attempts=N` → 上限取 `clamp(N,1,MaxOverrideAttempts)`；
  4. 结果文本附加台账建议（见 13.3），并在快照 / `tool_task_list` 暴露 `attempt=N/max`。
- **为何协议与装饰层都做**：协议是 AI 可读、可校验、可被门禁断言的稳定契约（替代每个工具自说自话）；装饰层把契约集中在一处执行，避免 20+ 工具各自解析。

### 13.3 决策 P7 — 失败台账与「建议重试保证稳定」

- `IToolRetryLedger` / `ToolRetryLedger`（进程内、有界；YAML 装配 `service/IToolRetryLedger`；`ToolTaskHost` 可选构造注入）：
  - key = 任务 `WaitKey`，无 WaitKey 时退回 `tool:<name>`；
  - 记录 `RecordTransientFailure(key, tool, errorCode)`（每次瞬态失败）、`RecordRetryExhausted(key, tool, attempts, lastError)`（耗尽）、`RecordSuccess(key, tool)`（成功清账）；
  - 窗口 `ToolTaskRetry.LedgerWindowMs`（默认 600000）、上限 `ToolTaskRetry.LedgerMaxEntries`（默认 256）。
- `GetAdvice(key, tool)` 产出面向 AI 的一句话：
  - 有耗尽史：`该目标此前已因瞬态失败耗尽重试 N 次（最近：已尝试 K 次，错误：…）。本次默认仍会自动重试；如需更稳可用 _retry_max_attempts=5（1~10）提高本次上限，或 _retry="none" 只试一次。`
  - 仅有瞬态失败史：`该目标最近发生 K 次瞬态失败（最近：…），托管层会继续自动重试。`
- 消费点：耗尽的终态错误文本（`ToolTaskHost`）、托管 Pending 文本（`QueryEngine.BuildPendingResult` 可选 advice 行）；成功清账避免误导。

### 13.4 协议可见面（纵深防御 L1/L2 同步）

- `ToolExecutionClassText.RetryLabel` 保持简版；`DescriptionSuffix` 对 `retry: transient` 工具追加一行：
  `可控：_retry="none" 关闭本次自动重试；_retry_max_attempts=1~10 调整本次尝试上限（协议控制键，不会传给工具）`
- `-h`（`CliNodeRunner`）在 `重试:` 后追加 `控制参数:` 行；
- `tools.yml` 执行位图例补协议控制键一段（`〔重试〕` 工具可用 `_retry` / `_retry_max_attempts`，控制键自动剥离）。

---

## 14. v2 补充 B：CI 失败日志自动并行落盘（P8）

> 用户追问：「CI-job 也是，遇到 CI 错误时候默认帮 AI 下载好日志（并行下载），提示它读取就好了，这是人性化考虑」。

- **触发点**（全部复用现有失败判定，不改轮询语义）：`gh_run_wait`（completed 且失败、fail-fast 发现失败 job）、`gh_run_watch`（conclusion=failure）、`gh_pr_wait`（有失败 checks）。
- **动作**：`CiFailureLogExporter`（`modules/tools/gh/log_fetcher/`，经 `IFileSystem` 落盘）：
  1. 取失败 job 列表（优先复用刚拿到的失败 job；缺名字时用 `TryGetOrFetchJobsAsync` 映射 jobId→name），最多 `GhCiFailureLogs.MaxJobs` 个；
  2. 并行拉取每个 job 日志（`GetOrFetchJobLogsAsync` 命中 LSM 缓存不重复下载；`Parallel.ForEachAsync` 按 `GhCiFailureLogs.MaxConcurrency` 限并发，不使用锁原语以守 JCC4008 门禁）；
  3. 落盘到 `<workingDir 或 cwd>/.jcc/ci-logs/run-<runId>/<jobId>-<安全job名>.log`，单文件封顶 `GhCiFailureLogs.MaxBytesPerJob`（超出写截断标记并注明）；
  4. 在工具结果文本追加固定段：
     ```
     📁 失败日志已并行落盘（N 个 job，耗时 X.Xs）：
     - [job 456] build：<绝对路径>（1.2MB，8421 行）
     - [job 457] lint：<绝对路径>（...）
     👉 直接用 FileRead 读取上述文件定位失败原因；日志已完整下载，无需再执行 gh run view --log。
     ```
  5. 任一 job 拉取失败只在清单里标 `（拉取失败：…）`，**不把等待成功结果翻成错误**。
- **开关 / 参数**：`JCC_GH_CI_FAILURE_LOGS`（`GhCiFailureLogs`，默认 true）、`GhCiFailureLogs.MaxJobs=6`、`GhCiFailureLogs.MaxConcurrency=4`、`GhCiFailureLogs.MaxBytesPerJob=5242880`。
- **与既有 200 行内联摘录的关系**：保留内联摘录（旧测试与快速定位需要），落盘段追加在其后；落盘失败不影响内联摘录。

---

## 15. v2 分期（接 P5 之后）

| 阶段 | 内容 | 验收 |
|---|---|---|
| **P6** 工具协议 + 每次调用可控重试 | `ToolCallProtocol` 解析/校验/剥离；`ToolTaskStartOptions.RetryOverride`；`ToolTaskRetryPolicy.EffectiveMaxAttempts`；QueryEngine 入口接线；L1/L2 控制键文案 | 单测：`_retry=none` 瞬态不重试直接终态；`_retry_max_attempts=5` 重试到第 5 次；越界/未知键返回 SV002/SV003/SV004 且不执行工具；控制键不出现在传给工具的 arguments；描述/`-h`/`tools.yml` 可见 |
| **P7** 失败台账 + 建议 + `attempt=N/max` | `IToolRetryLedger` / `ToolRetryLedger`；耗尽/Pending 文案建议；快照 `RetryMaxAttempts` 与列表 `attempt=N/max` | 单测：先耗尽再发起 Pending 带建议；成功清账；`_retry=none` 时 `max=1` |
| **P8** CI 失败日志并行落盘 | `CiFailureLogExporter` + RunWait/FailFast/RunWatch/PrWait 接线；开关与参数；`IFileSystem` 写入；测试用 InMemoryFileSystem 断言文件与文案 | 单测：失败 run 落盘 N 个文件且文本列出路径与「FileRead」提示；成功 run 不落盘；单 job 失败只标注不翻错；并发/上限参数生效 |
| **P9** 真机验收（无 API KEY → MockServer + 本地 mock LLM）+ 文档 + PR | Mock OpenAI/Anthropic 服务返回脚本化 tool_call；Mock GitHub HTTP 返回 502→200；真机 `jcc.exe` 走 `_retry` 控制键、Pending→Running→Completion 回灌一次；`JCC_DEBUGLOG=1` `[TOOL-RETRY]`；`jcc prompt --section tools` / `-h` / `/tools` 逐项确认；ADR 0231 / TASK323 回写 | 原样贴命令输出；所有受影响测试组全绿；`Build-AllDomains.ps1` 239 项目通过 |