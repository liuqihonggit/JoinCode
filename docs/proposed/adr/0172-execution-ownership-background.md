# ADR 0172: 执行权归后台 —— 前台只展示，终止权归主代理

- 状态: proposed（2026-11-30 起草，未实现）
- 日期: 2026-11-30
- 决策者: 用户（明确口径：默认全部后台；前台只展示；到期不自动杀，提示主代理决定；用户手动关闭也要提示主代理）
- 关联: [ADR 0165](0165-everything-is-background-query-identity.md)（提交侧身份）、[ADR 0171](0171-background-event-wakeup-to-host.md)（后台事件回注宿主）、[ADR 0153](0153-tool-timeout-wake-host-decision.md)（工具超时）、[ADR 0106](../implemented/adr/data_core_selection/0106-subagent-stall-defense-in-depth.md)（卡死防护）、[ADR 0152](0152-session-tool-lifecycle-map.md)（工具生命周期）
- 影响面: `SessionToolMap` 到期语义、`AbsoluteTimeoutMiddleware`、`ForkOptions.RunInBackground` 默认值、`ISystemActuatorRegistry` 取消面、GUI/TUI 后台面板、`IAgentWaker`

## 背景

现有模型是「前台持有执行权」：

- 工具调用默认**同步**执行，宿主阻塞在 `await` 上；120s 由 `AbsoluteTimeoutMiddleware` 直接**杀掉进程**并返回续期引导。
- 工具还有一个 5min `KillThreshold`，`SessionToolMap` 监控循环到点**自动杀**（`KillAll`）。
- 子代理默认 `RunInBackground=false`，主代理同步等待其整个生命周期（`ForkExecutionMiddleware.cs:58`）。
- `KillAll()` 在文档里是「session 结束兜底」，但**生产代码零调用**——即当前根本没有"会话级收尾"。

这套模型下，「到期提示主代理再决定」无处落地：到期点被执行层直接消费掉了，主代理既不知道，也没有可调用的终止手段。

## 决策

### 1. 执行归属：默认全部后台，前台只做投影

- 工具调用返回**句柄**（`taskId` / 实例键）而不是结果正文；前台订阅事件流做展示。
- 子代理派发默认 `RunInBackground=true`；同步等待退化为「显式请求同一步等待」，且必须有上界。
- 前台（GUI/TUI）**不得**持有取消权柄本身，只能发出"用户意图"事件。

### 2. 到期语义：提示，不杀

`KillThreshold` 更名为 `DecisionThreshold`。到点行为从「杀掉」改为「投递一条到期待决事件给主代理」：

```
<background-expired kind="tool" instance="bash:npm test#8412" task_id="local_bash_..." elapsed="312s">
 已到决策点，仍在运行。请决定：
 - 继续（不处理，下个决策点在 X 秒后）
 - 结束（调用 background_task_control(action=stop, task_id=...)）
</background-expired>
```

投递走 ADR 0171 的 `IAgentWaker`：运行中 → steer 邮箱；空闲 → 开一轮。
**不再自动杀**，但保留一条硬兜底（见 §5）。

### 3. 用户手动关闭 = 一次"主代理可感知的取消"

前台点"关闭"不是直接 `Process.Kill`，而是：

1. 走同一个终止入口（`ISystemActuatorRegistry.CancelTaskAsync` / `IAgentService.StopAgentAsync`）；
2. 成功后投递事件 `<background-cancelled by="user" ...>` 给主代理（同 §2 的投递通道）；
3. 主代理据此更新计划，而不是继续等一个已经不存在的任务。

这条把「用户的动作」和「主代理的认知」显式对齐 —— 否则用户点了关闭，主代理还在等，就是一次悬空等待。

### 4. 终止面必须统一到一个 id

当前三套身份互不通用，这是本决策最大的工程障碍：

| 层 | 身份 | 现有能力 |
|---|---|---|
| `ISystemActuatorRegistry` | `taskId`（如 `local_bash_*`） | `CancelTaskAsync` / `CancelTasksForAgentAsync` / 强制全杀 |
| `SessionToolMap` | `InstanceId`（`bash:<cmd>#<pid>`） | `TryKillProcess`（按 pid tree-kill） |
| `IAgentService` | `agentId` | `StopAgentAsync` / `InterruptSubAgentAsync` |

主代理要能"结束"，就必须拿到**可在同一入口兑换的 id**。方案：注册工具时把
`BackgroundTaskId`（若已知）与 `InstanceId` 一起写进 `ToolLifecycleInfo`，到期提示同时给出两者；
新增工具 `background_task_control`（`action=list|stop`，按 `task_id` 或 `instance_id` 解析）。

### 5. 兜底：只有"最终硬上限"，没有"到期即杀"

- `DecisionThreshold` 到点：提示（可多次，间隔递增）。
- `HardLimitThreshold`（建议 30min，可配）：仍无人决策才强制终止，并投递 `<background-hard-killed>`。
- 无主代理可投递（`NoTarget`）时：按 `HardLimitThreshold` 处理，不额外提前杀。

## 分阶段实施

| 阶段 | 内容 | 前置 | 验收 |
|---|---|---|---|
| P0 | `ToolLifecycleInfo` 增 `BackgroundTaskId`；注册时带上 | 无 | 单测：到期事件同时给出 instance 与 task_id |
| P1 | 新增工具 `background_task_control`（list/stop，兼容两种 id） | P0 | 工具层单测 + 真实 exe 验收（ADR 0080） |
| P2 | 到期改为提示（`NotifyExpiredAsync`），停止自动杀；加 `HardLimitThreshold` | P1 | `SessionToolMap` 单测：到期只返回待决、不杀；硬上限仍杀 |
| P3 | 用户手动关闭 → 终止 + 投递 `<background-cancelled>` | P1、P2 | GUI 手动验收：点关闭后主代理收到事件并改口 |
| P4 | fork 默认后台（`Detached` 状态，避免 `ForkSubAgentManagerActor.cs:157` 二次启动） | P2 | 单测：detach 只回 Running、不重复执行；完成通知只发一次 |
| P5 | 工具调用默认后台化（返回句柄） | P1–P4 | 全链路回归 |

## 考虑过的替代方案

| 方案 | 放弃原因 |
|---|---|
| 只把到期杀人改成到期提示 | 主代理没有终止手段，提示等于把死结交给它（P1 必须先落地） |
| 在前台直接 Kill，不发事件 | 主代理会继续等一个已死的任务，产生悬空等待；且违反"前台只展示" |
| 保留自动杀，只加一条提示 | 与用户口径冲突：决策权应在主代理，而不是执行层抢先 |
| 用 `SessionToolMap` 的 instance 作为唯一 id | registry 的 `CancelTaskAsync` 不认它；两套进程管理（registry 与 pid 跟踪）必须显式桥接 |
| 一次性把所有工具后台化 | 工具结果契约（同步返回值）改动面过大，必须先有 `background_task_control` 与句柄投影 |

## 后果

- 正面：到期决策回到主代理；用户操作与主代理认知对齐；工具与子代理的等待都有上界且可被显式收尾。
- 负面：多一层待决状态（需要"下个决策点"计时器）；必须引入硬上限兜底，否则进程泄漏。
- 观测：必须有 `expired_prompted / decided_continue / decided_stop / user_cancelled / hard_killed` 五个计数，
  否则无法判断"决策权交回"是否真的生效。
- 未解决：`KillAll` 仍无生产调用（会话收尾缺失）；TUI 跨进程唤醒（ADR 0171 §2 已标注）。

## 与 ADR 0171 的分工

0171 解决"事件怎么送到宿主"（投递通道，已实现）。
0172 解决"事件到了之后谁有权决定"（所有权，本文）。两者都需要 0171 的 `IAgentWaker`，0172 的 P2 直接复用它。
