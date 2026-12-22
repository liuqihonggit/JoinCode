# ADR 0198: 后台现状投影与闸门 6 句柄校验

> 根因：「万物皆后台」的执行面已经完整：停止（shell_background_cancel / kill_all）、续期（shell_background_extend）、等待（shell_background_output block=true / 闸门 6）、完成唤醒（IAgentWaker）都已落地。
> 触发条件：涉及「后台现状投影与闸门 6 句柄校验」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态: accepted（P0 已实现：每轮摘要 + 闸门 6 校验；P1 续期语义与会话级作用域另行立项）
- 日期: 2026-12-09
- 决策者: 用户（P0 清单：①每轮提示后台有什么 ②闸门 6 必须有真实句柄）
- 关联: [ADR 0165](0165-everything-is-background-query-identity.md)（万物皆后台）、[ADR 0172](0172-execution-ownership-background.md)（执行权归后台）、[ADR 0177](0177-sleep-resume-active-runtime.md)（活跃时长）、[ADR 0164](0164-round-gate-state-machine.md)（轮次闸门）
- 影响面: `IBackgroundStatusDigest` / `BackgroundStatusDigestProvider`、`QueryLoopMiddleware` 轮首注入、`SessionController` 主代理步首注入、`RoundGateToolHandlers` 选项 6 校验、`RoundGatePrompts` 拒绝文案

## 0. 与既有设计的关系

「万物皆后台」的**执行面**已经完整：停止（`shell_background_cancel` / `kill_all`）、续期（`shell_background_extend`）、
等待（`shell_background_output block=true` / 闸门 6）、完成唤醒（`IAgentWaker`）都已落地。

缺的是**可见性面**：

1. 注入只有事件（完成/到期/取消），没有"当前有哪些任务在跑"的现状投影 —— 上下文压缩后句柄丢失，
   AI 只能凭记忆或主动调 `shell_background_list`；
2. 闸门 6「等候后台」的"必须有真实句柄"只写在提示词里（`RoundGatePrompts.AwaitBackground`），
   `RoundGateSession.EvaluateStop` 不做运行时校验 —— 没有句柄的空等会正常结束本轮，且永远等不到唤醒。

本 ADR 只补这两点，不改既有事件的投递与阈值语义。

## 决策

### 1. 每轮注入 `<background-status>` 摘要（只在有运行中句柄时）

> **2026-12-12 更新**：本节的**展示口径**已被 [DSG058](../../../archived/design/DSG058-后台投影统一设计-等待目标分组与通知压实.md) §3 取代 ——
> 摘要按"等待目标"分组（组计 1 条、句柄退到行内），并给出"关/替/留"决策面；`JCC_BG_WAIT_TARGET=0` 时才回退本表的逐条渲染。
> 数据面（四类来源）、零句柄零注入、失败降级与不落库规则不变。改渲染前先读 DSG058 §3.9，别照本表改回去。

数据面与 `shell_background_list` 同一口径（四类运行中句柄）：

| 来源 | 查询面 | 展示 |
|---|---|---|
| shell 后台注册表 | `ISystemActuatorRegistry.ListTasksAsync`（Pending/Running） | `[task_id] 命令截断（活跃 Xs）` |
| 前台进程生命周期表 | `SessionToolMap.GetAll()`（未在注册表重复的条目） | `[PID n] bash:命令（活跃 Xs）` |
| 托管工具任务 | `IToolTaskHost.List()`（Running） | `[tooltask-*] 工具名（活跃 Xs）` |
| 后台子代理 | `IAgentLifecycleManager.GetRunningAgentsAsync`（覆盖 agent/fork/teammate 三入口） | `[agent-id] 描述（子代理，已跑 Xs）` |

规则：

- **零句柄零注入**：没有运行中句柄时不产生任何文本，避免每轮递增 token 与噪声；
- **紧凑**：每项一行、命令截断 40 字符、最多 5 项，其余折叠为"…其余 N 项省略"；
- **活跃时长口径**：shell/工具类用活跃时钟（ADR 0177），子代理用墙钟并显式标注"已跑"；
- **失败降级**：摘要构建抛异常 → 返回 null 跳过注入，绝不影响回合；
- **不落库**：摘要只存在于本轮查询历史，不写入聊天上下文（它是易变状态，不是对话事实）。

注入位置：

- `QueryLoopMiddleware`（ChatService 查询面）：轮首追加到查询历史，位置在 `baseCount` 之前 ——
  增量持久化 `PersistDeltaAsync(history, baseCount + 1)` 从用户消息之后开始，摘要天然不落库；
- `SessionController`（主代理面）：`IterationStartInjector` 每步触发，用每回合重置的标记
  （`StreamResponseAsync` 入口清零 + `Interlocked`）保证**每回合只在首个迭代步注入一次**；
  事件通知仍按步排空，两者职责分离。
- 主代理增量回写 `PersistTurnDeltaAsync` 按 `IBackgroundStatusDigest.MessageOpenTag`
  过滤用户消息 —— 主代理路径的摘要在 `BaseCount` 之后加入，不像 ChatService 路径能靠索引天然排除，
  不过滤会逐轮把过期快照写进上下文与 transcript（转录差量取自上下文快照，同源排除）。

### 2. 闸门 6 的运行时句柄校验

`RoundGateToolHandlers` 在 `choice=6` 时调用 `IBackgroundStatusDigest.HasRunningHandleAsync`：

- 有句柄 → 照常返回「等候后台」注入文本；
- 无句柄 → 返回 `ToolResultBuilder.Error`，闸门状态不记录，模型必须改选 0/7/1；
- 摘要提供方未装配（单元测试/独立宿主）→ 跳过校验，保持旧行为。

为什么在工具调用时拒绝而不是只在 `EvaluateStop` 拦截：闸门工具返回错误能让模型**立即**改选，
而收尾拦截要等到本轮结束才生效，白烧一轮 token 且模型不知道原因。

## 考虑过的替代方案

| 方案 | 放弃原因 |
|---|---|
| 每步（每个迭代）都注入摘要 | token 线性增长、污染提示缓存；每回合一次已足够建立"后台有什么"的认知 |
| 摘要写入聊天上下文（落库） | 易变状态落库会随轮次累积重复内容，压缩后语义也失真 |
| 只在 `EvaluateStop` 校验 6 | 晚一轮生效，模型无法立即改选；工具层拒绝的反馈最快 |
| 相同命令的运行中任务自动融合 | 环境/用途不同、输出各自独立；融合会丢句柄。改为在摘要/通知中带 task_id 与时间，由模型判断 |
| 摘要里加入"距下次警报" | 续期语义（P1）尚未收口，先按活跃时长展示；续期改造时一并补 |

## 验收

- 单测：摘要四类来源合并、registry 与进程表去重、零句柄返回 null、闸门 6 无句柄拒绝/有句柄放行、
  摘要提供方缺失时旧行为不变；主代理路径摘要注入真实发生但不落库（Host 持久化回归测试）；
- 真机：`jcc` 真机起后台命令后，下一轮模型可见 `<background-status>`；无后台任务时选 6 被拒绝并收到改选指引；
  回合结束后 `~/.jcc/sessions/<会话>/transcript.jsonl` 不含 `<background-status>`（摘要不落库实证）。
