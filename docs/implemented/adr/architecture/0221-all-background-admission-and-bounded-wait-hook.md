# 0221. 万物皆后台：非阻塞准入与有界等待钩子

> 根因：入口：AI 的每一次工具调用。出口：真实结果、Pending、Cancelled、Failed。前台只在 control 控制面和 50ms 短捕获窗口存在；业务工具没有无界前台 await。
> 触发条件：涉及「万物皆后台：非阻塞准入与有界等待钩子」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-18 实现，TASK304；2026-12-18 修订：权限预检与单泵等待，TASK306）
- 日期：2026-12-18
- 上游：[ADR 0220](../../component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)（执行位可见化与调用状态机）、[ADR 0173](../../component_strategy/0173-tool-execution-semantics-registry.md)、[ADR 0177](0177-sleep-resume-active-runtime.md)
- 影响面：`QueryEngine`、`QueryEngineConfig`、`ToolTaskHost`、`ToolTaskToolHandlers`、`ToolExecutionClassText`、系统提示词、系统工具注册表

## 1. 行为流程图

```mermaid
flowchart TD
    U["AI / 子代理调用工具"] --> Q["QueryEngine.ExecuteByExecutionClassAsync"]
    Q --> C{"执行位 = control ?"}
    C -->|是| F["控制面前台执行：tool_task_output / wait / cancel / list"]
    C -->|否| P{"权限预检"}
    P -->|拒绝| D["直接返回权限错误，不启动后台"]
    P -->|需要确认| F
    P -->|放行| H{"有 IToolTaskHost ?"}
    H -->|否| F2["降级：前台执行 + WARN（无容器）"]
    H -->|是| S["ToolTaskHost.Start：Task.Run 启动，立即返回 task_id"]
    S --> E["短捕获窗口（默认 50ms）"]
    E -->|已完成| R["直接返回真实结果"]
    E -->|未完成| P2["返回 Pending + task_id"]
    P2 --> W{"AI 选择"}
    W -->|等待| T["tool_task_wait：单次泵送窗口，返回进度或结果"]
    W -->|取消| X["tool_task_cancel"]
    W -->|先做别的| Y["继续 ReAct；完成时 PerceptionSession 泵送"]
    T -->|仍未完成| W
    T -->|完成| R
```

**入口**：AI 的每一次工具调用。  
**出口**：真实结果、`Pending`、`Cancelled`、`Failed`。前台只在 `control` 控制面和 50ms 短捕获窗口存在；业务工具没有无界前台 await。

## 2. 状态图

### 2.1 业务工具生命周期

```mermaid
stateDiagram-v2
    [*] --> Declared: 解析执行位
    Declared --> Offloaded: 业务工具准入
    Offloaded --> Completed: 完成
    Offloaded --> Failed: 抛错
    Offloaded --> Cancelled: 取消
    Offloaded --> Abandoned: 宿主退出
    Completed --> [*]
    Failed --> [*]
    Cancelled --> [*]
    Abandoned --> [*]
```

### 2.2 前台等待钩子

```mermaid
stateDiagram-v2
    [*] --> Idle: AI 尚未等待
    Idle --> Armed: tool_task_wait(task_id)
    Armed --> WaitWindow: 进入一个 pump 窗口
    WaitWindow --> Completed: 任务已完成 → 返回真实结果
    WaitWindow --> Running: 窗口到期 → 返回进度与 elapsed
    Running --> Armed: AI 再次等待
    Running --> Cancelled: AI 调 tool_task_cancel

    Completed --> [*]
    Cancelled --> [*]
```

`tool_task_wait` 不把 AI 锁在无界 await 里：单次最多一个 `pump_ms` 窗口（默认 1s），返回后 AI 可以继续推理或再次等待。

## 3. 开关与配置

| 开关 / 配置 | 默认 | 作用 |
|---|---|---|
| `JCC_ALL_BACKGROUND`（`JccFeatureFlag.AllBackground`） | `true` | 非 `control` 业务工具一律后台启动；关闭回退四档执行位分流 |
| `JCC_TOOL_LIFECYCLE_FSM` | `true` | 单次调用生命周期状态机；关闭回退旧版分支 |
| `QueryEngineConfig.AllBackgroundEagerWaitMs` | `50` | 后台启动后的短捕获窗口；超时立即返回 `task_id` |
| `QueryEngineConfig.ControlToolBudgetMs` | `2000` | 控制面硬超时；超时立即结束前台等待，不再挂住循环 |
| `ToolTaskToolHandlers.DefaultPumpMilliseconds` | `1000` | `tool_task_wait` 单次泵送窗口 |
| `ToolTaskToolHandlers.DefaultWaitMilliseconds` | `30000` | `tool_task_output block=true` 的等待上界（仍受控制面硬超时约束） |

## 4. 为什么不会卡前台

1. `ToolTaskHost.Start` 用 `Task.Run` 启动执行体，`Start` 本身立即返回；工具即使在第一个 `await` 前做 CPU 工作，也不阻塞调用线程。
2. 全后台准入没有 `ForegroundWaiting` 业务状态；`control` 之外没有无限 await。
3. 短捕获窗口有硬上限（默认 50ms），超时立即 `Pending`。
4. `tool_task_wait` 单次只等一个泵送窗口，返回进度；不会把 ReAct 循环卡在 30 秒的 `tool_task_output` 上。
5. `tool_task_output` 默认 `block=false`，需要等待时由 AI 显式选择 `tool_task_wait`。
6. 睡眠/挂起：`ToolTaskSnapshot.Elapsed` 使用活跃时钟，`Suspended` 单列；恢复后 pump 继续，不会把睡眠时长当成工具运行时长。

## 5. 控制面与权限预检

`tool_task_output`、`tool_task_wait`、`tool_task_cancel`、`tool_task_list` 必须保持 `control`/前台：

- 它们是查询、等待、取消后台任务的唯一入口；
- 如果把它们也后台化，AI 永远无法取回或停止业务工具；
- 它们自身只做内存查询与有界等待，不执行任意外部长任务。

非控制面工具在全后台准入前先做权限预检：

- 拒绝 → 直接返回权限错误，不启动后台任务；
- 需要确认 → 回前台走既有确认管道；
- 放行 → 继续后台启动。

这样 `ask / plan / unattended` 不会把所有工具都强行拉回前台，只有真正需要确认或被拒绝的调用才占用前台。

## 6. 评估与替代方案

| 方案 | 结论 |
|---|---|
| 保留 `sync` 无预算前台等待 | 放弃：正是“硬条件不卡前台”的反例 |
| 把 `control` 也后台化 | 放弃：会锁死任务句柄面 |
| `tool_task_output` 继续默认阻塞 30s | 改为默认非阻塞；等待改用专用 `tool_task_wait` |
| 只加提示词不改执行 | 放弃：提示词不能阻止 await 卡死 |

## 7. 后果

- 正面：任何业务工具都不会因实现或系统事件无限占据前台；AI 可按上下文选择等待、取消或延后。
- 代价：快工具也可能返回 `task_id`；需要一次 `tool_task_wait` 才拿结果。50ms 捕获窗口用于降低额外回合。
- 回退：`JCC_ALL_BACKGROUND=false`，恢复 ADR 0220/0173 的静态执行位分流。
- 观测：`[TOOL-STATE] allBackground=… eagerWaitMs=…`；`tool_task_list` 显示 elapsed/suspended。

## 8. 验收

- 单测：全后台慢工具在捕获窗口后返回 Pending；`ToolTaskHost.Start` 不阻塞；`tool_task_wait` 单泵返回 Running；`tool_task_output` 默认不阻塞；控制面仍 control；权限拒绝不启动后台、需要确认回前台、放行继续后台。
- 真机：`jcc prompt --section tools` 显示全后台图例；`jcc tool help system` 列出 `tool_task_wait`。
- 真实 LLM 多轮工具调用：本轮无有效供应商凭据（DeepSeek 401），未完成；不把单测当真实 LLM 验收。
