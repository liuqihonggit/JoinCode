# 0220. 工具执行位可见化与调用生命周期状态机

> 根因：迁移表（唯一真相源 ToolCallLifecycle.Transitions）。
> 触发条件：涉及「工具执行位可见化与调用生命周期状态机」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-18 更新：模型可见面全通道补齐、生命周期状态机收敛；TASK302 验收。全后台默认准入见 [ADR 0221](../architecture/0221-all-background-admission-and-bounded-wait-hook.md) / TASK304）
- 日期：2026-12-18
- 决策者：用户（口径：AI 必须能事前知道每个工具是前台还是后台，前台有卡住的风险、后台没有；并同意把工具执行改造为状态机）
- 关联：[ADR 0173](0173-tool-execution-semantics-registry.md)（执行位注册表，本文的上游）、[ADR 0217](../architecture/0217-react-loop-perception-state.md)（ReAct 感知状态，同款轻量状态机写法）、[ADR 0198](../architecture/0198-background-status-digest-and-await-gate-validation.md)（后台投影）、[ADR 0165](../architecture/0165-everything-is-background-query-identity.md)（万物皆后台）
- 影响面：`resources/tools/tool_execution.yaml`、`ToolExecutionPolicy`、`BaseToolRegistry`、`ToolsSection`、`ToolInfo`、`ToolCallLifecycle`、`IToolTaskHost`/`ToolTaskHost`、`QueryEngine`、三个 LLM Provider、`McpToolBridge`、`McpToolSyncBridge`、`CliToolHelp`/`CliNodeRunner`、`ToolsCommand`

## 1. 行为流程图（先看用户遇到什么）

### 1.1 一次工具调用怎么走

> `JCC_ALL_BACKGROUND` 默认开启时，业务工具一律走 `Offloaded`；下图描述的是 control 控制面与开关关闭时的静态执行位路径。全后台准入和 `tool_task_wait` 见 ADR 0221。

```mermaid
flowchart TD
    U["用户 / 子代理发起工具调用"] --> Q["QueryEngine.ExecuteByExecutionClassAsync"]
    Q --> P["ToolExecutionPolicy.ResolveByToolId（含 cli_groups 索引）"]
    P --> C{"执行位"}
    C -->|control / sync| F["ForegroundWaiting：前台等待"]
    C -->|bounded| F
    C -->|backend| O["Offloaded：交给 ToolTaskHost"]
    P -->|未登记 MCP / 插件 / 外部工具| B["unregistered：bounded 120s"]
    B --> F
    F -->|正常返回| Z1["Completed"]
    F -->|执行抛错| Z2["Failed"]
    F -->|用户 / 会话取消| Z3["Cancelled"]
    F -->|预算到期| O
    O -->|正常返回| Z1
    O -->|执行抛错| Z2
    O -->|用户 / 会话取消| Z3
    O -->|宿主退出、结果无人接收| Z4["Abandoned"]
    Z1 --> X["返回结果 / 完成回灌"]
    Z2 --> X
    Z3 --> X
    Z4 --> X
```

### 1.2 执行位怎么进入模型可见面

```mermaid
flowchart LR
    Y["resources/tools/tool_execution.yaml（唯一事实源）"] --> BP["BaseToolRegistry.Describe"]
    BP --> P1["OpenAI / Anthropic / Responses 原生 tools 描述"]
    Y --> TS["ToolsSection"]
    TS --> P2["系统提示词：基础工具逐条 + 组目录分布"]
    Y --> MB["McpToolBridge"]
    MB --> P3["动态 MCP 工具描述"]
    Y --> CH["CliToolHelp / CliNodeRunner"]
    CH --> P4["`jcc tool help` 与 `<exe> <tool> -h`"]
    Y --> TI["ToolInfo.Execution / ExecutionLabel"]
    TI --> P5["/tools 命令 / GUI / McpToolSyncBridge"]
```

| 用户 / 触发点 | 施工点 | 产物 |
|---|---|---|
| 首轮请求构建原生 `tools` | `BaseToolRegistry.Describe` → 三个 Provider 的 `CollectBaseTools` | 基础工具描述尾部带 `执行位：` |
| 构建系统提示词 | `ToolsSection` | 基础工具逐条〔执行位〕、组目录执行位分布、图例 |
| MCP 动态工具进入工具组 | `McpToolBridge.CreatePluginAsync` | 每个动态 MCP 工具描述带执行位与预算 |
| 用户 / 模型执行 `jcc tool help` 或 `<exe> <tool> -h` | `CliToolHelp.AppendTools`、`CliNodeRunner.PrintToolHelp` | 单工具执行位与预算可见 |
| 用户执行 `/tools` | `ToolsCommand.WriteToolDetails` | 工具详情显示 `执行位:` |
| GUI / 审计读 `ToolInfo` | `LocalToolRegistry.ToToolInfo` | `execution` 机器记号 + `executionLabel` 可读文案 |
| 每次工具调用 | `QueryEngine.ExecuteByExecutionClassAsync` | 创建 `Declared`，按执行位选前台或托管 |
| 托管完成 / 取消 / 会话收尾 | `ToolTaskHost` / `ToolTaskEntry` | 终态收敛，快照含 `Elapsed` / `Suspended` |

## 2. 所有开关与配置

| 开关 / 配置 | 默认值 | 作用 | 回退方式 |
|---|---|---|---|
| `JCC_TOOL_LIFECYCLE_FSM`（`JccFeatureFlag.ToolLifecycle`） | `true` | `QueryEngine` 使用 `ToolCallLifecycle`：前台/托管/终态统一迁移；关闭后走旧版 if 分支，超时仍直接 Pending | 环境变量 `JCC_TOOL_LIFECYCLE_FSM=false` |
| `unregistered.execution`（YAML） | `bounded` | MCP / 插件 / 外部未登记工具的兜底执行位 | 改为 `sync` 即恢复旧的无限前台等待 |
| `unregistered.sync_budget_seconds`（YAML） | `120` | 未登记工具的前台等待上界 | 与上一项联动；bounded/backend 必填 |
| `JCC_PERCEPTION` | `true` | ReAct 感知源，包含 `ToolTaskHost` 运行中句柄与已耗时 | 关闭后不注入后台句柄/时间提示 |
| `JCC_BG_WAIT_TARGET` | `true` | 后台摘要按目标分组，`RunningHandle.ElapsedText` 进入感知 | 关闭后恢复旧版逐条摘要 |

## 3. 状态机：入口、出口与迁移

```mermaid
stateDiagram-v2
    [*] --> Declared: QueryEngine 创建生命周期（入口）
    Declared --> ForegroundWaiting: AdmitForeground（control / sync / bounded）
    Declared --> Offloaded: AdmitOffloaded（backend）
    ForegroundWaiting --> Completed: Complete（预算内返回）
    ForegroundWaiting --> Failed: Fail（执行抛错）
    ForegroundWaiting --> Cancelled: Cancel（用户 / 会话取消）
    ForegroundWaiting --> Offloaded: ExceedBudget（预算到期，不杀不重跑）
    Offloaded --> Completed: Complete
    Offloaded --> Failed: Fail
    Offloaded --> Cancelled: Cancel
    Offloaded --> Abandoned: Abandon（宿主退出）
    Completed --> [*]: 出口
    Failed --> [*]: 出口
    Cancelled --> [*]: 出口
    Abandoned --> [*]: 出口
```

**迁移表（唯一真相源 `ToolCallLifecycle.Transitions`）**

| From | Operation | To |
|---|---|---|
| Declared | AdmitForeground | ForegroundWaiting |
| Declared | AdmitOffloaded | Offloaded |
| ForegroundWaiting | Complete / Fail / Cancel | Completed / Failed / Cancelled |
| ForegroundWaiting | ExceedBudget | Offloaded |
| Offloaded | Complete / Fail / Cancel / Abandon | Completed / Failed / Cancelled / Abandoned |

终态无出边。`Offloaded` 不可回 `ForegroundWaiting`：结果只能“取”或“等”，不能“重新变成前台等”。`Declared` 是入口瞬态，不承诺跨线程可取消；真正开始执行后进入 `ForegroundWaiting` 或 `Offloaded`。

## 4. 决策

1. **执行位是静态分类，不进状态机**。`ToolExecutionClass` 是工具属性，`ToolCallPhase` 是单次调用运行态；两者不混成一个对象。
2. **执行位进入模型可见面五条通道**（全部由同一 YAML 驱动）：
   - 基础工具：`BaseToolRegistry.Describe` 统一追加描述后缀，三个 Provider 不再直接使用裸 `Summary`；
   - 系统提示词：`ToolsSection` 逐基础工具标注，并对组目录给出执行位分布；
   - 动态 MCP：`McpToolBridge` 从 `ToolInfo.ExecutionLabel` 追加描述；
   - CLI 帮助：`CliToolHelp` / `CliNodeRunner` 显示单工具执行位与预算；
   - 宿主 / GUI / 审计：`ToolInfo.Execution` 与 `ToolInfo.ExecutionLabel`，`/tools` 与 `McpToolSyncBridge` 消费。
3. **未登记工具显式策略**：`unregistered` = `bounded` + `120s`，覆盖 MCP / 插件 / 外部动态工具。
4. **托管容器缺失不再静默**：`host is null` 打进程级 WARN；行为仍是前台等待（没有容器时唯一可解释路径）。
5. **`ToolCallLifecycle` 七相状态机**：语义操作表 `FrozenDictionary` 是唯一真相源；非终态走相位 CAS，终态走载荷 CAS，先写者胜；非法边返回 false 并打 `[TOOL-STATE]`。
6. **两套状态词分工固定**：`ToolCallPhase`（内部七相）是真相；`ToolTaskStatus`（外部五态）是 GUI/宿主契约，由 `ToTaskStatus()` 唯一映射；`ToolResultState.Pending` 只允许从 `Offloaded` 投影。
7. **不引 ADR 0040 通用 FSM**：单一消费者、无跨实例复用，与 0217 同款轻量实现。

## 5. 七项评审表

| 项 | 答案 |
|---|---|
| 起点 | 每次 `QueryEngine.ExecuteByExecutionClassAsync` 创建 `Declared`；`ToolTaskHost.Start` 接受外部实例，前后台共用同一状态机 |
| 终点 | `Completed` / `Failed` / `Cancelled` / `Abandoned`，实例随调用丢弃 |
| 回退上一步 | `ForegroundWaiting → Offloaded` 是转交而非回退；`Offloaded` 无回边 |
| 回退第一步 | 不适用：单次调用无跨轮持久状态 |
| 中断 | `ForegroundWaiting` / `Offloaded` 可 `Cancelled`；`Declared` 尚未开始执行，由调用方丢弃或按连接失败处理 |
| 恢复 | 不跨回合恢复；句柄由 `ToolTaskHost` 持有，结果经唤醒/入队回灌 |
| 触发入口 | 唯一：`QueryEngine.ExecuteByExecutionClassAsync`；`ToolTaskHost.CancelSession` 也走 lifecycle 的取消迁移 |

## 6. 纵深防御

| 风险 | 防护 |
|---|---|
| 未登记工具把回合挂死 | `unregistered` = bounded 120s，到点转托管；门禁校验该段存在且预算合法 |
| 登记了 bounded 却没人托管 | `host is null` → 进程级 WARN 一条 + 前台等待（可观测，不静默） |
| 预算到期与完成竞态 | 终态优先：`ExceedBudget` 后发现已有终态则返回真实结果，不再返回假的 Pending |
| backend 同步完成 | `host.Start` 返回前已进入终态时，`QueryEngine` 直接返回真实结果，不构造 Pending |
| 结果双投 | `Terminal` 以 CAS 先写者胜；`Pending` 只从 `Offloaded` 投影 |
| 会话收尾状态不收敛 | `CancelSession` 调用 `ToolTaskEntry.TryCancel`，先写 Cancelled 再触发执行体令牌 |
| 模型误判“没输出=失败” | 描述后缀 + Pending 文案（已写明“不是失败、不要重发”）双保险 |
| 提示词膨胀 | 组目录只写分布，不逐工具罗列；单工具精确执行位走 `-h` |

## 7. 考虑过的替代方案

| 方案 | 放弃原因 |
|---|---|
| 把 execution 四档做成状态机状态 | 配置与运行态混成一个对象；同组工具永远共享一个“状态”，无法表达“这一次调用卡在第 40 秒” |
| 只改提示词文案，不加 `ToolInfo.ExecutionLabel` | 宿主 / GUI / 审计仍读不到；提示词与注册表容易漂移 |
| 未登记工具默认 `sync` 但加超时 | 超时语义要么杀（违反“到期不杀”）要么转托管，转托管就是 bounded，绕一圈还是同一件事 |
| 复用 `ToolTaskStatus` 作为唯一状态词 | 它缺 `Declared/ForegroundWaiting/Offloaded` 三相，加进对外枚举会让 GUI 契约多出三个“看起来像没跑”的值 |
| 引 ADR 0040 通用 FSM 框架 | 单一消费者、无跨实例复用；转换表/守卫/动作样板只增加理解成本（0217 同结论） |

## 8. 后果

- 正面：模型事前能看到每个工具的执行位与 bounded 预算；动态 MCP 工具不再静默前台等待；一次调用的位置成为可断言对象；backend 快速完成不再出现“Pending 文本 + Completed 状态”；会话收尾状态收敛。
- 代价：每次工具调用多一个 `ToolCallLifecycle` 对象与 CAS；提示词每行多约 20~40 字符；`unregistered` 让 MCP 长任务的返回形态从“阻塞到结束”变成“120 秒后拿 task_id”（可改 YAML 回退）。
- 边界：`tool_execution.yaml` 仍不重复登记 `mode`/`effect`/安全分类（0173 §4.3 单一事实源边界不变）。
- 观测：`[TOOL-STATE]` 诊断日志；`jcc prompt --section tools` 与 `<exe> <tool> -h` 可直接看到标注。

## 9. 验收

- 单测：`ToolCallLifecycle` 合法/非法迁移、终态唯一、Pending 只出自 Offloaded；`unregistered` 解析与门禁；三个 Provider 的 `BuildBaseTools` 描述含执行位；真实 `ToolTaskHost` 外部 lifecycle 完成；QueryEngine backend 同步完成返回真实结果。
- 门禁：`Verify-ToolExecutionPolicy.py`、`Verify-PromptYamlConsistency.py`、`Verify-LineEndings.py` 通过。
- 真机：`jcc.exe prompt --section tools` 含执行位与预算；`jcc tool help` / `<exe> <tool> -h` 含执行位；后台任务 `tool_task_list` 含已运行时长。
