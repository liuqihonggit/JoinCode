# 0253. 全前台与全后台执行方案的三级开关

> 根因：现有「万物皆后台」只给了模型可见执行一种方案（ADR 0165/0172/0221）：`JCC_ALL_BACKGROUND` 关闭只是回退四档执行位分流（bounded/backend 仍转后台），不是全前台；子代理默认后台又被 `AgentBackgroundSpawnMiddleware`（`context.RunInBackground ?? true`）、`AgentForkMiddleware`（fork 硬编码 `RunInBackground = true`、teammate 恒异步）与提示词图例按全后台渲染共同固化。研究者无法做「全前台 vs 全后台」受控 AB 对照与工具/子代理消融，缺一个可回退、可分级、二值可验的开关面。
> 触发条件：涉及「模型可见的工具调用与子代理执行是同步前台还是后台托管」的方案切换、AB 实验分组、执行模式判定时适用；系统内部后台动作（记忆抽取/提示建议回调、`subagent_control` 恢复、蜂群蜜蜂、感知守护进程、更新检查等非模型回合内调用）不在适用面内；同进程 .NET 宿主与 ADR 0165/0172/0221 的托管容器前提不成立时不得机械套用。
> 有效期：2027-12-26（到期复审；条件变化即重估）

- 状态：accepted（2026-12-26）
- 关联：[ADR 0165](0165-everything-is-background-query-identity.md) · [ADR 0172](0172-execution-ownership-background.md) · [ADR 0221](0221-all-background-admission-and-bounded-wait-hook.md) · [ADR 0220](../component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md) · [ADR 0241](0241-jcca-project-style-regulation.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md) · [DSG081](../../design/DSG081-全前台与全后台AB实验设计.md) · [TASK371](../../task/TASK371-全前台执行方案开关与AB实验落地.md)

## 1. 决策

### D1 三个开关：1 总 + 2 域子，全前台优先

| key | env | 默认 | fail_safe | parent | 作用 |
|---|---|---|---|---|---|
| `AllForeground` | `JCC_ALL_FOREGROUND` | false | false | — | 全前台方案总开关；关闭时与改造前行为逐位一致 |
| `AllForegroundTools` | `JCC_ALL_FOREGROUND_TOOLS` | true | true | `AllForeground` | 工具域全前台（业务工具同步执行，不返回 task_id） |
| `AllForegroundSubagents` | `JCC_ALL_FOREGROUND_SUBAGENTS` | true | true | `AllForeground` | 子代理域全前台（模型发起的子代理同步等待并直接返回终稿） |

- 两个子开关默认 `true`：研究者只设一个 `JCC_ALL_FOREGROUND=1` 即得到完整全前台臂；把某个子开关设 `0` 即得「仅工具前台」或「仅子代理前台」的消融臂。
- 优先级：`AllForeground` 系列 > `AllBackground` > 四档执行位分流。`AllForeground` 与 `AllBackground` 同为开时全前台生效，并在启动诊断记一行冲突告警。
- 开关为进程级环境变量；`QueryEngine` 与 `JccExecutionMode` 的读取语义沿用 `FeatureFlagCatalog`（环境变量优先、非法回退 YAML 默认、子开关受父级约束）。

### D2 唯一判定入口 `JccExecutionMode`

`Abstractions.Primitives.Shared`（L0）新增静态类 `JccExecutionMode`（与 `JccFeatureFlag`/`FeatureFlagCatalog` 同层同命名空间）：`ForegroundTools`、`ForegroundSubagents` 两个属性封装「总开关 ∩ 子开关」与优先级；消费点（QueryEngine、工具描述、提示词段、Shell 中间件、Agent 工具中间件）只问这两个属性，不各自组合三个开关。禁止在消费点直接 `Environment.GetEnvironmentVariable` 读开关 env（`Verify-FeatureFlagCatalog.py` 门禁）。

### D3 工具域接线（`ForegroundTools`）

- `QueryEngine.ExecuteByExecutionClassAsync` 的顶级分流条件加入 `_allForegroundTools`（构造期由 `JccExecutionMode.ForegroundTools` 快照）：命中即走 `InvokeForegroundAsync`，仅 `Control` 保留 `_controlToolBudget` 硬超时，其余工具无界等待真实结果；不创建 `ToolCallLifecycle.AdmitOffloaded` 托管记录，不产生 `Pending/task_id`，不排 `ScheduleCompletionWake`。`PrecheckPermissionAsync` 在全前台跳过（它只服务于「别把后台任务先起出来」，前台走网关既有确认管道）。
- 全前台不改变 `AllBackground` 开关值：`AllBackground=false` 仍是四档分流，不得拿它当全前台臂。
- 提示词同源：`ToolsSection` 三态选图例（`ForegroundTools` → `execution_legend_all_foreground`；否则 `AllBackground` → `execution_legend_all_background`；否则 `execution_legend`）；`ToolExecutionClassText` 的 `ExecutionModeHint` 在全前台改提示前台启动方式，单个工具描述的执行位短句改为「本轮全前台｜同步等待并直接返回结果（登记位仅作预期耗时参考）」，不再声称「后台 / 超时转后台并返回 task_id」。工具条目的执行位标签在全前台仍显示静态登记位，由图例统一说明「本轮全部前台执行」。
- Shell 三个泄漏点统一被 `ForegroundTools` 压过，不另设开关：`run_in_background` / `auto_background` 参数忽略（`ShellBackgroundMiddleware` 与 `ShellExecutionMiddleware` 不再转入后台）；`AbsoluteTimeoutMiddleware` 到期不 `TryDetach`，回退 `forceCts.Cancel()` + 超时错误结果；`SystemActuatorCommandContext.HandleTimeout` 不 `Detach()`，改为 `Kill()`（恢复 ADR 0172 前的同步超时语义）。`tool_task_*` 控制工具保持注册，全前台无在跑托管任务故无 `task_id` 可操作。

### D4 子代理域接线（`ForegroundSubagents`）

- `AgentBackgroundSpawnMiddleware`：全前台强制 `runInBackground = false`，覆盖模型显式传入的 `run_in_background=true`；下游 `AgentStreamExecutionMiddleware` 同步流式到完成，终稿直接作为工具结果返回。
- `AgentForkMiddleware`：fork 路径 `RunInBackground = !ForegroundSubagents`；全前台走 `ForkExecutionMiddleware` 同步分支并返回终稿（`ForkResult.State` 为失败时按错误结果返回），不再拼 `async_launched` 文案；teammate 路径（`IInProcessTeammateTaskExecutor` 是常驻异步连续模式）在全前台且 `IForkSubAgentManager` 可用时跳过，改走 fork 同步路径；无 fork 管理器时保留 teammate 路径并在启动诊断标注该例外。
- 显式 `agent.run_in_background=true` 与 `bash.run_in_background=true` / `auto_background=true` 一并被忽略，记录日志供实验归因。
- 不纳入全前台、保持后台：记忆抽取与提示建议回调、`subagent_control` 恢复、蜂群蜜蜂（`SwarmFormation` 默认关）、`PromptSuggestion`/`MagicDocs` 等系统内部子代理。

### D5 实验边界与验收

- 全前台/全后台 AB 的假设、分组、指标与判据见 [DSG081](../../design/DSG081-全前台与全后台AB实验设计.md)；执行台账、四列验收表与二值证据见 [TASK371](../../task/TASK371-全前台执行方案开关与AB实验落地.md)。
- 开关为进程级 env 且 `QueryEngine` 构造期快照：一臂一进程，进程内不得中途改 env；启动诊断 `[TOOL-STATE]` 行打印 `allForeground / allForegroundTools / allForegroundSubagents` 供分组与二值对比。
- 验收按 ADR 0243 D2：关→开同输入各一次留原样输出与差异；门禁 `Verify-FeatureFlagCatalog.py` 通过。

## 2. 替代方案

| 方案 | 放弃原因 |
|---|---|
| 复用 `JCC_ALL_BACKGROUND=false` 当全前台臂 | 关掉后是四档分流：`bounded` 到预算仍转托管、`backend` 仍立即交句柄，是第三种混合态，不是全前台 |
| 只加一个布尔开关 `JCC_ALL_FOREGROUND` | 违反 JCC-A 条例第十三条（新增开关必须分级）；无法消融「工具 vs 子代理」的差异来源 |
| 每个后台化泄漏点各加一个开关（超时转后台、auto_background、teammate…） | 实验臂随开关数指数膨胀且研究者要背一串变量；泄漏点属于「全前台」的实现细节，统一挂 `AllForegroundTools`/`AllForegroundSubagents` 下即可 |
| 全前台仍保留 ADR 0172「到期转后台交句柄」 | 长命令一过绝对超时仍给模型返回后台句柄，全前台臂被污染，对照不纯 |
| 切换 `AllForeground` 时顺带隐藏 `tool_task_*` 工具与 `run_in_background` 参数 | 改工具暴露面会引入第二个自变量；AB 只变执行方式，参数被忽略并记日志，工具面保持稳定 |

## 3. 后果

- 正面：全前台/全后台可由一个环境变量整体切换，子开关支持消融与回滚；判定集中一处，后续加 shadow 档位或会话级随机分流只改 `JccExecutionMode` 与调用方。
- 负面：全前台臂中长工具/子代理同步阻塞回合，超时语义回到「到点中断 + 报错」；teammate 连续模式与蜂群蜜蜂不参与全前台，实验对照范围需在记录中写明。
- 中性：`AllBackground` 与四档执行位登记表不改；全前台不改变工具注册表与权限体系，仅改变调度与提示词图例。