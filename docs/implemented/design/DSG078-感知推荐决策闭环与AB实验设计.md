# DSG078 — 感知推荐、决策记录与 A/B 实验设计

- 状态：implemented（2026-12-22 已由 [TASK339](../task/TASK339-感知推荐决策闭环与AB实验落地.md) 落地 P0/P1/P2）
- 日期：2026-12-22
- 根因：感知事件只有文本投递，缺少结构化推荐选项、决策回填与全链路台账，规则与选项散落在代码里无法审计，也无法做推荐策略 A/B 对比。
- 触发条件：采集或评估感知条件、向模型提交带选项推荐、记录推荐决策/执行结果，或开展感知推荐策略 A/B 实验时适用。
- 有效期：2027-12-22（到期复审；策略或接口变更以新设计为准）
- 关联：[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)（JCC-A 条例，上位法）· [ADR 0199](../adr/architecture/0199-design-philosophy-ai-friendly-parts-yaml-jit-debug-real-machine-first.md)（设计理念）· [ADR 0237](../adr/architecture/0237-explicit-flow-perception-and-unique-model-marker.md) · [ADR 0238](../adr/architecture/0238-llm-filled-intent-perception-vs-machine-perception.md) · [ADR 0240](../adr/architecture/0240-react-action-perception-and-protocol-filter.md) · [DSG073](../../proposed/design/DSG073-感知分级投递与TODO收归系统.md) · [DSG074](../../proposed/design/DSG074-环境推荐与通知状态机.md) · [DSG075](../../proposed/design/DSG075-显式流程感知与状态机设计.md) · [DSG076](../../proposed/design/DSG076-显式流程状态机与ReAct行为接线.md) · [TASK336](../task/TASK336-显式流程状态机深化与开关收口.md)

> 本文记录设计决策与落地对照；当前状态与验收证据以顶部状态与 TASK339 为准。
>
> **落地对照（2026-12-22，详见 [TASK339](../task/TASK339-感知推荐决策闭环与AB实验落地.md)）**：
> - P0/P1/P2 已全部落地：推荐/决策/执行契约与 JSONL 台账（`PerceptionRecommendationModels.cs` / `PerceptionLedger.cs` / `PerceptionDecisionParser.cs`）、唯一入口工厂（`PerceptionRuntimeFactory.cs` + `resources/config/perception/{providers,options,rules,experiments}.yaml`）、条件评估与冲突卡结构化推荐（`EnvironmentPerceptionSource.cs` / `SituationPerceptionSource.cs` / `PerceptionSession.cs`）。
> - A/B 实验采用会话级确定性加权分流（`sha256(experimentId:version:sessionId:salt) % totalWeight`），第一期变量为 `conflict_option_order` 的选项顺序 A/B；报表入口 `jcc perception report --experiment <id> [--format text|json]`（`PerceptionExperimentReport.cs`）。
> - 开关：`PerceptionRecommendations`（默认 false，试点关闭）、`PerceptionLedger`（默认 true）、`PerceptionExperiments`（默认 false）；目录门禁 `Verify-PerceptionCatalog.py` 已接入 `ci-architecture.yml`，真机验收脚本 `Verify-PerceptionDecisionFlow.py` 本地执行并保留原始证据。

## 0. 结论摘要

1. **当前版本不满足你这次提出的完整要求。** 现在已有的是“多源事实采集 + 若干显式状态机 + 三级投递 + 意图文本协议”，缺少的是“统一推荐对象、结构化选项、决策记录、条件/投递/执行全链路台账、A/B 分组与观察、唯一装配入口”。`SITUATION_INTENT:` 只是意图自报协议，不能当作通用感知决策协议。
2. **你的要求方向合理，但需要四处收紧，否则会做成噪音源：**
   - 不是所有感知都要 AI 填决策。只有带可行动选项的推荐才要求记录决策；纯事实/advisory 允许不回应，主机记 `Ignored`/`NoDecision`。
   - “必须做决策”应定义为“系统必须得到一个可归类的决策结果（含忽略、拒绝、超时、未决策）”，而不是“AI 必须服从推荐”。AI 不听是合法数据，不是故障。
   - “是否执行”必须拆成漏斗：条件达标 → 是否可推荐 → 是否已投递 → AI 选择什么 → 是否观察到执行 → 审核结果。一个 `executed` 布尔会掩盖事实。
   - A/B 变量只能是推荐策略（阈值、选项顺序、措辞、提醒频率），不能是安全硬保护；“没有决策/没有执行”本身就是实验结果。
3. **值得落地，但应分期。** 先做 P0（修 JCC-A 合规点 + 可选字段 + 台账 + 冲突卡首个决策试点），再做 P1（唯一入口工厂 + YAML provider 目录 + 条件评估记录），最后做 P2（A/B 实验分配与报表）。不要一上来建实验平台大而全。
4. **作用域要定清楚。** 感知状态分机器级、会话级、查询级三层：环境锚点已在同会话 `meta.json` 持久化（跨电脑能发现 `Switched`），但推荐决策、实验分组、历史记录目前不在会话级；要让“同一会话换电脑仍可感知、同组实验不漂移”，这三类状态必须按 `sessionId` 持久化/关联。

## 1. 现状审计

### 1.1 已经具备的能力

| 能力 | 现状载体 | 证据/限制 |
|---|---|---|
| 多源并行采集与降级 | `PerceptionSession`（`brain_query/query2/token_budget/perception/core`）聚合 `IPerceptionSource`，单源超时 + 总预算 + `UnavailableSources` | 已是统一收口点，但源由 `QueryEngine` 手工拼装 |
| 三级投递 | `PerceptionEventSeverity`：`Advisory` / `MustNotify` / `MustDeliver`，收尾前必达回灌 | 只有优先级，没有“推荐—选项—决策”结构 |
| 显式流程状态机 | `SituationMachines.cs` 的意图/OS/项目/Git/会话环境机器，环境轮次/投递/通知门控机器，已登记 `resources/jcca/state_machines.yaml` | 机器事实与 LLM 语义已按 ADR 0238 分离 |
| ReAct 行为观察 | `IActionPerceptionSource` + `SituationPerceptionSource`：工具调用开始/完成、直接回复；收尾做清理与审核 | 只观察“行为是否发生”，没有把行为与某条推荐/某个选项关联 |
| 环境规则配置 | `resources/config/runtime_events.yml`（v3 触发原语）、`flags.yaml`（`Perception`、`SituationPerception`） | 阈值仍有部分 `static readonly`，行为开关边界有缺口 |
| 会话环境锚点 | `QueryEngine.AddSituationPerceptionSourceAsync` 读/写 `SessionInfo.EnvironmentHost/WorkingDirectory/Signature`，查询期间还会做 `AppendRuntimeSwitchIfNeeded` | 换电脑同一会话可感知 `Switched`；锚点外状态未会话化 |

### 1.2 对本次五项要求的满足度

| 要求 | 当前版本 | 缺口 |
|---|---|---|
| 综合功能、分层给 AI 推荐 | **部分满足**。多源采集、严重级、首轮/步进/收尾注入已存在 | 源与“推荐”混在一起；没有 `事实 → 条件评估 → 推荐 → 投递 → 决策 → 执行观察` 的分层模型，没有稳定 `recommendationId/ruleId/ruleVersion` |
| ReAct 期间推荐必须决策，决策提供若干选项 | **基本不满足**。只有 `SITUATION_INTENT: relevant=...; precondition=...; intent=...` 单协议；环境冲突卡里的 `inspect_diff/inspect_conflict/stash_local/continue_guarded` 只是文本预设 | 没有通用选项模型、选项校验、决策解析、非法选项处理、按推荐粒度的决策状态机，也没有“忽略/拒绝/超时”分类 |
| 观察决策形成 A/B 实验数据 | **不满足** | 没有实验配置、会话级稳定分组、曝光/决策/执行/成本事件、指标与报表入口 |
| 维护时只有一个入口（工厂模式） | **不满足**。`QueryEngine.CreatePerceptionSessionAsync` 先取 DI 的 `IEnumerable<IPerceptionSource>`，再依次调用 `AddEnvironmentPerceptionSourceAsync`、`AddSituationPerceptionSourceAsync`，再手写 `if (LongTaskPumpEnabled) sourceList.Add(new ...)` 和 `AddToolTaskWatchdogSource` | 装配知识散在查询引擎；源顺序、超时、预算、去重、依赖关系不在一处声明；没有工厂/管线接口 |
| 每个感知条件“是否达标、达标后是否执行”可记录 | **仅部分可查**。`Diag.WriteLine` 有零散日志，`EventId` 做过去重，状态机有内存状态 | 没有 append-only 台账，无法按会话/规则/推荐查询“评估结果、是否投递、是否被选中、是否观察到执行、审核是否通过” |

### 1.3 刚写的代码相对 JCC-A 的优化点

以下是按 ADR 0241 逐条核对后的真实问题，建议 P0 先处理：

| 位置 | 事实 | 对应条文 | 建议 |
|---|---|---|---|
| `perception/core/SituationIntentProtocolFilter.cs` | 自建 `FilterMode` 枚举 + 手写 `switch` 做逐字符状态迁移，既不是 `[FsmStateMachine]`，也不是 `StateMachine<TState>` 或 `ActorFsm`，且未登记 `state_machines.yaml` | 第十六、十七条【流程须状态机化】【状态机的实现方式】 | 改为 `StateMachine<ProtocolFilterState>` 显式迁移表（或生成器）并登记；若评审认定它只是词法缓冲而非流程，也必须去掉“隐式多状态拼接”的表述与结构，保留可断言的迁移测试 |
| `QueryEngine.Iteration.cs` / `QueryEngine.PublishCompletion` | 流式与非流式都无条件构造/调用协议过滤器；即使 `SituationPerception` 关闭，用户输出里的 `SITUATION_INTENT:` 行仍会被剥掉 | 第十三条【行为必须有开关】 | 过滤器构造与 `Strip` 都受 `Perception && SituationPerception`（或新协议专属开关）控制；关闭时纯透传，补开关切换真机用例 |
| `BrainParts.ResolvePreprocessChainAsync` | 用 `foreach` + 多个 `if` 统计 `enabled-when` 节点，仍是散装清单组装 | 第十四条【装配用 LINQ 链式】 | 改成 LINQ 链（`Where(...).Select(检查开关).ToArray()` 后计数），保留 fail-closed 语义 |
| `PerceptionSession` | `SourceTimeout/TotalBudget/ReNotifyInterval/WarningThreshold/MaxHandles/MaxEventChars` 是 `static readonly`，与刚改为每次读取的 `SituationPerceptionSource.EventBudget` 口径不一致 | 第十二条【可配置项入 YAML】、运行期生效一致性 | 统一为每次读取或构造会话时读取；若必须进程内固定，在文档写明理由，不要两种口径混用 |
| `SituationPerceptionSourceTests` | 用 `string.Join("_", "JCC", "PARAM", ...)` 拼出环境变量名，绕过目录扫描 | 测试应守契约，不应靠绕过门禁 | 测试用公开的参数目录解析 API，或正式登记测试用 env 名；不要以隐藏字符串规避门禁 |
| `modules/abstractions/infrastructure/Infrastructure.csproj` | 按 `layers.yaml` 的 `domain_in: [abstractions]` 整项目归 L0 契约层，但新增的 `Situation*` 状态机、探针与 `environment` 规则是核心/基础设施逻辑，不是契约 | 第八条【五层划分】、第十一条【禁止跨层抄近路】 | 需要评审：要么把感知核心状态机与探针迁到 L1/L3 项目并经 L0 契约反转；要么加显式 `overrides` 写清理由，同时检查 `Brain.Query` 的依赖方向。此项改动面大，不放进 P0 |
| `Verify-SituationReactFlow.py` / `Verify-SituationHostSwitch.py` | 是本地真机证据脚本，未接入 `ci-architecture.yml` | 第二十九条【门禁即防线】 | 至少在 TASK 文档写明本地执行命令与未入 CI 原因；若脚本稳定，再接入独立校验 job，不塞进 `ci-build.yml` |

> 说明：`Verify-JccaRegulation.py` 的结构检查当前通过，不代表上述语义层问题不存在——门禁查的是登记、归层、锁和引用，不会判断“一个类是不是伪状态机”。

## 2. 设计理念重构：感知是推荐管线，不是提示词拼接

### 2.1 一句话定义

**感知是系统在 ReAct 决策点向 AI（以及必要时向人）提交的、带证据与选项的可审计推荐；系统负责“何时看见、看见什么、可选什么、结果如何”，AI 负责“听不听、选哪个”。**

由此推出五条分离原则：

1. **机器事实与 LLM 语义分离**（延续 ADR 0238）：OS/Python/PowerShell/Git/项目语言/会话切换/后台任务等由探针确定性采集；相关性、意图、选项选择由 LLM 表达。不得让 LLM 伪造机器事实，也不得让机器替 LLM 宣称“我理解了”。
2. **条件评估与推荐生成分离**：规则先产出 `Met / NotMet / Unknown` + 原因码 + 证据；只有策略决定需要行动时才生成推荐卡。无行动的发现只作为事实投影，不制造“假选项”。
3. **推荐与决策分离**：推荐是系统提案，决策是 AI 的选择。选项必须来自登记目录，有稳定 ID、标签、风险级别、是否允许忽略；AI 可以选择、拒绝、忽略或超时，未决策也是合法结果。
4. **决策与执行分离**：AI 说选了 `inspect_diff` 不等于工具真的跑了；主机通过 `IActionPerceptionSource` 观察真实工具调用/直接回复，并把执行结果回填到同一条推荐记录，最后做清理与审核。
5. **运行与实验分离**：每条推荐带 `ruleId + ruleVersion + strategyVariant`；实验只改变策略参数并记录曝光与结果，不改变安全守卫，也不静默改变用户可见的安全提示。

### 2.2 五层管线（建议模型）

```
L0 事实探针层      OS / 项目 / Git / 会话环境 / 环境事件 / 后台任务 / 通知 / 看门狗
        ↓  产出 Fact（确定性、可缓存、带 observedAt/ttl，不调 LLM）
L1 条件评估层      YAML 规则 + 纯函数/状态机评估 → ConditionEvaluation（Met/NotMet/Unknown + reasonCode + evidence）
        ↓
L2 推荐合成层      策略把评估结果映射为 Recommendation（规则 ID、选项、默认项、能否忽略、优先级、过期时间、实验分组）
        ↓  去重、排序、预算裁剪
L3 投递与决策层    ReAct 边界注入；暴露选项；解析决策；记录选择/拒绝/忽略/超时；处理 MustDeliver
        ↓
L4 执行观察层      主机观察工具调用/回复/清理/审核，回填 Outcome（未执行、执行中、成功、失败、未观察）
        ↓
L5 台账与实验层    append-only 事件；会话级稳定分组；曝光/决策/执行/成本；离线报表与 A/B 分析
```

与洋葱模型的对应关系（按 JCC-A 第八条）：

| 层 | 放置内容 | 建议归层 |
|---|---|---|
| 契约 | `PerceptionFact`、`ConditionEvaluation`、`Recommendation`、`RecommendationOption`、`PerceptionDecision`、`PerceptionExecution`、`IPerceptionProvider`、`IPerceptionLedger`、`IExperimentAssigner` | L0 |
| 核心 | 条件评估器、推荐去重/预算策略、推荐生命周期与决策状态机、纯逻辑选项校验 | L1 |
| 应用 | `PerceptionRuntime` 编排、`QueryEngine` 接入、`PerceptionSession` 兼容投影 | L2 |
| 基础设施 | OS/Git/环境探针、YAML 规则加载、JSONL 台账写入、确定性哈希分流 | L3 |
| 宿主/组合根 | `services/*.yaml` + `perception-providers.yaml` 装配工厂；`QueryEngine` 只收一个接口 | L4 |

> 现有 `Situation*` 放在 `modules/abstractions/infrastructure` 项目内，按现行规则归 L0；这与“L0 只放契约”存在张力。短期不因此阻塞功能，P1 再决定“迁项目 + 契约反转”或“显式 override + 记录理由”，不能一直含糊。
>
> 独立进程实时感知（ADR 0244）：L0 增加 `jccperception.exe` 只读 watch 探针（文件/进程/Git），L1 以 `daemon.watches_active` 规则输出 watch 达标/未达标评估，L3 以 `MustDeliver` 事件经感知工厂注入；AI 通过 `jcc perception watch add|list|remove` 投递/清理任务，条件与结果同样落台账。

### 2.3 作用域模型：机器 / 会话 / 查询

这是“同一会话从一台电脑切到另一台电脑”的关键，也是 A/B 数据可信的前提。

| 作用域 | 放什么 | 存哪 | 换电脑后的行为 |
|---|---|---|---|
| 机器级 `Host` | Python/PowerShell/Git 版本、OS、cwd、本机工具链 | 每台电脑现场探测，不跨机复制 | 重新探测；与上一锚点比对发现 `Switched` |
| 会话级 `Session` | 环境锚点、未关闭的推荐/决策、实验分组、`sessionId` 关联的台账索引 | 会话 `meta.json` 或会话级台账（按 `sessionId` 键） | 同一会话读到同一锚点和同一实验组；发现环境变化并投递 `Switched` 推荐 |
| 查询级 `Query` | 本轮迭代号、单源超时/预算、采集快照、轮内去重 | 内存（查询结束回收） | 不跨机复制；每次查询重新采集 |

当前实现里环境锚点已经按会话持久化（好），但 `PerceptionSession`、`SituationPerceptionSource`、`EnvironmentPerceptionSource` 的 `_seenIds`、`_machines` 都是查询级；实验分组与推荐决策没有会话级载体。目标设计中，**机器事实可以每次重采，会话状态不能随查询蒸发**。

## 3. 目标数据结构（建议契约）

所有“标记”必须唯一、可校验：规则 ID、选项 ID、事件类型、实验 ID 一律来自 YAML 目录 + 生成的强类型常量（或登记校验门禁），禁止 LLM 输出或业务代码自由拼字符串决定行为。

### 3.1 事实与条件评估

```text
PerceptionFact
  factId, factType, scope(Host|Session|Query), subjectKey,
  summary, evidenceRefs[], observedAt, expiresAt, sourceId
```

```text
ConditionEvaluationRecord
  evaluationId, queryId, sessionId, ruleId, ruleVersion,
  subjectKey, status(Met|NotMet|Unknown), reasonCode,
  evidenceRefs[], eligible(bool), suppressedReason?,
  evaluatedAt
```

要点：

- `Unknown` 必须与 `NotMet` 分开：探测超时/权限不足是“未知”，不能当作“条件不满足”；消费方按降级处理并在审核里可见。
- `eligible` 表示“规则上允许生成推荐”；是否真的投递由后面的投递层决定（预算、去重、频率、开关）。
- 记录不是每步全量刷屏：默认只记“首次评估、状态变化、投递、决策、执行、关闭”；需要审计时用参数 `PerceptionLedger.Mode=full` 记录每次评估。

### 3.2 推荐与选项

```text
Recommendation
  recommendationId      // 由 ruleId + sessionId/queryId + subjectKey + 时间窗稳定生成
  ruleId, ruleVersion
  layer(Fact|Advisory|Actionable|SafetyGuard)
  severity(Advisory|MustNotify|MustDeliver)
  title, body
  options[RecommendationOption]   // 可空：纯事实/advisory 不要求选择
  defaultOptionId?
  allowIgnore(bool)               // 默认 true
  requireDecision(bool)           // 仅 Actionable 可为 true
  decisionDeadlineMs?
  expiresAt?
  experiment(ExperimentExposure?)
```

```text
RecommendationOption
  optionId        // 目录 key，例如 inspect_diff / stash_local / continue_guarded / defer / ignore
  label, description
  risk(ReadOnly|Mutating|HighRisk)
  actionHint?     // 只是提示，不是命令
```

例如现有“git 工作区与其他分支重叠”的冲突卡应从纯文本预设升级为第一条真实推荐：

| optionId | 含义 | 风险 |
|---|---|---|
| `inspect_diff` | 先看当前分支差异 | ReadOnly |
| `inspect_conflict` | 定位冲突文件与提交 | ReadOnly |
| `stash_local` | 暂存本地修改后再继续 | Mutating |
| `continue_guarded` | 保持现状，写前继续走守卫 | ReadOnly |
| `ignore` | 本轮忽略该推荐 | None |

### 3.3 决策与执行记录

```text
PerceptionDecisionRecord
  decisionId, recommendationId, queryId, sessionId,
  decisionKind(Chosen|Declined|Ignored|NoDecision|Expired|Invalid)
  chosenOptionId?, rationale?, protocolVersion,
  decidedAt, latencyMs
```

```text
PerceptionExecutionRecord
  recommendationId, decisionId,
  executionKind(NotStarted|ToolCallsObserved|DirectReply|NoActionObserved)
  toolCalls[], failedToolCalls,
  outcome(Succeeded|Failed|NotObserved|NotApplicable)
  cleanupNote, reviewPassed, reviewNote, finishedAt
```

决策协议建议（按行、低歧义、可流式剥离）：

```text
PERCEPTION_DECISION: rec=<shortId>; choice=<optionId|ignore|decline>; note=<可选，单行>
```

- 合法的 `choice` 只能是该推荐暴露的选项 ID、`ignore` 或 `decline`；其余记 `Invalid`，不执行任何动作，并把原值脱敏后入台账。
- 每个推荐一行；同一推荐重复填写以首次合法值为准，后续标记 `Duplicate`。
- 缺失决策不阻断任务：若 `requireDecision=true`，收尾记 `NoDecision`；是否允许一次提醒由 `ReminderPolicy` 配置，且有最大回灌轮数（沿用现有 `MaxPerceptionMustDeliverRounds` 思路），禁止无限追问。
- `SITUATION_INTENT:` 作为旧协议保留开关兼容；新推荐统一走 `PERCEPTION_DECISION:`。流式过滤器仅在对应协议开关开启时剥离协议行，关闭时原样透传。

### 3.4 状态机与登记

按 JCC-A 第十六、十七条，只给真正有生命周期的东西上状态机，不给纯函数硬套 FSM：

| 流程 | 机制 | 说明 |
|---|---|---|
| 单条推荐生命周期 `PerceptionRecommendationMachine` | `[FsmStateMachine]` 生成器，登记 `state_machines.yaml` | `Created → Eligible → Exposed → Decided / Ignored / Expired → ActionObserved → Reviewed / Closed`；`Suppressed` 旁路终态；非法迁移拒绝并记日志 |
| 协议行过滤器 `PerceptionProtocolFilter` | `StateMachine<TState>` 显式迁移表或生成器，登记册 | 替代当前手写 `FilterMode` + `switch`；状态集合与迁移表可测试 |
| 条件评估 | 纯函数 + `ConditionEvaluationRecord` | 无生命周期，不上 FSM（避免形式主义） |
| 实验分流 | 纯函数 `DeterministicAssigner` | 同输入恒定输出，无状态迁移 |
| 现有意图/OS/项目/Git/环境机器 | 保持现状 | 已登记且已有真机证据，不推倒重来 |

推荐生命周期与现有意图机器的关系：意图感知继续管“人类意图的相关性/前置/行为/清理/审核”；新推荐机器管“一条推荐从生成到关闭”。两者通过 `recommendationId` 和 `sessionId/queryId` 关联，不互相吞并状态。

## 4. 唯一入口与工厂模式

### 4.1 入口形状

建议新增：

```text
IPerceptionRuntimeFactory
  CreateAsync(PerceptionSessionContext ctx, CancellationToken ct) -> IPerceptionRuntime

IPerceptionRuntime
  CollectAsync(PerceptionCollectPoint point, CancellationToken ct) -> PerceptionTurn
  Consume(PerceptionTurn turn, ConsumeMode mode) -> string   // 渲染给 LLM 的文本/卡片
  ObserveModelOutput(string? content)                        // 解析决策，写台账
  ObserveAction(action)                                      // 工具调用/回复观察
  FlushForEndAsync(CancellationToken ct)                     // 收尾清理 + 审核 + 必达裁决
  DisposeAsync()
```

- `QueryEngine` 只依赖 `IPerceptionRuntimeFactory`/`IPerceptionRuntime` 两个接口；不再出现 `new EnvironmentPerceptionSource`、`new SituationPerceptionSource`、`new LongTaskPumpSource`，也不再按开关逐段 `sourceList.Add`。
- 工厂内部按 YAML 声明顺序做 LINQ 链式装配：`providers.Where(enabled).OrderBy(order).Select(provider => provider.Create(ctx)).ToArray()`；每个 provider 的开关、超时、规则、选项来自配置，不在工厂写分支。
- 工厂不是上帝类：工厂只做“读声明 → 选 provider → 组装管线”；采集、评估、合成、投递、决策解析、执行观察、台账写入各自由独立组件实现，可通过接口替换/单测。

### 4.2 配置目录（YAML 单一真相）

建议新增资源文件（具体路径可在落地时按现有 `resources/composition/services/*.yaml` 约定微调）：

- `resources/config/perception/providers.yaml`：provider 清单（id、类型、层级、开关 key、顺序、超时、是否首轮、是否收尾必达）。
- `resources/config/perception/rules.yaml`：规则目录（ruleId、版本、条件、严重级、是否生成推荐、选项 ID 列表、`requireDecision`、过期时间）。
- `resources/config/perception/options.yaml`：选项目录（optionId、标签、风险、说明），保证“一个选项只有一个唯一标记”。
- `resources/config/perception/experiments.yaml`：实验声明（见下节）。

新增门禁 `Verify-PerceptionCatalog.py`：校验 ruleId/optionId/experimentId 全局唯一、引用存在、开关在 `flags.yaml` 登记、生成常量与 YAML 一致；与 `Verify-FeatureFlagCatalog.py` 同风格。

### 4.3 开关与新行为

| 开关 key | 默认 | fail_safe | 作用 |
|---|---|---|---|
| 现有 `Perception` | true | true | 感知总开关 |
| 现有 `SituationPerception` | true | true | 显式流程感知与旧意图协议 |
| 建议 `PerceptionRecommendations` | false（试点期） | true | 新推荐卡 + `PERCEPTION_DECISION:` 协议与过滤 |
| 建议 `PerceptionLedger` | true（感知开启时） | true | 条件/投递/决策/执行台账写入；写失败只告警不阻断主任务 |
| 建议 `PerceptionExperiments` | false | true | 实验分流与曝光；关闭时不得随机化、不得改变推荐策略 |

行为开关边界：协议行过滤、选项注入、决策解析、实验分流都必须被各自开关包裹；关闭时系统退回当前行为。台账属于可观测性，失败按“显式告警 + 降级”处理，不按安全 fail-closed 阻断任务；但安全守卫、必达投递、写前保护仍按原 fail-closed 策略，不进入实验。

## 5. A/B 实验数据设计

### 5.1 实验能改什么、不能改什么

- **可以实验**：规则阈值、推荐的呈现顺序/文案、是否附带某个选项、提醒频率/时机、投递预算分配、忽略后的再提示策略。
- **不允许实验**：写前守卫、权限拒绝、安全 fail-closed 判定、MustDeliver 的必达语义（可实验提醒方式，不可实验“是否送达”）。

### 5.2 分组与持久化

- 实验配置：`experimentId`、`hypothesis`、`unit(session)`、`status`、`variants`（权重、策略覆盖快照）、`metrics`、`guardrails`、`startAt/endAt`。
- 分组函数：`sha256(experimentId + ":" + sessionId + ":" + salt) % 10000` 落到权重桶；纯函数，**同会话在任意电脑得到同一组**，无需同步随机数。
- 实验版本固定：每个 `sessionId + experimentId` 首次曝光时写一条 `Assignment` 记录（含 `variant`、`configVersion`、`assignedAt`）；之后会话内即使 YAML 更新，仍按已记录的变体配置执行，除非实验显式停止。
- 曝光单位：一条 `recommendationId` 首次出现在注入文本中即记 `Exposure`；被预算/去重/开关抑制也要记 `Suppressed` 及原因（否则选择偏差无法解释）。

### 5.3 观察事件与指标

统一台账事件（建议 append-only JSONL，按 `sessionId/queryId/recommendationId` 可关联）：

```text
perception.eval       条件是否达标（含 Unknown）
perception.delivered  推荐是否投递（含 Suppressed 原因、选项列表、文本摘要哈希）
perception.assignment 实验分组（首次曝光时写）
perception.decision   Chosen / Declined / Ignored / NoDecision / Expired / Invalid
perception.execution  观察到的工具调用、结果、清理与审核
```

可计算指标分三类：

| 类别 | 示例 | 说明 |
|---|---|---|
| 决策指标 | 决策率、选项分布、忽略率、无决策率、非法协议率、决策延迟 | 证明 AI 是否真的在听、听哪个选项 |
| 执行指标 | 选择后工具执行率、执行成功率、未观察率、审核通过率 | 区分“选了”与“做到” |
| 成本/质量指标 | 额外 ReAct 轮数、注入字符数、token、查询耗时、用户打断/纠正率 | 防止推荐变成注意力税 |

分析入口：先做 CLI `jcc perception report --experiment <id>`（按变体聚合计数与分位数，输出 JSON/表格），不急着做前端看板。样本不足或未决策率高时，报表要显式标“样本不足/不可下结论”。

## 6. 对你五条要求的逐条评估与提案

| 你的要求 | 评价 | 建议落地方式 |
|---|---|---|
| 1. 感知是综合功能、分层给 AI 推荐 | **合理，是核心方向** | 按第 2.2 节五层管线拆；保留 `PerceptionSession` 作为兼容投影层，新逻辑放进管线组件，不把已有 9 个源一次性重写 |
| 2. ReAct 推荐时必须决策、提供若干选项 | **部分合理，需限定** | 仅 `Actionable` 推荐带选项并要求决策记录；`Fact/Advisory` 不要求回复。允许 `ignore/decline`，缺失记 `NoDecision`，不阻塞任务；选项必须来自登记目录并校验 |
| 3. 观察决策形成 A/B 实验数据 | **合理且有价值** | 先建台账与稳定会话分组，再接一个真实实验（例如冲突卡“先解释再建议暂存”vs“直接建议暂存”，或选项顺序），跑 A/B/AAB 真机数据；不要先建平台 |
| 4. 维护只有一个入口（工厂模式） | **合理** | `IPerceptionRuntimeFactory` 单入口 + YAML provider 目录 + LINQ 链式装配；QueryEngine 只持有一个感知接口；同时避免工厂变上帝类 |
| 5. 每个条件达标与是否执行都可记录 | **合理** | 五段漏斗分开记录（评估/投递/决策/执行/审核），默认记状态变化，`full` 模式记全量；证据只存引用与摘要，不存敏感原文 |
| 目标：换电脑同一会话仍可感知 | **现有基础正确，需扩展到会话级状态** | 保持 `meta.json` 环境锚点；把实验分组、未关闭推荐、决策台账也按 `sessionId` 关联；机器探测重采，锚点不覆盖为“无变化” |

### 不建议照做的做法

1. **不要把所有感知事件都变成“必须回答”的协议卡**：会挤占模型注意力、增加无效轮次，还会让“AI 不听话”变成系统错误而不是实验数据。
2. **不要让 LLM 自行编造选项 ID/规则 ID**：模型只能从已暴露选项里选；未知值记 `Invalid`，不触达执行器。
3. **不要把 A/B 随机化放进安全路径**：安全守卫与写保护永远确定性执行。
4. **不要为感知层新建一套状态机框架**：复用 JCC-A 允许的三种机制；纯评估/纯哈希不要硬套状态机。
5. **不要先迁项目再补功能**：`Infrastructure.csproj` 归层问题真实存在，但涉及大量引用；P0 先在现有位置把行为与台账做对，P1 单独立项处理归层。

## 7. 分期实施与验收计划

### P0 — 合规修复 + 台账 + 首个真实推荐试点

1. 修复第 1.3 节前三项：协议过滤器显式状态机/登记与开关门控；`BrainParts` 预处理链计数改 LINQ；`PerceptionSession` 参数读取口径统一。
2. 扩展契约（保持旧字段兼容）：`PerceptionEvent` 增加可选 `RecommendationId/RuleId/RuleVersion/Options/DecisionPolicy`；旧源不填时仍按普通事件投递；新增 `ConditionEvaluationRecord/Recommendation/Decision/Execution` 与 `IPerceptionLedger`。
3. 新增 `PerceptionLedger` 基础设施（append-only JSONL，按会话/查询关联，配置路径与容量上限；写入失败显式告警不阻断）。
4. 把 `git_worktree_overlap` 冲突卡改为第一条结构化推荐（4 个选项 + `ignore`），新增 `PERCEPTION_DECISION:` 解析与开关门控过滤；观察工具调用回填执行记录。
5. 真机脚本 `Verify-PerceptionDecisionFlow.py`（沿用 `Verify-SituationReactFlow.py` 的本地 SSE 驱动方式）至少覆盖：
   - 模型选择合法选项 → 台账有 `delivered/decision(Chosen)/execution`，用户输出无协议行；
   - 模型忽略 → 台账 `NoDecision/Ignored`，任务正常结束；
   - 模型填写非法选项 → 记 `Invalid`，不触发任何执行；
   - 推荐开关关闭 → 不注入、不过滤、不写决策记录；
   - 同一会话切换 host（复用 `Verify-SituationHostSwitch.py` 思路）→ 产生 `Switched` 推荐且分组不变。
6. 门禁：`Verify-JccaRegulation.py`、`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、编号门禁全过；新增状态机同步登记 `state_machines.yaml`。

### P1 — 唯一入口工厂 + YAML 目录 + 全条件评估记录

1. 定义 `IPerceptionRuntimeFactory` / `IPerceptionRuntime`，实现 `PerceptionRuntimeFactory` 与管线组件；`QueryEngine.CreatePerceptionSessionAsync` 改为单入口调用，删除手动 `new` 与分段 `sourceList.Add`。
2. 新增 `providers.yaml`、`rules.yaml`、`options.yaml` 与强类型常量/`Verify-PerceptionCatalog.py`；旧 `IPerceptionSource` 通过适配器注册为 provider，允许并存迁移。
3. 所有现有条件评估（OS/项目/Git/意图/环境/看门狗）接入 `ConditionEvaluationRecord`；按规则生成推荐或纯事实投影。
4. 评审并处理 `Infrastructure.csproj` 归层张力（独立任务，不在本阶段顺手大迁）。
5. 真机：`QueryEngine` 单入口链路 + 各 provider 开关组合 + 台账完整性；报告原始输出。

### P2 — A/B 实验与报表

1. 新增 `experiments.yaml`、确定性分流器、`Assignment/Exposure/Outcome` 台账事件；实验开关默认关闭。
2. 选一个非安全策略做真实 A/B（如冲突卡选项顺序或提醒策略），跑 A/B/AAB 并输出 `jcc perception report` 真实结果；若实验证明无收益或增加成本，按数据下线变体。
3. 产物：TASK 文档四列验收表（基建实现 / 消费点 / 已实现 / 已验收），附真机命令与原样输出；若形成长期规范再落 ADR。

### 验收证据要求（按 JCC-A 第二十五、二十八条）

- 每个阶段必须交付真实 exe/真实链路输出，不以单测替代；单测只守核心规则（状态机非法迁移、选项校验、分流确定性、台账 schema）。
- 若对外宣称“某策略更好”，必须有实验分组、变量、指标、样本数与真实输出；至少 A/B，关键结论补 AAB。
- 任何门禁未接入 CI 的，在 TASK 文档写明本地命令与原因。

## 8. 建议你先拍板的三件事

1. **协议与试点**：是否同意 P0 先用 `PERCEPTION_DECISION:` 单行协议 + `git_worktree_overlap` 冲突卡做首个结构化推荐，旧 `SITUATION_INTENT:` 只做兼容不扩展？
2. **开关默认值**：新协议 `PerceptionRecommendations` 试点期默认关闭（fail_safe=true），是否接受？还是希望默认开启便于立刻收集数据？
3. **实验范围**：第一轮 A/B 选“推荐的选项顺序/文案”还是“投递时机/提醒策略”？前者低风险、只影响推荐呈现；后者直接影响额外轮数与注意力成本，指标更明显。

> 本文只写设计与评估，本轮未改生产代码。下一步建议先按 P0 落一份 TASK 文档（四列验收表）再实现，避免边写边改设计。

## 9. 后续扩展（2026-12-22）：万物皆后台纳入感知工厂

### 9.1 现状缺口

- `BackgroundPerceptionSource` 原本注册在 `resources/composition/services/query.yaml` 的 `IPerceptionSource` 集合中，经工厂的 `di-sources` 兜底间接装配；`providers.yaml` 没有独立的 `background` provider，因此无法按 provider 开关、无法在工厂日志/目录里直接看到，也没有自己的规则/选项/评估台账。
- 该源只产出运行中句柄与失联必达事件，不产出 `PerceptionEvaluation` 与带选项的 `PerceptionRecommendation`：后台任务是否在跑、是否可推荐、AI 是否查看/等候/继续，没有进入 DSG078 的五段漏斗。

### 9.2 主动感知与被动感知的边界

| 语义 | 视角 | 实现 |
|---|---|---|
| 主动感知（pull） | AI 按需主动感知 | 句柄携带 `InspectHint`（明确该类型后台任务的查询工具）；运行中推荐卡提供 `background_inspect` 等选项；AI 随时可调用既有后台工具（`shell_background_list`/`shell_background_output`、`tool_task_list`/`tool_task_output`、`build_queue_status`/`build_output`、`agent_list`/`agent_status`） |
| 被动感知（push） | 宿主主动投递给 AI | 工厂 provider 每轮自动调用 `IBackgroundStatusDigest.CollectPerceptionAsync` 采集五类后台运行句柄（shell/进程/工具任务/编译/子代理）与失联句柄并注入；失联事件保持 `MustDeliver`（收尾前必达） |

边界：任务终态结果（完成/失败/取消）仍由既有 `<task-notification>`/通知队列投递，保证精确结果不被快照覆盖；感知工厂负责“当前在跑什么、怎么主动查看、失联必达与决策”，不重复推送终态结果。

### 9.3 工厂目录与装配

- 新增 provider `background`（order 45，位于 watchdog 40 与 di-sources 100 之间），开关 `BackgroundPerception`（默认启用，`JCC_BACKGROUND_PERCEPTION`，`parent: Perception`）。
- `PerceptionRuntimeFactory.Builders` 显式登记 `BackgroundPerceptionProvider.CreateAsync`；`services/query.yaml` 的 `IPerceptionSource` 声明保留（服务装配声明只增不减门禁），`di-sources` 按 `Kind == PerceptionSourceKind.Background` 过滤，后台源由 `background` provider 独占装配，避免重复。
- 规则：
  - `background.tasks_active`（运行中任务）：选项 `background_inspect`（只读查看）/ `background_wait`（只读等候）/ `background_continue`（只读继续），默认 `background_inspect`，可忽略。
  - `background.task_lost`（失联任务）：选项 `background_inspect`（只读查看）/ `background_restart`（中风险重启）/ `background_continue`（只读继续），默认 `background_inspect`，可忽略。
- 推荐开关关闭时：保留原有运行句柄与失联必达纯文本行为，仅把评估记为 `Eligible=false` 或 `SuppressedReason=recommendations-disabled`，不注入推荐卡。
- 已存在 `<background-status>` 摘要时：沿用 `PerceptionSession` 去重规则抑制后台句柄重复渲染；若推荐开启，运行中推荐卡与失联必达事件仍通过 `<perception>` 送达决策入口。

### 9.4 台账与验收

- 每次采集对 `background.tasks_active` 产出评估（Met/NotMet，`SubjectKey=background`），对每个失联句柄产出 `background.task_lost` 评估（`SubjectKey=<Handle>`）；后续 `delivered/decision/execution` 复用 `PerceptionSession` 现有闭环。
- 验收证据见 [TASK340](../task/TASK340-万物皆后台纳入感知工厂主动与被动感知.md)：目录门禁、单测、真实 jcc 日志/请求/台账原始输出。

### 9.5 开关层级与二值验收（ADR 0241 第十三条 / 第二十五条）

- 感知域开关收口为一棵树：根 `Perception`；子开关 `SituationPerception`、`BackgroundPerception`、`PerceptionLedger`、`PerceptionRecommendations`；孙女开关 `PerceptionExperiments`（`parent: PerceptionRecommendations`）。父级关闭时 `FeatureFlagCatalog.GetBoolCore` 递归返回 false；`SituationPerception` 移出存量单级基线（`baseline_limit` 22 → 21）。
- 唯一标记：目录 key 的生产代码引用必须走 `PerceptionProviderIds` / `PerceptionRuleIds` / `PerceptionOptionIds` 等强类型常量；`Verify-PerceptionCatalog.py` 新增 `literals` 门禁，扫描 `token_budget` 生产 C# 禁止裸写 provider/rule/option/experiment 字面量，并要求 `factory` 只认常量映射。
- 二值验收：同一输入按「子开关关闭 → 子开关开启 → 父开关关闭（子开关保持开启）」三次真机执行并逐项打勾。子关时 provider 列表无 `background`、无推荐卡/后台规则台账；子开时 `background wired digest=True`、推荐卡与选项送达、台账记录 `evaluation met → delivered → decision chosen → execution succeeded`；父关子开时启动诊断 `recommendations=False ledger=False experiments=False`、`disabled by JCC_PERCEPTION`、不创建感知 Session、不写台账。原样输出见 TASK340。