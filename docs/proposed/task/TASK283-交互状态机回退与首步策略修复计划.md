# TASK283 — 交互状态机回退/首步/中断策略修复计划

<!-- TASK-STATUS
status: proposed
evidence: (none — 本文件是计划，未实施)
updated: 2026-12-16
-->

> 状态：proposed（待讨论后转 implemented，按 ADR 0193）
> 日期：2026-12-16（v4：改号 TASK283（TASK281/282 已被真实用户走查占用）；已实施 ADR 模板 / 提示词消歧 / Goal 转换表校验，并真机复现 IsSupplement 撞车）
> 关联：[ADR 0215](../../proposed/adr/architecture/0215-state-machine-backtrack-cancel-resume.md)（三类边）、[ADR 0175](../../implemented/adr/architecture/0175-dtot-ontology-and-prompt-single-catalog.md)（文案单一来源）、[TASK083](../../implemented/task/TASK083-诚实模块与目标驱动.md)（诚实模块）、[DSG055](../../proposed/design/DSG055-D-ToT确定性前置检查与提示词yml化设计.md)（D-ToT）

## 0. 为什么要有这份计划

用户 2026-12-16 的要求：**任何驱动 AI 行为的状态机，必须画出起点与终点，并显式声明「回退上一步」「回退第一步」「可中断」三类策略；没有图就不算设计完成。**

三条前提（本计划据此判定，而不是为了“图好看”补边）：

1. **状态机是让人看懂控制流、约束行为**。清晰好理解就是好代码：真实的岔路、不可逆点、可恢复点必须显形。
2. **状态必须可观察（跨轮持久、可读日志或调试看到），边必须有调用者**。做不到的，不是状态/不是边。
3. **「回退」必须回答，但不一定有边**。
   - 回退上一步（Backtrack）：只有在“上一观察态仍可恢复且无不可逆副作用”时才是图内真实边；否则写「不适用 + 原因」。
   - 回退第一步（Reset）：本质是**实例操作**（丢弃当前实例/清快照/重新开始），不是从每个节点指向入口的边；若实例每轮重建，写「不适用」。
   - “不适用”是有效结论，不是缺漏；缺的是**空白未答**与**没有调用者的假边**。

ADR 0215 已规定 Backtrack/Cancel/Resume 三类边；本计划在其上补「起点/终点显式标注」「触发入口」「允许 N/A 的判定方式」，并对现有四台/处机制逐一过闸。

## 1. 统一评审模板

| 项 | 必须回答 | 判定规则 |
|----|----------|----------|
| 起点 | 谁触发？从哪个节点进？ | 唯一入口；每轮重建的机器必须写明“每轮由 X 触发从入口起跑” |
| 终点 | 哪些状态不可再迁出？ | 列全；可显式再进入的要区分“新实例”与“复活” |
| 回退上一步（Backtrack） | 能否回退？凭什么（保留哪个观察态、无副作用）？会丢什么？ | 是图内真实边才画；不存在则写「不适用 + 原因」，不画虚线凑数 |
| 回退第一步（Reset） | 是丢弃当前实例重新开始吗？清什么（快照/审批态/进度）？谁调用？ | **默认不是图内边**；有持久实例才需要显式外部操作；每轮重建则「不适用」 |
| 中断（Cancel） | 哪些态可中断？中断后不得扩大什么？原因记哪？ | 执行中/有副作用的状态要写明“不可取消，只能报告残留” |
| 恢复（Resume） | 从断点续跑还是从头重来？ | 跨轮持久流程必须回答；每轮重建的机器说明“无需 Resume” |
| 触发入口 | 哪条命令/中间件/工具会调用这条边？ | **无调用者的边不得列入修复项** |

约束（继承 ADR 0215）：

- 执行中（已有副作用）不得回退到执行前；只能走 Partial/Failed 并报告残留。
- 拒绝不是唯一出口，拒绝后必须能修正重试。
- 终态转出只能显式声明（如“重新开始”），不得隐式复活。

## 2. 运行时路由图（ReAct 遇到什么进哪台状态机）

```mermaid
flowchart TD
    U["用户输入（每轮 prompt）"] --> A{"状态机 A：D-ToT 前置检查<br/>瞬时闸门 · 每轮重建<br/>0 LLM / 6s 预算"}

    A -->|"Suspended（S3 追问挂起）"| END1["本轮结束<br/>零 LLM 调用"]
    A -->|"ShortCircuitEcho（purpose）"| END1
    A -->|"Pass / FailOpen"| R["ReAct 循环<br/>唯一 QueryEngine"]

    R -->|"goal_update 工具"| B["状态机 B：Goal 引擎生命周期<br/>IGoalLifecycleMiddleware ×6<br/>按 GoalOperation 迁移"]
    R -->|"删除类工具"| D["状态机 D：DeletionJob<br/>长流程 · 工具域，独立于 ReAct"]

    M["/model（命令域，配置已持久化）"] --> C["诚实模块 HonestyNotice<br/>一次性提示，打印后返回 REPL<br/>不是状态机"]
    C -.->|"方向由下一轮用户输入承接（对话层）"| R
    C -.->|"风险：①②③ 若走下一轮输入<br/>可能命中 D-ToT IsSupplement（待复现）"| A

    classDef ok fill:#e8f5e9,stroke:#2e7d32,color:#1b5e20;
    classDef note fill:#fff3e0,stroke:#ef6c00,color:#e65100;
    class A,R,B,D ok;
    class C note;
    class END1,M note;
```

**读图规则**：实线 = 有真实调用者的边；虚线 = 对话交接/待复现风险，不是状态迁移。A 是每轮重建的闸门（没有跨轮实例，谈“Reset 边”无意义）；B 是持久生命周期，但迁移由中间件直接赋值、转换表未接线；D 是长流程，缺持久化 Resume；C 是一次性提示，不按状态机评审。

## 3. 状态机 A — D-ToT 前置检查（瞬时闸门）

现状证据：`DToTStateMachine.cs:135`（入口 `_graph.Entry`）、`:161-176`（四种终态）、`resources/dtot/state_machine.yml`（8 节点）；`DToTPreCheckMiddleware.cs`（每轮 `TryLoad` → `RunAsync` → Pass/Suspended/ShortCircuitEcho 均 `Save`）。

```mermaid
flowchart TD
    S0["起点 dtot.receive"] -->|"task_signal=task"| S1["dtot.check.history"]
    S0 -->|"task_signal=non_task"| T1["终点 Pass → 进 ReAct"]

    S1 -->|"history_hits > 0"| S2["dtot.verify.completion"]
    S1 -->|"history_hits = 0"| S5["dtot.echo"]

    S2 -->|"fully / partial"| S3["dtot.clarify.intent<br/>user_interaction · 可挂起"]
    S2 -->|"absent"| S5

    S3 -->|"purpose"| S5
    S3 -->|"defect / requirement_change"| S4["dtot.verify.defect"]
    S3 -->|"parse_ok=false"| SF["dtot.clarify.fallback<br/>user_interaction · 可挂起"]

    S4 --> S5
    SF --> S5
    S5 -->|"info_sufficient=true"| DIS["dtot.dispatch"]
    S5 -.->|"info_sufficient=false · 唯一回边，全局 1 次"| S1
    DIS -->|"is_new_task=true / defect / change"| T1
    DIS -->|"intent_kind=purpose"| T2["终点 ShortCircuitEcho → 零 LLM"]

    S3 -.->|"挂起：本轮结束，下一轮续跑"| SU["终态 Suspended"]
    SF -.-> SU

    classDef start fill:#e8f5e9,stroke:#2e7d32,color:#1b5e20;
    classDef terminal fill:#e3f2fd,stroke:#1565c0,color:#0d47a1;
    classDef back fill:#fff3e0,stroke:#ef6c00,color:#e65100;
    class S0 start;
    class T1,T2,SU terminal;
    class S5 back;
```

| 项 | 答案 | 现状 |
|----|------|------|
| 起点 | 每轮用户输入由 `DToTPreCheckMiddleware`（priority 150）触发；默认从 `_graph.Entry` 起跑，仅 S3 挂起快照命中时从挂起节点续跑 | ✅ |
| 终点 | `Pass` / `ShortCircuitEcho` / `Suspended` / `FailOpen` | ✅ |
| 回退上一步 | 能：唯一真实边 `dtot.echo → dtot.check.history`（`info_sufficient=false`，全局仅 1 次；保留已收集的 history 事实）。其余节点无回退边 | ✅（真实边未必多） |
| 回退第一步 | **不适用**：机器每轮从入口重建，新任务输入本就覆盖快照；`DToTStateStore` 只有 `TryLoad/Save`，无“放弃 S3 追问”的显式触发入口。若产品需要该 UX，再单独立项（新增 store 清理 + 触发命令），不预先造 API | N/A（原因已写明） |
| 中断 | 无显式图内中断边：查询取消走 `CancellationToken`，不写快照；`JCC_DTOT=0` 放行；状态机内部异常/超时 fail-open | 🟡 有行为、无显式状态语义 |
| 恢复 | 能：S3/S3 fallback 挂起后下一轮 `clarifyResume`；非任务补充输入 30 分钟内 `IsSupplement` 承接 | ✅ |
| 触发入口 | `DToTPreCheckMiddleware.InvokeAsync`（`resources/profiles/base/query.yaml` → `dtot-precheck-mw`） | — |

## 4. 状态机 B — Goal 状态迁移（生命周期）

现状证据：
- 生产迁移：`GoalStateTransitionMiddleware` 按 `GoalOperation` 直接赋值（`Start→Pursuing`、`Pause→Paused`+`PausedAt`、`Resume→Pursuing`+清 `PausedAt`、`Clear→Unmet`、`MarkCompleted→Achieved`、`MarkUnmet→Unmet`），挂在 `IGoalLifecycleMiddleware` 链（`resources/composition/services/engine.yaml`）。
- `GoalStateTransitions.cs:14-21` 的位掩码转换表 + `CanTransitionTo`/`IsTerminal` **仅被 `GoalStateTransitionsTests` 调用，生产代码零调用**（死表）。

```mermaid
flowchart TD
    S0["起点：GoalOperation.Start"] --> P["Pursuing"]
    P -->|Pause| PA["Paused<br/>记录 PausedAt"]
    PA -->|Resume| P
    P -->|MarkCompleted| ACH["Achieved（终）"]
    P -->|MarkUnmet| UN["Unmet（终）"]
    P -->|预算耗尽| BL["BudgetLimited（终）"]
    PA -->|MarkUnmet| UN
    ACH -->|Start 新目标| P
    UN -->|Start 新目标| P
    BL -->|Start 新目标| P
    P -.->|Clear| UN
    PA -.->|Clear| UN
    ACH -.->|Clear| UN
    UN -.->|Clear| UN
    BL -.->|Clear| UN

    classDef start fill:#e8f5e9,stroke:#2e7d32,color:#1b5e20;
    classDef terminal fill:#e3f2fd,stroke:#1565c0,color:#0d47a1;
    classDef back fill:#fff3e0,stroke:#ef6c00,color:#e65100;
    class S0 start;
    class ACH,UN,BL terminal;
    class PA back;
```

| 项 | 答案 | 现状 |
|----|------|------|
| 起点 | `GoalOperation.Start` → `Pursuing`（`/goal`、`goal_update`、引擎循环均可触发） | ✅ |
| 终点 | `Achieved` / `Unmet` / `BudgetLimited`；可经 `Start` 显式重建，不自动转出 | 🟡 语义有、强制无（转换表未接线） |
| 回退上一步 | 能：`Paused → Pursuing` 经 `GoalOperation.Resume`，清 `PausedAt`，无副作用 | ✅（行为有、无校验） |
| 回退第一步 | **不适用/概念缺口**：Goal 没有“本目标起点”状态；`Clear` 把状态置为 `Unmet`（终态），语义是放弃而非回退原点。若需“同一目标清进度重来”，先定义新操作（候选 B1），确认需求再做 | N/A（需定义才立项） |
| 中断 | `GoalOperation.Pause` → `Paused`；终态不自动迁出 | ✅ |
| 恢复 | `GoalOperation.Resume` 从 `Paused` 续跑，清 `PausedAt` | ✅ |
| 触发入口 | `/goal`（slash）、`goal_update` 工具、引擎循环 → `GoalEngine.Commands` | — |

**修复项 B1（P1）**：把转换表接进生产。实施取证发现命令路径在调用生命周期管线**之前**就已直接赋值（管线里看到的已是新状态，无法校验旧态），因此校验落在 `GoalEngine.Commands` 写入前：新增 `GoalStateTransitions.Transit(state, target, trigger)`，10 处命令赋值全部改为经它执行，非法迁移抛 `InvalidOperationException` 并保持原状态。「重置同目标进度」需求已确认，由 [TASK284](../../implemented/task/TASK284-同一目标进度重置.md) 落地（`GoalOperation.Reset` + `/goal reset`，`Transit` 改为按语义操作查表）。

## 5. 状态机 C — 诚实模块（不是状态机，一次性提示 + 对话层交接）

现状证据：`HonestyNotice.cs:27` 打印三选项；调用点 `ModelCommand.cs:391`（`/model` 已写配置之后）；无代码消费者；TASK083 设计为「只读清单，不改配置以外任何状态；提示后等待用户决定」；`goal_driven.yml:13` 要求切换模型/目标时先复述再等确认。

**不套用状态机模板，原因**：没有跨轮持久状态（不记“待确认”）、没有真实状态迁移、没有代码调用者；方向由用户下一轮发言 + 提示词承接。强行建模就会发明状态（假状态机）。

```mermaid
flowchart LR
    S0["/model 切换成功<br/>（配置已持久化）"] --> N["打印目标 + 未完成项 + 三选项"]
    N --> W["返回 REPL<br/>等待用户下一轮输入"]
    W --> R["下一轮输入 → ReAct<br/>（goal_driven 约束先确认方向）"]

    classDef start fill:#e8f5e9,stroke:#2e7d32,color:#1b5e20;
    classDef note fill:#fff3e0,stroke:#ef6c00,color:#e65100;
    class S0 start;
    class N,W note;
```

| 问题 | 回答 |
|------|------|
| 是否需要状态机 | 否（一次性提示，无跨轮状态） |
| 回退上一步 | 不适用：无可恢复的中间状态；“重看”= 再次读取目标/清单 |
| 回退第一步 | **不适用且不应实现**：回到 `/model` 前需回滚已持久化模型配置，与 TASK083「只读清单」冲突 |
| 中断/恢复 | 用户不答即留在 REPL（无自动执行）；下次发言自然恢复（对话层，无代码保证） |

**已复现的风险（2026-12-16 真机）**：用户按提示回「① 继续上述目标」时，若上一轮快照含 `task_description`、在 30 分钟窗口内、该句被判为非任务，则命中 `DToTStateMachine.IsSupplement` → 强制 `task_signal=task` 并拼进任务描述，绕过“方向确认”再走一轮 S1/S2/S3。真机隔离目录两轮 `-p` 已打出 `[DTOT-SUPPLEMENT] 承接上一轮快照并追加补充要求`，快照 `task_description` 变为「实现登录功能\n补充要求: ① 继续上述目标」。**已由 TASK285 定向放行修复**（关键词目录新增方向确认前缀/短语，`DToTDirectionChoice` 在 `IsSupplement` 前放行并保留原任务描述，真机复验通过）。

**待决策（决定第 5 节是否还有代码任务）**：

- **方案 A（推荐，保持现状语义）**：维持对话层交接，只做 **C3 提示词消歧** + 真机复现上述撞车；不新增状态机。
- **方案 B（升级为代码级 pending 状态）**：新增“待确认方向”持久状态 + 下一轮输入拦截中间件（不是 `ask_user_question`——它是 ReAct 内模型工具，`/model` 命令上下文无法调用）；需定恢复入口与超时策略，工作量与风险都要重估。

**修复项 C3（P0，提示词）**：消歧 `goal_driven.yml` 与 `proactive.yml`。实际冲突点：`goal_driven.yml:9`「每次开始工作前，先反问用户：这次的目标是什么？……等待用户回答」（及 `:13` 切换模型/目标先确认）对 `proactive.yml:55-58`「Level 1-2 禁止交互 / 禁止主动询问是否继续」。把“必须协商”写成可判定条件（切换模型/目标、不可逆操作、目标模糊、历史命中已实现），其余保持自主。

**可选项 C2（P2，仅文案）**：只把 `HonestyNotice.cs:27` 提示语迁到文案目录；**不动** `HonestyNotice.Parse`——它解析 `resources/honesty/checklist.yaml`，不属于 `PromptResourceLoader` 的提示词目录。

## 6. 状态机 D — DeletionJob（长流程）

现状证据：`DeletionJob.cs:184-205`（`MarkBackToPreview` 允许 `AwaitingApproval / AwaitingSelfConfirm / Rejected → Preview`；`MarkCancelled` 禁 `Executing/Verified/Partial/Failed/Cancelled/Expired`；`MarkExpired` 仅 `AwaitingApproval`）；`MarkRejected` 允许 `Evaluated / AwaitingApproval`。

```mermaid
flowchart TD
    S0["起点 Create() → Draft"] --> E["Evaluated"]
    E --> PV["Preview"]
    E --> AA["AwaitingApproval"]
    E --> AS["AwaitingSelfConfirm"]
    PV --> AA
    AA --> AP["Approved"]
    AS --> AP
    AP --> EX["Executing（唯一可删除的状态）"]
    EX --> V["Verified（终）"]
    EX --> PT["Partial（终）"]
    EX --> F["Failed（终）"]
    E --> RJ["Rejected（非终态）"]
    AA --> RJ
    AA --> XP["Expired（终）"]
    AA --> CN["Cancelled（终）"]
    AS --> CN
    E --> CN
    PV --> CN
    RJ --> CN
    AA -.->|"回退上一步：MarkBackToPreview"| PV
    AS -.->|"回退上一步：MarkBackToPreview"| PV
    RJ -.->|"回退上一步：MarkBackToPreview"| PV
    EX -.->|"中断：Executing 不可取消，只能 Partial/Failed 报残留"| PT

    classDef start fill:#e8f5e9,stroke:#2e7d32,color:#1b5e20;
    classDef terminal fill:#e3f2fd,stroke:#1565c0,color:#0d47a1;
    classDef back fill:#fff3e0,stroke:#ef6c00,color:#e65100;
    class S0 start;
    class V,PT,F,XP,CN terminal;
    class RJ,AA,AS back;
```

| 项 | 答案 | 现状 |
|----|------|------|
| 起点 | `Create()` → `Draft` | ✅ |
| 终点 | `Verified` / `Partial` / `Failed` / `Cancelled` / `Expired`（`Rejected` 可回 Preview 或转 Cancelled，不是终态） | ✅ |
| 回退上一步 | 能：`AwaitingApproval / AwaitingSelfConfirm / Rejected → Preview`（`MarkBackToPreview`，只读复核，无副作用） | ✅ |
| 回退第一步 | **不适用**：没有 `ResetToDraft`；回到 `Draft` 等价 `Create()` 新建作业（Plan 不可变）。拒绝后重新复核一步 `MarkBackToPreview` 已覆盖，不新增 API | N/A（原因已写明） |
| 中断 | 执行前非终态可 `MarkCancelled`；`Executing` 不可取消，只能 `Partial` / `Failed` 报告残留 | ✅ |
| 恢复 | 无持久化 Resume（下次调用新建作业） | ❌ 留 TASK257 阶段三 |
| 触发入口 | 删除类工具 handler → `DeletionJob` | — |

## 7. 任务清单（按依赖顺序）

| # | 任务 | 落点 | 依赖 | 优先级 |
|---|------|------|------|--------|
| 1 | ADR 0215 增补「起点/终点/触发入口/回退 N/A 判定」模板 | `docs/proposed/adr/architecture/0215-...md` | — | P0 |
| 2 | C3 提示词消歧：`goal_driven` 与 `proactive` 的协商条件（含 `goal_driven:9`） | `resources/prompts/sections/domain/goal_driven.yml`、`workflow/proactive.yml` | 无 | P0 |
| 3 | 真机复现：回「① 继续上述目标」是否被 D-ToT `IsSupplement` 吞作任务补充 | 仅真机验证，先不改代码 | 无 | P0（调查） |
| 4 | B1：Goal 迁移接入转换表校验（或确认需求后新增 `GoalOperation.Reset` + `/goal reset`） | `GoalStateTransitions.cs` + `GoalEngine.Commands.cs` + 单测 | 已由 TASK284 落地（Reset + `/goal reset`） | P1 |
| 5 | C2（可选）：提示语迁文案目录，不碰 checklist 解析器 | `HonestyNotice.cs` + `resources/honesty/notice.yml` | 2 | P2 ✅ TASK285 |
| 6 | 方案 B（条件项）：若第 3 项复现且影响使用，设计“待确认方向”持久状态 + 下一轮拦截中间件 | 新中间件 + 持久状态 + 单测 | 2、3 | ✅ TASK285 采用定向放行（复用关键词表 + `DToTDirectionChoice`，不新增中间件） |

**不立项（不是遗漏，是结论）**：A1（D-ToT 无持久实例可 Reset，无触发入口）；D1（`ResetToDraft` 与 `Create()`/`MarkBackToPreview` 重复）；C1 按原描述的 `ask_user_question` 方案（命令上下文不可调用）；诚实模块状态机化（无跨轮状态，强行建模=假状态机）。

## 8. 四列验收表

> 本表是**计划**，后两列按实施进度回填；未真机验收前不得宣称完成（ADR 0080/0185）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| ADR 0215 增补模板（允许 N/A + 原因、Reset 属实例操作、边须有调用者） | 本计划 §1 + 所有新状态机评审 | ✅ 已改 `0215-...md` | ✅ 文档已落盘待评审 |
| 协商条件消歧（C3） | `goal_driven.yml` / `proactive.yml` 真机 `jcc prompt` 输出 | ✅ 已改两段 + 快照 | ✅ 真机 `jcc prompt --section goal_driven/proactive` 输出新口径；Brain.Prompts 232 通过 |
| IsSupplement 撞车复现 | `① 继续上述目标` 真机走查 `[DTOT-SUPPLEMENT]` 日志 | ✅ 已复现 | ✅ 真机打出 `[DTOT-SUPPLEMENT]` 且快照被追加“补充要求”；修复方案待决策 |
| Goal 迁移校验（B1，校验部分） | `GoalStateTransitions.Transit` 被 `GoalEngine.Commands` 10 处调用 | ✅ 已实现 | ✅ Clock 538 通过（含 Transit 合法/非法新测） |
| 文案迁目录（C2，可选） | 标题/方向提示/三选项由 `resources/honesty/notice.yml` 渲染 | ✅ 已实现（`HonestyNoticeText`，TASK285） | ✅ 真机 TUI 宿主入口 `/model gpt-4o-mini` 输出标题、目标与「请确认方向：① 继续上述目标 ② 换一个目标 ③ 暂不处理。确认前不会动手。」 |
| 方案 B（若决策实施） | 待确认方向状态 / 定向放行 | ✅ 定向放行已实现（`DToTDirectionChoice` + 快照保留，TASK285） | ✅ 真机两轮 `-p` 输出 `[DTOT-DIRECTION] 方向确认输入（非任务补充）→ 保留上下文直接放行`，`task_description` 保持「实现登录功能」，`s3Turns=0` |

## 9. 真机验收场景（ADR 0080）

| # | 场景 | 操作 | 期望 |
|---|------|------|------|
| 1 | 诚实提示后输入① | `/model` 切换 → 回「① 继续上述目标」 | 观察是否出现 `[DTOT-SUPPLEMENT]`；方向确认不应被吞成任务补充 |
| 2 | 提示词消歧 | `jcc prompt` 对比消歧前后 `goal_driven` / `proactive` | 两段不再给出相反的“问不问”指令 |
| 3 | Goal 回退上一步 | `Pause` 后 `Resume` | `Paused → Pursuing`，`PausedAt` 清空 |
| 4 | Goal 迁移校验（若实现 B1） | 非法迁移（如 `Achieved → Paused`） | 被校验拦截并报明确原因 |
| 5 | 删除回退上一步 | 拒绝删除 → `MarkBackToPreview` → dry_run | 回到 Preview 复核，不扩大副作用 |
| 6 | 删除中断 | `AwaitingApproval` 时 `MarkCancelled` | 不得进入 `Executing`，审计记 `Cancelled` |

## 10. 排除项

- 不新造“大一统状态机”把 A/B/C/D 合并——触发条件、预算、生命周期不同（D-ToT 每轮 6s，DeletionJob 长流程）。
- 不为对称补边：无观察态可回、无调用者、每轮重建的 Reset，一律写“不适用 + 原因”，不画虚线、不加空 API。
- 不在本计划实现 DeletionJob 的持久化 Resume（TASK257 阶段三）。
- 不修改 D-ToT 的确定性内核（S0-S5 谓词与 handler 派发）；无触发入口的 Reset 边不新增。
- 不把“回退第一步”做成绕过转换表的隐式复活；终态转出只能显式操作并留原因。

## 11. 实施记录（2026-12-16）

- **改号**：`TASK281`/`TASK282` 已被 `docs/implemented/task/` 真实用户走查占用；本计划改号 `TASK283`（`Verify-TaskNumbering.py` 通过：276 份任务文档）。
- **ADR 0215**：§1 改为「必须回答、允许不适用 + 原因」评审表；Reset 定义为实例操作非图内边；禁止项补「为对称补边 / 转换表只在纸面」；§4 验收补「生产校验必须接在真实调用路径」。
- **C3 提示词消歧**：`goal_driven.yml` 明确「用户已明确说出目标时直接执行，不必反问」，并列出必须协商的四类条件；`proactive.yml` 的「偏向行动 / Level 1-2 / 信息模糊」三处改为与 `goal_driven` 同一口径（实现细节模糊自主，目标模糊先确认）。`system_prompt_sections.txt` 快照已同步。
- **B1 校验落地**：`GoalStateTransitions.Transit(state, target, trigger)` 成为唯一写入入口；`GoalEngine.Commands.cs` 的 10 处 `_run.State.Status = ...` 全部改走它（校验在命令写入前执行——命令路径在调用管线前已改状态，中间件层看不到旧状态）。`GoalStateTransitionsTests` 新增合法/非法迁移 8 例。
- **真机证据**：
  - `jcc prompt --section goal_driven` 输出含「用户已经明确说出要做什么时，直接按该目标执行，不必再反问」「只有以下情况必须先协商再动手…」；`--section proactive` 输出「Level 1-2 默认自主…按目标驱动规则先协商」。
  - 隔离目录 `JCC_DTOT=1 JCC_DTOT_STATE_DIR=.workbuddy/tmp_dtot_repro` 两轮 `-p`：第一轮 `实现登录功能` 落快照；第二轮 `① 继续上述目标` 日志依次 `[DTOT-RESUME] 命中快照: dtot.dispatch` → `[DTOT-SUPPLEMENT] 承接上一轮快照并追加补充要求` → `[DTOT-S2] 完成度=Fully...` → `[DTOT-S3] 追问已输出`；快照 `task_description` 变为「实现登录功能\n补充要求: ① 继续上述目标」。撞车确认。
  - 构建：`dotnet build build/sln/JoinCode.slnx -m:1` → 0 警告 0 错误；`Clock.Tests` 538 通过、`Brain.Prompts.Tests` 232 通过。
- **未做**：C2 文案迁目录（可选）、IsSupplement 撞车修复（待方案决策）；`GoalOperation.Reset` 已由 [TASK284](../../implemented/task/TASK284-同一目标进度重置.md) 补齐。
- **后续收口（2026-12-16，[TASK285](../../implemented/task/TASK285-状态机设计提示词与目标重置真机验收.md)）**：C2 文案迁 `resources/honesty/notice.yml`；IsSupplement 撞车按「方向确认定向放行」修复并真机复验；另将状态机设计规范写入关键词提示词并补齐 `/goal` 持久化与回执体验。

<!-- 🤖 Auto Decision: 待实施后按项目纪律回填（决策/原因/替代方案/验证） -->
