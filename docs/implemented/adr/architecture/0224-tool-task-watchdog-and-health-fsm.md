# 0224. 后台任务健康看门狗与健康状态机

> 根因：入口是 Running，出口是 Escalated 后的 AI/用户处置；工具本身终态仍由 ToolCallLifecycle 负责，两套状态不混。
> 触发条件：涉及「后台任务健康看门狗与健康状态机」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-18 实现，TASK308）
- 日期：2026-12-18
- 上游：[ADR 0220](../../component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)、[ADR 0221](0221-all-background-admission-and-bounded-wait-hook.md)、[ADR 0223](0223-long-task-hourly-self-check-pump.md)
- 影响面：`ToolTaskHealthStateMachine`、`ToolTaskWatchdogSource`、`QueryEngine.CreatePerceptionSession`、感知参数与开关

## 1. 行为流程图

```mermaid
flowchart TD
    A["后台任务 Running"] --> B{"活跃时长 >= 怀疑阈值 ?"}
    B -->|否| Z["本轮无提示"]
    B -->|是| C["进入 Suspect/Diagnosing"]
    C --> D["注入证据：task_id / 工具 / elapsed / suspended"]
    D --> E{"活跃时长 >= 升级阈值 ?"}
    E -->|否| F["建议 tool_task_wait/output 看进度"]
    E -->|是| G["进入 Escalated：建议检查进程/锁/邮箱/网络"]
    G --> H["AI 决策：继续等 / tool_task_cancel / 换工具 / 请用户处理"]
```

入口是 `Running`，出口是 `Escalated` 后的 AI/用户处置；工具本身终态仍由 `ToolCallLifecycle` 负责，两套状态不混。

## 2. 健康状态机

```mermaid
stateDiagram-v2
    [*] --> Running
    Running --> Suspect: 超过怀疑阈值
    Suspect --> Diagnosing: 收集证据
    Diagnosing --> Escalated: 超过升级阈值
    Running --> [*]: 工具终态
    Suspect --> [*]: 工具终态
    Diagnosing --> [*]: 工具终态
    Escalated --> [*]: 工具终态或 AI 处置
```

## 3. 证据与处置

| 怀疑方向 | 证据 | 处置 |
|---|---|---|
| 正常长跑 | elapsed 推进、状态 Running | 继续等待 |
| 系统睡眠 | Elapsed 与 Suspended 分离 | 恢复后继续，不判超时 |
| 进程死/卡住 | 进程状态、CPU/内存、无心跳 | 杀死进程树，幂等再重试 |
| 死锁 | 锁等待图、长期零进展 | 取消等待，必要时重启 |
| 通信阻塞 | 连接状态、超时、重连计数 | 重连/换端点/降级 |
| 邮箱阻塞 | 队列深度、消费者心跳 | 重新唤醒消费者 |
| 写入半途 | 临时文件/目标文件/校验 | 丢弃临时文件，目标保持原样；不盲重试 |

**本实现只做看门狗提示和证据框架；不自动杀任务。** 写入类是否安全重试必须由工具幂等/原子提交能力决定。

> 2026-12-19 修订（[ADR 0225](0225-tool-task-watchdog-evidence-probes-recovery-and-escalation-ticket.md)）：证据补充锁等待/网络重连探针与邮箱深度；只读幂等类在升级态且尝试未满时允许看门狗受限自动取消并重启一次（`JCC_WATCHDOG_AUTO_RECOVERY`）；写入/未知/外部组仍只提示不自动执行；升级事件配票据状态机走异步邮箱。

## 4. 链式设计

看门狗由具名零件组成：

- `ToolTaskHealthStateMachine`：只负责合法迁移；
- `ToolTaskWatchdogPolicyChain`：按 `Escalate → Suspect → Healthy` 顺序组装具名策略，返回首个非 Healthy 决策；
- `ToolTaskWatchdogSource`：采集快照、按决策推进健康态、产生证据事件；
- `ProcessPolicy / MailboxPolicy / RecoveryPolicy` 作为后续扩展点，不把判断堆进巨型 if。

> 2026-12-19 补充：阈值判定口径是**活跃运行时时钟** `snapshot.Elapsed`（由 `EngineSessionFactory` 启动 `SessionToolMapMonitoringHostedService` 持续推进），不使用墙钟 `LastProgressAt`，避免 shell 每秒进度心跳把停滞时长清零；升级态使用独立事件键 `watchdog-escalated:{taskId}`，避免被 Suspect 记账去重压制。

## 5. 开关

| 开关 / 参数 | 默认 | 作用 |
|---|---|---|
| `JCC_TOOL_WATCHDOG` | `true` | 看门狗总开关 |
| `PerceptionSession.WatchdogSuspectMs` | `300000` | 进入 Suspect/Diagnosing 的活跃阈值 |
| `PerceptionSession.WatchdogEscalateMs` | `3600000` | 进入 Escalated 的活跃阈值 |
| `JCC_PERCEPTION` | `true` | 感知总开关 |

## 6. 验收

- `ToolTaskHealthStateMachineTests`：合法迁移、非法迁移落空。
- `ToolTaskWatchdogSourceTests`：未超阈值无事件；Suspect 带 task_id/等待建议；Escalated 带进程/锁/邮箱/网络检查建议；终态无事件；shell 进度心跳不重置活跃阈值；Suspect/Escalated 事件键独立。
- 真机 5 秒模拟（`non_deliverables_tools/scripts/task309_watchdog_sim_probe.py`）：真实 `jcc.exe` + MockServer 触发 Suspect→Escalated→票据→邮箱→关单，13 项断言通过；详见 TASK309 §10。
- 真实 1 小时长任务：未跑满 1 小时（阈值经 `JCC_PARAM_*` 调小后 5 秒模拟覆盖同一链路）；不拿单测冒充。
