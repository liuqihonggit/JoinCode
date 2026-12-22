# ADR 0173: 工具执行语义统一注册 —— 三类执行位 + YAML 单一事实源

> 根因：1. 工具到底有哪些？（实测清点，不用记忆）2. 哪些是 Agent 工具？它们该不该阻塞？现在的实际情况如何？3. "除基础工具外全部后台化"这个口径能否成立？成本在哪里？4. 前台/后台能不能统一用 YAML 描述注册？现在缺什么？
> 触发条件：涉及「工具执行语义统一注册 —— 三类执行位 + YAML 单一事实源」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态: accepted（P5a：执行语义注册表 + 严格解析 + 单测 + 全量门禁；P5b：托管宿主 + 句柄面三工具 + QueryEngine 分流 + 完成回灌 + 会话收尾，B1–B6 全部落地；P5c：`tool_offloaded` / `tool_completed` 观测计数 + GUI job 面板 `tool` 行；P5d：按组「超预算率」（`shell_background_list` 的 `Tool groups (over-budget/bounded)` 行，分母只数 bounded 调用）+ 托管任务进同一 list 视图；P5e：完成回灌补上「入队」通道（会话忙时不再丢结果）+ 每组的平均前台等待（`avg=`）+ 状态词单一来源；P5f：分母与等待时长严格成对（取消/无托管容器不再稀释 `avg`）+ 超预算落 info 日志。剩余：预算数值按真实分布逐项调参，不改语义）
- 日期: 2026-12-01
- 决策者: 用户（口径：除基础工具外都要后台化；Agent 类工具不得阻塞，阻塞即 bug；前后台统一用 YAML 描述注册）
- **上游**: [DSG054 §9「万物皆后台」](../../../proposed/design/DSG054-主会话后台化Ctrl+B设计.md)、[ADR 0172](../architecture/0172-execution-ownership-background.md)（阶段 A–F 已实现）
- 关联: [ADR 0165](../architecture/0165-everything-is-background-query-identity.md)（查询域身份）、[ADR 0171](../../../proposed/adr/architecture/0171-background-event-wakeup-to-host.md)（事件回注）、[ADR 0152](../architecture/0152-session-tool-lifecycle-map.md)
- 影响面: `resources/tools/*.yaml`、`CliToolEntry`/`NodeYamlParser`、`LocalToolRegistry.ExecuteToolAsync`、`BackgroundExecutionPolicy`、工具结果契约

## 0. 本 ADR 要回答的四个问题

1. **工具到底有哪些？**（实测清点，不用记忆）
2. **哪些是 Agent 工具？它们该不该阻塞？现在的实际情况如何？**
3. **"除基础工具外全部后台化"这个口径能否成立？成本在哪里？**
4. **前台/后台能不能统一用 YAML 描述注册？现在缺什么？**

前三个是事实与边界，第四个是本 ADR 的净增量。

## 1. 盘点：工具的注册面在哪、有多少（实测）

仓库里工具清单**不是一份**，而是三层，各自描述一件事：

| 注册面 | 内容 | 回答的问题 | 维护方式 |
|---|---|---|---|
| `modules/tools/cli_nodes/groups/<g>/node.yaml`（13 个） | `id`/`aliases`/`mode: local\|delegate\|host`、子工具清单 | **这个工具在哪跑**（进程内 / 另一个 exe / 转发宿主） | 生成器全量重写；手维护的差异走 `node.inherit.yaml` |
| `resources/tools/policies/<g>.yaml`（13 个） | `effect` + 参数白名单 | **它能做什么**（参数硬边界） | 由 `Generate-CliToolPolicies.py` 从 help.txt 生成 |
| `SecurityClassAttribute`（C# 特性） | `readonly/safe-write/sensitive/destructive` + Auto/Plan/Ask/Unattended 允许位 | **谁可以调** | 代码手维护 |

实测规模（`node.yaml` 逐行统计）：

| 组 | 工具数 | local | delegate | host | 组 | 工具数 | local | delegate | host |
|---|---|---|---|---|---|---|---|---|---|
| agent | 54 | 29 | 0 | 25 | shell | 27 | 11 | 0 | 16 |
| code | 32 | 32 | 0 | 0 | slash | 99 | 5 | 0 | 94 |
| file | 13 | 13 | 0 | 0 | system | 72 | 22 | 0 | 50 |
| git | 10 | 10 | 0 | 0 | tools | 18 | 9 | 0 | 9 |
| github | 173 | 0 | 173 | 0 | web | 5 | 3 | 0 | 2 |
| mcp | 25 | 7 | 0 | 18 | media | 60 | 60 | 0 | 0 |
| search | 47 | 14 | 0 | 33 | **合计** | **635** | 215 | 173 | 247 |

**关键结论**：`mode` 回答的是"进程在哪"，与"前台要不要等"是**两个正交维度**。
`delegate`（github 173 个）发生在另一个 exe 里，但宿主仍在 `await` 它——进程隔离不等于不阻塞。
所以"万物皆后台"缺的从来不是 `mode`，而是**执行位**这一维度，三层注册面里没有任何一层记录它。

**一处命名陷阱**：真正"起子代理"的 `agent` 工具在 **`system` 组**（和 `agent_status`/`agent_stop`/`agent_send_message` 一起），
而 `agent` 组装的是计划、团队、worktree、task 的控制面工具（`plan_agent`/`team_*`/`worktree_*`/`task_*`）。
排查 Agent 域的阻塞时先看 `system` 组，别只看组名。

## 2. 三类（实为四档）执行位 —— 这次要区分的东西

| 执行位 | 语义 | 典型工具 | 前台行为 |
|---|---|---|---|
| `control` | 控制面：起停/查询/发消息/列举，毫秒级 | `agent_*`、`subagent_control`、`team_*`、`task_list_running`、`shell_background_list`、`todo_*` | **必须立即返回**，阻塞即 bug |
| `sync` | 结果必需：模型没有结果就无法决定下一步 | `file` 全部、`glob`/`grep`、`git status/diff`、`web_fetch`、`skill_search` | 前台等，不设预算（后台化只会换来再等一次） |
| `bounded` | 允许前台等一小段，到点转后台交句柄 | `bash`/`powershell`（编译类）、`build_*`、`task_output` | 前台等 `sync_budget`，超时转后台 + 回灌 |
| `backend` | 长跑天生可等：有句柄/有进度/有取消 | `github`(173)、`media`(60)、`workflow_execute`、`web_browser`、`skill_execute`、`sandbox_exec` | 起 task 即返回句柄 |

分档依据只有一条：**结果是不是模型立刻要用的输入**。
"除基础工具外都后台化"在本 ADR 里落成：`sync` = 基础工具（读、查、看），其余一律 `bounded`/`backend`。

补充一条现状：`bash` 已有 `run_in_background` 参数（默认 `false`，`ShellToolHandlers.cs:62`），
即**今天的后台化靠模型自己判断**；执行位表要做的，是把这件事从"模型的临场判断"变成"注册表的固定语义"。

## 3. Agent 域审计：是不是 bug，逐条给证据

用户判断"Agent 工具不该阻塞，阻塞就是 bug"，审计结论如下（证据为文件:行）：

| 工具 | 现状 | 证据 | 判定 |
|---|---|---|---|
| `agent`（起子代理） | `RunInBackground` 默认原为 `false` → **整轮阻塞**；#800 改为默认后台 + 60s 有界等待 | `AgentToolHandlers.cs`、`AgentBackgroundSpawnMiddleware.cs:133` | **是真 bug，已修（PR #800）** |
| `fork` | `ForkOptions.RunInBackground = true`，`ForkAsync` 立即返回 ForkId | `AgentForkMiddleware.cs:135,145` | 非阻塞 ✅ |
| `fork`（teammate 路径） | `ContinuousMode = true` → 执行器 `RunTeammateLoopBackground` + `Detach()` 后立刻返回 | `AgentForkMiddleware.cs:78`、`InProcessTeammateTask.cs:333-338` | 非阻塞 ✅ |
| `subagent_control` | 纯状态操作 | `AgentToolHandlers.*` | 非阻塞 ✅ |
| `shell_background_output` | **按设计** `block` 默认 true + `timeout` 有界等待 | `ShellToolHandlers.cs:275`、`ShellToolHandlers.BackgroundOutput.cs:56` | 设计如此（属 `bounded`） |
| `worktree_merge` | 走 git merge，可能长跑 | `worktree_*` 组 | 属 git 域 `bounded`，不是 Agent 域缺陷 |

**结论**：Agent 域当前**不存在**"整轮阻塞"入口；全仓 `system_tools/agent` 下唯一的 `Task.Delay` 就是 #800 新加的有界预算（`AgentBackgroundSpawnMiddleware.cs:133`）。
其余"看起来像阻塞"的是**有界等待**（`task_output`）或**跨域长跑**（`worktree_merge`），两者都不该按 bug 处理，应按执行位登记。

## 4. 统一 YAML 注册：方案与取舍

### 4.1 为什么不写进 `node.yaml`

`node.yaml` 是生成物（"生成器全量重写"，手改会丢），现有字段由 help.txt 派生。
加 `execution` 需要同时改生成器、13 个文件、以及参数来源，且**每一次重生成都要保序保留**——收益不抵成本。
`policies/<g>.yaml` 同理，且它已有明确职责（参数硬边界），混入执行位会污染信任哈希（`policy_trust.yaml` 按内容哈希校验）。

### 4.2 方案：新增手维护执行语义表（推荐）

`resources/tools/tool_execution.yaml`（与 `base.yaml` 同级、内嵌资源 `JoinCode.CliNodes.tool_execution.yaml`），
用与 `NodeYamlParser` 同款严格解析（未知取值直接抛错，不做静默兜底）：

```yaml
schema_version: 1
defaults:
  execution: sync            # 未登记的工具一律视为基础工具，前台等
groups:
  - id: agent
    execution: control
    tools:
      - id: worktree_merge
        execution: bounded
        sync_budget_seconds: 180
  - id: shell
    execution: bounded
    sync_budget_seconds: 60
    tools:
      - id: shell_background_list
        execution: control
```

三条刻意保留的严格规则：

1. **`schema_version` 必填且只支持 1** —— 没有版本号，旧解析器读到新表会静默退化。
2. **`bounded`/`backend` 必须显式写 `sync_budget_seconds`**（组级或工具级），**不提供全局默认预算**。
   第一版曾给 `defaults` 一个 60s 兜底，结果"忘了写预算"被无声掩盖 —— 这正是违约测试抓出来的。
3. **取值非法、工具 id 重复**直接抛；组 id 是否真实存在由门禁脚本校验（解析器看不到磁盘）。

解析与消费：
- `ToolExecutionPolicy`（`abstractions_primitives_tools/src/cli_nodes/execution/ToolExecutionPolicy.cs`）：`Resolve(group, toolId)` → `(class, budget)`，工具覆盖 > 组默认 > 全局默认。
- 内嵌资源加载走 `NodeManifestLoader.LoadExecutionPolicyFromResources()`，与 `base.yaml` 同一机制（AOT 下不会因文件缺失静默退化）。
- 单测（10 条）锁住：真实注册表 13 组可解析、`agent`=control / `file`=sync / `shell`=bounded / `system.agent`=bounded(60s)、工具级覆盖优先、sync/control 不带预算、非法取值与缺预算必须抛。
- 门禁脚本 `non_deliverables_tools/scripts/Verify-ToolExecutionPolicy.py`：把 13 个 `node.yaml` 的**全部**工具 id 与注册表对齐，缺组/死登记/缺预算/取值非法即退出码 1，并输出每组分布（含"仅靠组默认解析"的工具数）。

### 4.3 单一事实源的边界

YAML 只登记**执行位与预算**，不重复登记 `mode`/`effect`/安全分类——那三层已有归属，重复即漂移。

## 5. 落地顺序（P5 拆三段，每段可独立验收）

| 段 | 内容 | 行为变更 | 验收 |
|---|---|---|---|
| **P5a** | YAML 表 + `ToolExecutionPolicy` + 严格解析 + 单测 + 门禁脚本 | 无（只声明） | 见 §7 实测证据 |
| **P5b** | 通用后台执行宿主：`LocalToolRegistry.ExecuteToolAsync` 对 `backend` 工具起托管 Task，返回 `tool_task_id`，完成经 `IAgentWaker` 回灌 | 有（结果契约新增比分支） | 单个 `github_*`/`media_*` 调用返回句柄 + 完成后宿主收到唤醒 |
| **P5c** | 观测与展示收尾：`BackgroundEventMetrics` 新增 `tool_offloaded` / `tool_completed`；GUI job 面板把 Pending 工具任务显示为 `tool` 行 | 无（只加观测/面板） | ✅ 快照 8 项计数；面板可见、可停止；预算逐项调参留待真实分布 |

**P5b 的代价要说清**：这不是"给工具加个 if"。
`backend` 之后工具结果多了一个"未完成"状态，提示词、`ToolResult` 契约、GUI 展示、测试基线都要同步改——这是本项真正的成本所在，也是必须先有 P5a 声明面再动的原因。

## 6. 待拍板

1. ~~"基础工具"边界~~ → 已按"读、查、看三类"落地（见 §7 分布：`sync` 93 个）；如需调整只改 YAML，不改代码。
2. ~~`sync_budget` 默认值~~ → 已落地：shell/code 60s、`task_output` 30s、`worktree_merge` 180s、`gh_*_wait` 1800s。
3. `backend` 首发范围：当前已登记 56 个（github 等待类 3、media 9、search 11、shell 4、slash 9、system 5、tools 9、web 2、agent 2、git 2）；P5b 接宿主时可分批启用，不必一次全开。
   - P5b 修正：`system.agent` 由 `backend` 收回 `bounded`（60s）。原因：工具层已默认后台，但显式 `run_in_background=false` 的前台流式路径要求子代理事件在本回合主事件流内送达；`backend` 的"立即返回 Pending"会让事件通道随回合结束失效（E2E `SubAgentEventStreamE2ETests` 抓到）。当前分布为 backend=55 / bounded=260。
4. P5b 句柄命名：新增 `tool_task_{output,cancel,list}`，还是复用 `shell_background_*`（后者语义是"进程"，前者是"任意工具调用"）。

## 7. 实现状态（P5a 已落地，未提交）

改动文件：

| 文件 | 作用 |
|---|---|
| `resources/tools/tool_execution.yaml`（新增 296 行） | 执行语义唯一事实源：13 组默认 + 工具级覆盖 |
| `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/execution/ToolExecutionPolicy.cs`（新增） | 严格解析 + `Resolve(group, tool)` 三级合并 |
| `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/NodeManifestLoader.cs` | `LoadExecutionPolicyFrom{Text,Resources}` |
| `modules/abstractions/abstractions_primitives_tools/Abstractions.Primitives.Tools.csproj` | 内嵌资源声明 |
| `modules/abstractions/abstractions_primitives_tools_tests/ToolExecutionPolicyTests.cs`（新增 10 条） | 真实注册表口径 + 严格性 |
| `non_deliverables_tools/scripts/Verify-ToolExecutionPolicy.py`（新增） | 与 13 个 node.yaml 全量对齐的门禁 |

验收证据（本轮实测，日志在 `.xxx/logs/`）：

```
分组数: 13  工具总数: 635
组           工具    覆盖    默认解析  control/sync/bounded/backend
agent       54     4      50  50/0/2/2
code        32     7      25  0/25/7/0
file        13     0      13  0/13/0/0
git         10     6       4  0/4/4/2
github     173     4     169  0/0/170/3
mcp         25     3      22  22/2/1/0
media       60    11      49  0/2/49/9
search      47    12      35  0/35/1/11
shell       27    19       8  13/0/10/4
slash       99    14      85  85/0/5/9
system      72    19      53  53/6/8/5
tools       18    14       4  4/4/1/9
web          5     3       2  0/2/1/2
合计: control=230 sync=93 bounded=260 backend=55
[OK] node.yaml 与执行语义注册表一致
```

- `JoinCode.CliNodes.Tests`：165 通过 / 0 失败（含新增 10 条）。
- `Abstractions.Primitives.Tools`：0 警告 0 错误。
- 行为变更：**无**。运行时尚未消费该表（P5b 才接），本段只让"哪些工具会阻塞"变成可审计的声明。

**已知边界**：`control=227` 里有 85 个来自 `slash` 组（宿主转发命令），这类的真实耗时由宿决定，
目前按"分发即时"登记；如果后续发现某个斜杠命令本体长跑，应改工具级覆盖而不是改组默认。

## 8. P5b 设计（已拍板：全量 255 个 bounded/backend + 新增 tool_task_* + 结构化「未完成」）

### 8.1 三个已拍板的决定

| 决定 | 结论 | 理由 |
|---|---|---|
| 首发范围 | **全部 255 个 bounded/backend** | 策略是数据驱动的（一张表 + 一个通用宿主），接 17 个和接 255 个的代码量相同；分批反而要维护两套路径 |
| 句柄面 | **新增 `tool_task_output` / `tool_task_cancel` / `tool_task_list`** | `shell_background_*` 的语义是"进程"，P5b 托管的是"任意一次工具调用"；混装会让 pid 与 task_id 两套身份再次纠缠（0172 §3 刚把它们理顺） |
| 结果表达 | **`ToolResult` 新增结构化「未完成」分支** | 文本约定无法被 GUI/宿主可靠判定；"转后台"必须是一个可断言的状态，而不是一句提示词 |

### 8.2 组件与数据流

```
QueryEngine.ExecuteToolAsync(request)
   └─ ToolExecutionPolicy.Resolve(group, tool)      ← P5a 的注册表
        ├─ Sync / Control  → 现有路径（前台 await，行为不变）
        └─ Bounded         → 前台 await，预算到点转托管（见 8.4）
        └─ Backend         → IToolTaskHost.Start(...) → 立即返回 Pending ToolResult（带 task_id）
                                  │
                                  └─ 完成/失败/取消 → IAgentWaker.WakeAsync(
                                         sessionId, WakeReason.ToolTaskCompleted, 文本)
```

- `IToolTaskHost`（接口放 `abstractions_primitives_interfaces`）：`Start` / `TryGet` / `List` / `TryCancel`。
- `ToolTaskHost`（实现在工具执行层）：持有 `Task<ToolResult>`、`CancellationTokenSource`、开始时间、会话 id、工具名与所属组。
- 任务 id 形如 `tooltask-<8 hex>`，与会话内其他身份（`local_bash_*`、`agentId`）不重叠。
- 完成回灌走既有 `IAgentWaker`（0171 通道），不新造事件总线。

### 8.3 `ToolResult` 的新分支

```csharp
public enum ToolResultState { Completed, Pending }

public sealed record ToolResult {
    [JsonPropertyName("state")] public ToolResultState State { get; init; } = ToolResultState.Completed;
    [JsonPropertyName("backgroundTaskId")] public string? BackgroundTaskId { get; init; }
}
```

不变式：`State == Pending` 时 `IsError` 必须为 false（"还在跑"不是失败），
且 `Content` 必须包含 `task_id` 与查询命令 —— 模型只读文本，结构化字段是给宿主/GUI 判定用的。

### 8.4 Bounded 的语义（超出预算怎么办）

`Bounded` 不是"到点就杀"，而是**到点把 await 的对象交给宿主**：

1. 前台 `await` 工具任务，最多 `sync_budget_seconds`；
2. 未完成 → 注册进 `ToolTaskHost`（不取消、不重跑），返回 `Pending`；
3. 完成时回灌主代理，主代理用 `tool_task_output` 取结果。

这条与 0172「到期不杀、只提示」同源：预算只决定"谁在等"，不决定"是否终止"。

### 8.5 生命周期与取消面

- 会话关闭：`JccChatSession.StopSessionBackgroundWorkAsync` 已在 0172 阶段 D 收尾 `SessionToolMap`；
  P5b 追加 `ToolTaskHost.CancelSession(sessionId)`（先取消再清表），复用同一收尾入口。
- 用户手动取消：`tool_task_cancel` → `CancellationTokenSource.Cancel()` → 任务以 `Cancelled` 终态记录并回灌。
- 宿主进程退出：任务终止，结果标记 `Abandoned`（与 0172 的"用户关闭回灌"同口径）。

### 8.6 分批落地（同一个 PR 内按这个顺序推）

| 片 | 内容 | 验收 |
|---|---|---|
| B1 ✅ | `ToolResultState` + 两个字段 + 序列化测试 | JSON 往返保真；`Completed` 不写字段（默认省略） |
| B2 ✅ | `IToolTaskHost` + `ToolTaskHost` + 单测（完成/失败/取消/会话清理） | 任务终态可查，取消立即生效，无泄漏（7 条单测） |
| B3 ✅ | `tool_task_output/cancel/list` 三个工具 + 安全分类 + 参数校验 | 工具树可见（system 组 75），`--list` 能查到在跑任务（6 条单测） |
| B4 ✅ | `QueryEngine` 接线：策略分流 + Backend 起托管 + Bounded 预算转托管 | Backend 工具返回 Pending；Bounded 到点转托管不杀（4 条单测） |
| B5 ✅ | 复用 `WakeReason.BackgroundTaskCompleted`（同类事件不另开冷却档）+ 模板 + 一次性回灌 | 事件文本锚定 task_id，只唤醒一次（1 条单测） |
| B6 ✅ | 会话收尾接线（GUI `StopSessionBackgroundWorkAsync` → `CancelSession`）+ 全量回归 | 关会话不残留；测试基线全绿 |

### 8.7 风险（写清楚，避免实现时才发现）

1. **并发安全**：QueryEngine 有并发批次（ADR 0160）。托管任务必须独立于回合生命周期，
   否则回合结束会连带取消后台任务。
2. **结果重复注入**：Pending 之后又回灌完整结果，模型会看到同一调用两次。回灌文本必须显式标注
   "这是此前 task_id=X 的最终结果"，而不是伪装成新的 tool_result。
3. **GUI 展示**：✅ 已落地 —— `IJccChatSession.GetBackgroundToolTasksAsync` 把本会话托管任务投影为 DSH `Kind=tool` 行（工具名 + 状态 + 耗时），停止按钮走 `StopBackgroundToolTaskAsync` → `IToolTaskHost.TryCancel`；复用 0172 的 job 面板，不新建视图。
4. **测试基线漂移**：把 255 个工具改成分流后，所有"工具立即返回结果"的既有测试都可能要显式传 sync 覆盖。
4. P5b 句柄命名：新增 `tool_task_{output,cancel,list}`，还是复用 `shell_background_*`（后者语义是"进程"，前者是"任意工具调用"）。



### 8.8 P5e：把"看起来在工作"的三处补成"实际在工作"（2026-12-02）

P5d 落地后按"每条承诺各走一遍"复查，撞到三处都不报错、但都没真正做到的地方：

1. **会话忙时完成结果被丢弃**（最严重）
   `QueryEngine.WakeWhenToolTaskCompletesAsync` 只调 `IAgentWaker.WakeAsync`：会话有在途轮次时按设计返回
   `RunningNoop`，文本不进任何通道。而"预算到期转托管"恰恰发生在回合**运行中** —— 任务完成时回合多半还在跑，
   于是模型手里只有那条 Pending，它不知道该来取，结果只能靠重发把同一件事跑第二遍。
   现在：`WakeAsync` 未开出新一轮时，把同一份文本 `Enqueue` 进 `IAgentNotificationQueue`（目标 = 发起方 agent），
   由轮内步首排空注入历史 —— 与 `SystemActuatorRegistry` 的后台命令通知同一条通道。
   `tool_completed` 的口径同步改成"确实送到模型手里"（开轮 or 入队），不再把 `NoTarget` 也算成功。

2. **子代理的结果没有归属标记**
   文本新增可选 `agent_id`：子代理的托管任务入队后由父会话排空消费，父会话从没见过那条 Pending，
   没有这一项它无从判断"这是谁的调用"。

3. **状态词三份实现、耗时两份实现**
   同一条任务在面板上是 `killed`、在 `tool_task_list` 里是枚举名 `Abandoned`，模型无法判断该不该继续等。
   现在 `ToolTaskStatusWords`（`modules/abstractions/hands/tools/interfaces/`）是唯一来源：
   `Panel()` 出 `running/completed/failed/killed`，`Elapsed()` 出 `850ms/3s/1m30s`。
   顺带修掉 `tool_task_output` 把 `Abandoned` 当"仍在运行"回报的分支 —— 那会让模型无限轮询一个永不出结果的句柄。

4. **超预算率读不出的那一半**：`Tool groups` 行补 `avg=`（该组 bounded 调用的平均前台等待）。
   `0/200` 既可能是预算宽松（该下调），也可能是每次贴着预算线等到 59 秒（该上调）；只有平均等待能分开这两件事。
   **预算数值仍未改动** —— 依然等真实分布，不凭感觉动数字。

### 8.9 分母与等待时长必须成对（2026-12-02）

P5e 给 `Tool groups` 加了 `avg=`，复查时发现分母和等待时长的记账点不在同一处：

- 分母（`RecordBudgetedCall`）在**解析完执行位之后**就无条件加；
- 等待时长只在「预算内返回」「超预算」两条路径加，**取消**与「没有托管容器（单测/独立宿主）」都不加。

后果是同一组的分母里混进了没有等待时长的样本 —— `avg` 被系统性拉低。这不是显示问题：`0/200 avg=1s`
会被读成「预算很宽松，可以下调」，而真实情况可能是「每次贴着 60s 线白等」。**分母错了，调参方向就会反。**

现在三条路径同一口径：**只有真正等完了的调用**才同时加分母、加等待时长。

- 预算内返回：分母 +1、wait += 实际等待
- 超预算：分母 +1、分子 +1、wait += 实际等待（≈满预算）
- 用户取消 / 无托管容器：都不加 —— 它们不携带「预算是紧是松」的信息

配套：超预算那一刻补一条 info 日志（组 / 预算 / 实等 / 句柄）。只计数不落日志的话，分布只能靠人主动
`shell_background_list`，而真实会话里几乎没人查 —— 数据等于不存在，P1 也就永远等不到样本。

补一条同类问题（2026-12-02）：**Pending 文本只说了"怎么取"，没说"不必取"**。
原文案「取结果：tool_task_output」会被读成立刻要做的动作，模型于是马上 `block=true` 阻塞 30 秒 ——
后台又变回前台等待，用户在面板上看到的"已转后台"实际什么也没解放。
现在明写：完成后结果会自动送回、不必主动轮询、可以先去处理别的事；确实要等才用 `tool_task_output`。
