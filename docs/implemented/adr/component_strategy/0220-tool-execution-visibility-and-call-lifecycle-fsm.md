# 0220. 工具执行位可见化与调用生命周期状态机

- 状态：accepted（2026-12-18 实现：执行位进入模型可见面、未登记工具显式策略、`ToolCallLifecycle` 七相状态机；单测与真机 `jcc prompt --section tools` 验收）
- 日期：2026-12-18
- 决策者：用户（口径：AI 必须能事前知道每个工具是前台还是后台，前台有卡住的风险、后台没有；并同意把工具执行改造为状态机）
- 关联：[ADR 0173](0173-tool-execution-semantics-registry.md)（执行位注册表，本文的上游）、[ADR 0217](../architecture/0217-react-loop-perception-state.md)（ReAct 感知状态，同款轻量状态机写法）、[ADR 0198](../architecture/0198-background-status-digest-and-await-gate-validation.md)（后台投影）、[ADR 0165](../architecture/0165-everything-is-background-query-identity.md)（万物皆后台）
- 影响面：`resources/tools/tool_execution.yaml`、`ToolExecutionPolicy`、`BaseToolRegistry`、`ToolsSection`、`ToolInfo`、`ToolCallLifecycle`、`IToolTaskHost`/`ToolTaskHost`、`QueryEngine`

## 1. 背景：标记有了，但只到了运行时

ADR 0173 已经把"前台要不要等"变成可审计的声明（`tool_execution.yaml`，13 组 637 个工具，control 228 / sync 94 / bounded 260 / backend 55，门禁 `Verify-ToolExecutionPolicy.py` 全绿）。但落地范围只到 `QueryEngine` 内部：

| 缺口 | 证据 | 后果 |
|---|---|---|
| 模型可见面零暴露 | `ToolInfo` 只有 name/description/inputSchema/annotations/category/groupName；`resources/prompts` 全目录 grep `执行位/前台等待/bounded/backend` 0 命中 | 模型只能"撞了才知道"——收到 Pending 文本时才知道这个工具会转后台，事前无法规划 |
| 未登记工具隐式前台 | `defaults.execution: sync`；`ResolveByToolId` 未命中索引即退回默认 | MCP / 插件工具是动态集合，永远进不了 13 个 `node.yaml`，永远落进"前台无预算等待" |
| 托管容器缺失静默退化 | `QueryEngine.ToolExecution.cs` 中 `host is null` 直接前台 await，无日志 | "登记了 bounded 却没人托管"不可观测，无声回到老行为 |
| 标记粒度虚高 | 637 个工具里显式覆盖仅 119 条（18.7%），其余靠组默认 | 组级 blanket `sync` 会掩盖个别长跑工具 |

**为什么感知补不上这个洞**：`Perceiving` 只在迭代开始跑一次，前台 `await` 期间整个循环停摆，任何注入都进不来。前台等待是感知的盲区 —— 事后感知只能告诉你"刚才卡了 40 秒"，不能阻止卡。所以"让 AI 知道"只能靠**事前标注**。

## 2. 决策

1. **执行位是静态分类，不进状态机**。`ToolExecutionClass` 是工具的属性（配置），`ToolCallPhase` 是一次调用的运行态。把前者做成状态会把"工具本体"和"某一次调用"混成一个对象。
2. **执行位进入模型可见面三条通道**（全部由注册表驱动，不手写清单）：
   - 基础工具描述后缀：`BaseToolDefinition.Description` = `Summary` + 执行位标签（进供应商原生 `tools` 数组）；
   - `ToolsSection` 组目录：每组追加该组执行位分布（单一档位只写档位名）；
   - `ToolInfo.Execution` 字段：宿主 / GUI / 审计按工具名直接读。
3. **未登记工具显式策略**：`tool_execution.yaml` 新增 `unregistered` 段，`execution: bounded` + `sync_budget_seconds: 120`。未在 `cli_groups.yaml` 索引里的工具（MCP / 插件 / 外部工具）不再隐式 `sync` 无预算，而是"前台等 120 秒，到点转后台交句柄"。调整策略只改 YAML，不改代码（延续 0173 §6.1 的口径）。
4. **托管容器缺失不再静默**：`host is null` 时打一条进程级 WARN（只打一次），行为仍是前台等待（没有容器时前台等待是唯一可执行的解释）。
5. **新增 `ToolCallLifecycle` 七相状态机**：`Declared → ForegroundWaiting → Offloaded → 终态`。语义操作表（`FrozenDictionary`）是唯一真相源，所有迁移经 CAS 原子提交；非法迁移返回 false 并打 `[TOOL-STATE]`。
6. **两套状态词分工固定**：`ToolCallPhase`（七相，内部）是运行态真相；`ToolTaskStatus`（五态，外部）是宿主/GUI 契约，由 `ToolCallPhase.ToTaskStatus()` 唯一映射；`ToolResultState.Pending` 只允许从 `Offloaded` 投影。
7. **不引 ADR 0040 通用 FSM**：单一消费者、无跨实例复用，与 0217 同款轻量实现即可。

## 3. 状态图

```mermaid
stateDiagram-v2
    [*] --> Declared: 解析出 class + budget
    Declared --> ForegroundWaiting: Admit(control / sync / bounded)
    Declared --> Offloaded: Admit(backend)
    ForegroundWaiting --> Completed: Complete（预算内回到）
    ForegroundWaiting --> Failed: Fail
    ForegroundWaiting --> Cancelled: Cancel
    ForegroundWaiting --> Offloaded: ExceedBudget（到点转托管，不杀不重跑）
    Offloaded --> Completed: Complete
    Offloaded --> Failed: Fail
    Offloaded --> Cancelled: Cancel
    Offloaded --> Abandoned: Abandon（宿主退出）
    Completed --> [*]
    Failed --> [*]
    Cancelled --> [*]
    Abandoned --> [*]
```

**迁移表（唯一真相源 `ToolCallLifecycle.Transitions`）**

| From | Operation | To |
|---|---|---|
| Declared | AdmitControl / AdmitSync / AdmitBounded | ForegroundWaiting |
| Declared | AdmitBackend | Offloaded |
| ForegroundWaiting | Complete / Fail / Cancel | Completed / Failed / Cancelled |
| ForegroundWaiting | ExceedBudget | Offloaded |
| Offloaded | Complete / Fail / Cancel / Abandon | Completed / Failed / Cancelled / Abandoned |

终态无出边。`Offloaded` 不可回 `ForegroundWaiting`：结果只能"取"或"等"，不能"重新变成前台等"。

## 4. 七项评审表

| 项 | 答案 |
|---|---|
| 起点 | 每次 `QueryEngine.ExecuteByExecutionClassAsync` 创建 `Declared`；`ToolTaskHost.Start` 接受外部实例，保证前后台是同一个状态机 |
| 终点 | `Completed` / `Failed` / `Cancelled` / `Abandoned`，实例随调用丢弃 |
| 回退上一步 | `ForegroundWaiting → Offloaded` 是转交而非回退；`Offloaded` 无回边（结果只能取/等） |
| 回退第一步 | 不适用：单次调用无跨轮持久状态 |
| 中断 | 任意非终态可 `Cancelled`；`Acting` 中断按既有机制补写 `(aborted)` |
| 恢复 | 不跨回合恢复；句柄由 `ToolTaskHost` 持有，结果经唤醒/入队回灌 |
| 触发入口 | 唯一：`QueryEngine.ExecuteByExecutionClassAsync`；宿主侧终态写入走同一实例 |

## 5. 纵深防御

| 风险 | 防护 |
|---|---|
| 未登记工具把回合挂死 | `unregistered` = bounded 120s，到点转托管；门禁校验该段存在且预算合法 |
| 登记了 bounded 却没人托管 | `host is null` → 进程级 WARN 一条 + 前台等待（可观测，不静默） |
| 预算到期与完成竞态 | 终态优先：`ExceedBudget` 后发现已有终态则返回真实结果，不再返回假的 Pending |
| 结果双投 | `Terminal` 以 CAS 先写者胜；`Pending` 只从 `Offloaded` 投影 |
| 模型误判"没输出=失败" | 描述后缀 + Pending 文案（已写明"不是失败、不要重发"）双保险 |
| 提示词膨胀 | 组目录只写分布，不逐工具罗列；单一档位组只写档位名 |

## 6. 考虑过的替代方案

| 方案 | 放弃原因 |
|---|---|
| 把 execution 四档做成状态机状态 | 配置与运行态混成一个对象；同组工具永远共享一个"状态"，无法表达"这一次调用卡在第 40 秒" |
| 只改提示词文案，不加 `ToolInfo.Execution` | 宿主/GUI/审计仍读不到；提示词与注册表容易漂移（0173 已明令禁止手写清单） |
| 未登记工具默认 `sync` 但加超时 | 超时语义要么杀（违反"到期不杀"）要么转托管，转托管就是 bounded，绕一圈还是同一件事，且多一套实现 |
| 复用 `ToolTaskStatus` 作为唯一状态词 | 它缺 `Declared/ForegroundWaiting/Offloaded` 三相，三相同属 Running，加进对外枚举会让 GUI 契约多出三个"看起来像没跑"的值 |
| 引 ADR 0040 通用 FSM 框架 | 单一消费者、无跨实例复用；转换表/守卫/动作样板只增加理解成本（0217 同结论） |

## 7. 后果

- 正面：模型事前能看到每个工具的执行位；未登记工具不再有"无限前台等待"的隐式通道；一次调用的位置（前台等 / 已托管 / 终态）成为可断言对象；预算与完成的竞态有了正确答案。
- 代价：每次工具调用多一个 `ToolCallLifecycle` 对象（约 40 字节）与一次 CAS；提示词每组多约 20~40 字符；`unregistered` 让 MCP 长任务的返回形态从"阻塞到结束"变成"120 秒后拿 task_id"（行为变更，可改 YAML 回退）。
- 边界：`tool_execution.yaml` 仍不重复登记 `mode`/`effect`/安全分类（0173 §4.3 单一事实源边界不变）。
- 观测：`[TOOL-STATE]` 诊断日志；`jcc prompt --section tools` 可直接看到标注。

## 8. 验收

- 单测：`ToolCallLifecycle` 合法/非法迁移、终态唯一、Pending 只出自 Offloaded；`unregistered` 解析与门禁；`ToolTaskHost` 既有 7 条用例保持通过。
- 门禁：`Verify-ToolExecutionPolicy.py` 输出 `unregistered` 段并通过。
- 真机：`jcc.exe prompt --section tools` 输出含执行位标注；`jcc.exe` 查询路径 `[TOOL-STATE]` 可观测。