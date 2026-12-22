# 0217. ReAct 循环显式状态机与感知状态（Perceiving）+ 纵深防御

> 根因：QueryEngine.ExecuteCoreLoopAsync 是命令式 while 循环 + 中间件钩子 + 局部 RoundGateSession（只管收尾裁决）。
> 触发条件：涉及「ReAct 循环显式状态机与感知状态（Perceiving）+ 纵深防御」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-16 实现；真机验证状态机与感知会话创建，钩子失败/后台句柄注入分支由单测覆盖）
- 日期：2026-12-16
- 编号说明：TASK292 的 ADR 0216（security_concurrency）先合并，本 ADR 重编号为 0217，避免新增跨目录重号
- 决策者：用户（要求加入“感知”状态表示后台/远程/钩子等，且不得造成超时、不得死后台，需生命周期追踪/间隔提示/必然提示等纵深防御）
- 关联：[ADR 0164](0164-round-gate-state-machine.md)（收尾闸门）、[ADR 0165](0165-everything-is-background-query-identity.md)（万物皆后台）、[ADR 0172](0172-execution-ownership-background.md)（执行权归后台）、[ADR 0177](0177-sleep-resume-active-runtime.md)（活跃时长）、[ADR 0198](0198-background-status-digest-and-await-gate-validation.md)（后台投影与闸门 6）、[TASK291](../task/TASK291-Query循环感知状态与纵深防御.md)

## 0. 行为流程图（用户遇到什么 → 触发哪个施工点）

```mermaid
flowchart TD
    U["用户发消息 / 宿主提交查询"] --> Q["QueryEngine.QueryAsync"]
    Q --> S["状态机 BeginQuery → Perceiving"]
    S --> P{"感知源并行收集<br/>后台 / 远程 / 钩子 / 系统"}
    P -->|"有变化 / 到间隔 / 必达"| INJ["注入 &lt;perception&gt;（临时投影，不落库）"]
    P -->|"无变化"| SKIP["零注入"]
    P -->|"源超时/异常"| DEG["Unknown 降级 + 一行降级提示"]
    INJ --> R["Reasoning：LLM 调用（可重试自环）"]
    SKIP --> R
    DEG --> R
    R -->|"有工具调用"| A["Acting：工具执行（有副作用，不可回退）"]
    A --> O["Observing：结果写回 + 循环检测"]
    O --> S
    R -->|"无工具调用"| F["Finalizing：轮次闸门 + Stop hook + 必达复查"]
    F -->|"闸门/Stop hook/必达事件拦截"| R
    F -->|"完成"| DONE["Completed（唯一交付出口）"]
    R -->|"重试耗尽 / 最大迭代"| FAIL["Failed"]
    Q -->|"用户/宿主取消"| CANCEL["Cancelled"]
    BG["后台进程已退出但登记仍在"] --> P
    HK["钩子执行失败/取消"] --> P
    SL["系统睡眠/挂起恢复"] --> P
    RC["待确认的远程/交互票据"] --> P
```

**施工点触发条件**：

| 施工点 | 何时触发 | 落点 |
|---|---|---|
| 状态机创建 + `BeginQuery` | 每次 `QueryAsync` | `QueryEngine.ExecuteCoreLoopAsync` |
| `Perceiving` 收集 | 每次迭代前（OnIterationStart/钩子之后） | `InjectPerceptionAsync` |
| 必达事件回灌 | `Finalizing` 时仍有 `MustDeliver` 未消费 | `ShouldBlockStopForMustDeliver` |
| 间隔提示 | 句柄首次出现 / 越过 30s 活跃 / 每 120s 活跃 | `PerceptionNoticeLedger` |
| 死进程对账 | 每次感知收集（5s 活跃宽限） | `SessionToolMap.ReapDeadProcesses` |
| 钩子失败必达 | `HookResponseEvent` 非成功 | `HookPerceptionSource` |
| 睡眠恢复必达 | `ActiveRuntimeClock.SuspendedDetected` | `SystemPerceptionSource` |
| 远程待确认提醒 | 待确认票据非空 | `PendingConfirmationPerceptionSource` |
| 感知关闭回退 | `JCC_PERCEPTION=0` | `JccFeatureFlags.PerceptionEnabled` |

### 开关配置（全部）

| 开关/参数 | 默认 | 作用 |
|---|---|---|
| `JCC_PERCEPTION` | `true` | 感知状态总开关；关闭后回到“轮首后台摘要 + 现有通知队列”旧行为 |
| `JCC_PARAM_PERCEPTION_SESSION_SOURCE_TIMEOUT_MS` | `300` | 单源超时（long/毫秒） |
| `JCC_PARAM_PERCEPTION_SESSION_TOTAL_BUDGET_MS` | `800` | 单次感知总预算（long/毫秒） |
| `JCC_PARAM_PERCEPTION_SESSION_RE_NOTIFY_ACTIVE_MS` | `120000` | 运行中句柄重复提示间隔（活跃毫秒） |
| `JCC_PARAM_PERCEPTION_SESSION_WARNING_ACTIVE_MS` | `30000` | 首次告警阈值（活跃毫秒） |
| `JCC_PARAM_PERCEPTION_SESSION_MAX_HANDLES` | `6` | 单次最多列出的运行中句柄数 |
| `JCC_PARAM_PERCEPTION_SESSION_MAX_EVENT_CHARS` | `240` | 单条事件文本上限（字符） |
| `JCC_PARAM_PERCEPTION_SESSION_MAX_MUST_DELIVER_ROUNDS` | `2` | 必达事件收尾前回灌上限 |
| `JCC_PARAM_PERCEPTION_SESSION_DEAD_REAP_GRACE_MS` | `5000` | 死进程对账活跃宽限（毫秒） |

## 1. 背景

`QueryEngine.ExecuteCoreLoopAsync` 是命令式 `while` 循环 + 中间件钩子 + 局部 `RoundGateSession`（只管收尾裁决）：

- 状态不可观察：控制流靠局部变量 `retryCount / roundGateSession / stopHookReplies / loopWarningCount` 隐式表达；
- 感知碎片化：后台摘要在 `QueryLoopMiddleware` 轮首与 `SessionController` 步首各注入一次，钩子失败、睡眠恢复、待确认票据散落在各自通道；
- 长时间循环中后台变化不可见；关键事件可能被收尾吞掉；死进程可能留在登记表里。

用户要求把“感知”作为 ReAct 循环的一个显式状态，并给出“不超时、不死后台、生命周期追踪、间隔提示、必然提示”的纵深防御。

## 2. 状态图（含起点/终点）

```mermaid
stateDiagram-v2
    [*] --> Perceiving: BeginQuery
    Perceiving --> Reasoning: PerceptionCompleted（含降级）
    Perceiving --> Failed: Fail
    Perceiving --> Cancelled: Cancel
    Reasoning --> Acting: ResponseWithToolCalls
    Reasoning --> Finalizing: ResponseWithoutToolCalls
    Reasoning --> Reasoning: Retry
    Reasoning --> Perceiving: NextIteration（文本纠正后继续）
    Reasoning --> Failed: Fail
    Reasoning --> Cancelled: Cancel
    Acting --> Observing: ToolsCompleted
    Acting --> Failed: Fail
    Acting --> Cancelled: Cancel
    Observing --> Perceiving: ObservationCompleted
    Observing --> Failed: Fail
    Observing --> Cancelled: Cancel
    Finalizing --> Perceiving: StopBlocked（回灌后下一轮感知）
    Finalizing --> Completed: Complete
    Finalizing --> Failed: Fail
    Finalizing --> Cancelled: Cancel
    Completed --> [*]
    Failed --> [*]
    Cancelled --> [*]
```

## 3. 决策

1. **轻量状态机化**：新增 `QueryLoopPhase` / `QueryLoopOperation` / `QueryLoopStateMachine`，语义操作表是唯一真相源；所有迁移经 `Transit`，非法迁移抛错，`Diag` 打出 `[LOOP-STATE]`。不引入 ADR 0040 的通用 FSM 框架（单一消费者、无跨实例复用，避免过度设计）。
2. **感知是“有界只读投影”，不是等待态**：
   - `IPerceptionSource` 插件式：后台（复用 `IBackgroundStatusDigest`）、钩子（`IHookFailureSink` 只上报失败/取消）、系统（睡眠恢复）、远程交互（待确认票据）；
   - 各源并行收集，单源 300ms、总预算 800ms；超时/异常降级为 `Unknown`，绝不阻塞主循环；
   - 禁止在感知源内 await 后台任务完成；显式等待只走 `round_gate=6` + 句柄校验（ADR 0198）。
3. **生命周期追踪**：`PerceptionHandle` 统一投影（HandleId/Kind/Subject/ActiveElapsed/StartedAt/同目标路数），数据仍由各 registry 持有；感知层不建第二份真相源。`SessionToolMap.ReapDeadProcesses` 返回被摘除条目，`BackgroundPerceptionSource` 生成 `background-lost:*` 必达事件。
4. **间隔提示**：`PerceptionNoticeLedger` 记录每个句柄的 `LastActive`/`LastRenderedAt`/`Warned`；首次出现、越过 30s 活跃、每 120s 活跃各提示一次；无变化不注入。
5. **必然提示**：`MustDeliver` 事件进入 `PerceptionSession` 待送达队列；每次 `Perceiving` 消费；`Finalizing` 前再收集一次，未消费则回灌并继续 `Reasoning`（最多 2 轮）；后台任务完成/失败/取消仍复用 `IAgentNotificationQueue` 的 `Fact` 语义与 `HasPendingIterationInput` 收尾拦截。
6. **零内容零注入 + 不落库**：`<perception>` 只在有内容时注入；`ChatMessagePersister.PersistDeltaAsync` 与 `SessionController.PersistTurnDeltaAsync` 统一跳过 `<background-status>` / `<perception>`，避免过期快照累积。
7. **开关优先**：`JCC_PERCEPTION` 默认启用；关闭后感知源不解析、不注入，旧路径保持原样。

## 4. 七项评审表

| 项 | 答案 |
|---|---|
| 起点 | 每次 `QueryAsync` 由 `QueryEngine.ExecuteCoreLoopAsync` 创建实例，`BeginQuery` 进入 `Perceiving`；每轮 `Observing → Perceiving` |
| 终点 | `Completed` / `Failed` / `Cancelled`；实例随查询丢弃，下次查询新建（不复活） |
| 回退上一步 | `Finalizing → Perceiving`（`StopBlocked`）与 `Reasoning → Perceiving`（`NextIteration`）是真实回边：保留完整对话历史、无副作用；`Acting` 不可回退（工具副作用已发生） |
| 回退第一步 | 不适用：每次查询重建实例，无跨轮持久状态；`/clear` 属会话层外部操作，不是图内边 |
| 中断 | 所有非终态可 `Cancelled`；`Acting` 中断时未完成工具补写 `(aborted)`，不撤销已完成副作用；原因入诊断日志与事件流 |
| 恢复 | 本轮内无断点续跑（`Retry` 只重跑当前 LLM 调用）；跨轮靠新查询 / `IAgentWaker`，不持久化循环实例 |
| 触发入口 | 唯一：`QueryEngine.ExecuteCoreLoopAsync`；每次迭代由循环体触发 `BeginQuery/PerceptionCompleted/...` |

## 5. 纵深防御

| 风险 | 防护 | 落点 |
|---|---|---|
| 感知拖死循环 | 单源 300ms + 总预算 800ms + 并行 + 超时取消 + Unknown 降级 | `PerceptionSession.CollectAsync` |
| 感知变隐式等待 | 只读快照契约；禁止 await 后台完成；显式等待只走闸门 6 句柄校验 | `IPerceptionSource` / ADR 0198 |
| 死后台 | 死进程对账（5s 活跃宽限）→ `background-lost:*` 必达 | `SessionToolMap.ReapDeadProcesses` + `BackgroundPerceptionSource` |
| 长任务遗忘 | 首次 + 30s 告警 + 120s 活跃间隔；无变化零注入 | `PerceptionNoticeLedger` |
| 关键事件丢失 | `MustDeliver` 队列 + `Finalizing` 复查 + 最多 2 轮回灌 | `PerceptionSession` + `ShouldBlockStopForMustDeliver` |
| 钩子失败静默 | `HookFailureSink` 只汇聚失败/取消，转必达 | `HookPerceptionSource` |
| 睡眠误判超时 | `SuspendedDetected` 转必达 + 活跃时钟口径（ADR 0177） | `SystemPerceptionSource` |
| 循环无限 | 最大工具调用上限 + 轮次闸门熔断 + `CancellationToken` | 既有机制 |

## 6. 考虑过的替代方案

| 方案 | 放弃原因 |
|---|---|
| 只加一个 `PerceptionCoordinator` 中间件，不改循环 | 状态不可观察；感知失败/必达事件没有明确出口，后续再加状态机要返工 |
| 用 ADR 0040 通用 FSM 重构整个循环 | 单一消费者、无跨实例复用；转换表/守卫/动作样板会增加理解难度 |
| 每轮全量注入后台摘要 | token 线性增长、污染缓存；改为变化/间隔/必达分级 |
| 感知源自己 await 后台任务 | 会把感知变成隐式等待，直接违背“不超时/不死后台” |
| 新建独立 MustDeliver 队列替代通知队列 | 现有 `IAgentNotificationQueue` 已有 Fact/断言压实与收尾拦截，重复造会双写 |

## 7. 后果

- 正面：循环阶段可观察、迁移可校验；感知失败不拖慢主路径；后台变化按间隔出现；关键事件不会静默丢失；死进程有对账。
- 代价：每轮多一次有界收集（默认 ≤300ms/源，全部并行）；新增 8 个参数与 1 个开关；`<perception>` 需要持久化过滤（已统一）。
- 边界：`PerceptionSession` 只覆盖单次查询；跨查询的长任务生命周期仍由 `SessionToolMap` / 后台注册表持有；远程任务当前以 `PendingConfirmationPerceptionSource` 覆盖待确认票据，运行中远程任务注册表为后续扩展点。
- 观测：`[LOOP-STATE]`、`[PERCEPTION]`、`[TRANSIENT-PROJECTION]` 诊断日志；`/doctor` 可看参数。

## 8. 验收

- 单测：状态机合法/非法迁移、感知空源、超时降级、间隔不重复、必达去重；`Brain.Other.Tests` 全部通过。
- 真机：`jcc.exe` 跑真实查询，检查 `[LOOP-STATE]`/`[PERCEPTION]` 输出、`<perception>` 不落库；详见 [TASK291](../task/TASK291-Query循环感知状态与纵深防御.md) 四列验收表。
