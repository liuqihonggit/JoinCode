# DSG082 — 上下文交接与渐进式压缩切换：AB 实验设计

> 根因：现有上下文压缩是「渐进式压缩」单一路径（Microcompact → SessionMemoryCompact → ReactiveCompact），每次压缩都改写历史；连续压缩会累积丢失失败原因、用户约束与工具结果细节，长任务后段容易重复试错。当前没有可回退的第二条路径，也没有一套可对照的指标，无法回答「交接文档 + 硬切窗口 + 档案检索」是否真能提升连续性、代价是什么。
> 触发条件：用 `ContextHandoff` 三级开关做「现有渐进式压缩 vs 交接文档硬切窗口」受控 AB、AAB 或消融实验时适用；若上下文压缩管道、`AutoCompactService` 或 `IContextArchiveService` 发生结构性替换，须重新设计。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：proposed（2026-12-28）
- 关联：[ADR 0053](../adr/context_prompt/0053-context-compaction-layered-mechanism.md) · [ADR 0156](../adr/context_prompt/0156-context-window-proactive-prevention.md) · [ADR 0180](../adr/component_strategy/0180-service-manifest-yaml-single-truth.md) · [ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md) · [ADR 0253](../adr/architecture/0253-all-foreground-execution-mode-switches.md)
- 实验台账与验收记录：实施时另建 TASK 文档；本文件只负责方案、开关、状态机与实验判据。

## 0. 行为流程图（先看终点）

```mermaid
flowchart TD
    A[每轮结束取得权威 usage] --> B{总开关 ContextHandoff?}
    B -- 否 --> L[Legacy 渐进式压缩]
    B -- 是 --> C{影子模式 ContextHandoffShadow?}
    C -- 是 --> D[写交接文档并落实验台账]
    D --> E{写入成功?}
    E -- 是 --> F[ShadowRecorded：行为不变，继续 Legacy]
    E -- 否 --> L
    C -- 否 --> G{达到 ContextHandoff.TriggerPercent?}
    G -- 否 --> H[继续当前窗口]
    G -- 是 --> I[写交接文档]
    I --> J{文档写入与校验成功?}
    J -- 否 --> L
    J -- 是 --> K[硬切：构造新窗口历史]
    K --> M{当前线程允许自动压缩?}
    M -- 否 --> N[Rejected：拒绝切窗，保留原历史]
    M -- 是 --> O[WindowSwitched：新窗口 = 初始上下文 + 交接文档 + 最近 N 条]
    O --> P{ContextHandoffHistorySearch?}
    P -- 是 --> Q[ActiveWithArchive：可调用 recall_history 查旧档案]
    P -- 否 --> R[ActiveNoArchive：无档案检索工具]
    L --> S[LegacyCompacted：现有压缩完成]
```

**终点只有五个**：`LegacyCompacted`（现有压缩完成）、`ShadowRecorded`（影子记录完成，行为不变）、`ActiveWithArchive`（新窗口继续，档案可查）、`ActiveNoArchive`（新窗口继续，档案检索关闭）、`Rejected`（拒绝切窗，原历史不动）。没有「删一半留一半」的中间态。

## 1. 假设

| 编号 | 假设 | 方向 |
|---|---|---|
| H1 连续性 | 交接文档保留「目标 / 已完成 / 决策与理由 / 失败方案 / 下一步」，压缩后继续任务的成功率高于现有渐进式摘要 | Handoff > Legacy |
| H2 成本 | 硬切不做摘要调用，交接文档本身也短（目标 ≤ 2K token），总 token 成本不高于现有摘要压缩 | Handoff ≤ Legacy |
| H3 归因 | 档案检索是主要增益来源之一；关闭 `recall_history` 后，重复读取旧文件/旧报错的次数上升 | B > D（见 §6.1） |
| H4 质量门槛 | 交接文档的字段完整率可自动度量；影子模式能在不影响行为的前提下暴露文档质量 | Shadow 可独立验收 |

## 2. 基线与方案边界

### 2.1 现有基线（A 臂）

现有会话压缩链路：`SessionController.TryTriggerAutoCompact` → `ICompactService.CompactAsync` → `AutoCompactService` 的 `MiddlewarePipeline<CompactContext>`：

```
CrashSnapshot → CompactHook → CompactTelemetry → ContextCollapse
            → Microcompact → SessionMemoryCompact → ReactiveCompact → Hooks
```

- 自动触发：`AutoCompactService.ShouldAutoCompact(currentTokenCount, contextWindowTokens)`，`WorkflowConfig.AutoCompactEnabled=false` 时一律不触发。
- 用户手动 `/compact` 同样走 `CompactAsync(Trigger=Manual)`。
- **不在本实验范围**：`ProgressiveCompactor`（子代理卡死防护 L4，`Light → Aggressive → ExitWithSummary`，ADR 0106）。它服务于子代理恢复，不参与会话上下文窗口管理；本实验只替换 `AutoCompactService` 的自动压缩链。

### 2.2 方案 B（实验臂）

**Context Handoff = 交接文档 + 硬切窗口 + 档案检索**：

1. **交接文档**：用结构化模板写 `handoff.md`，字段固定为：当前目标、已完成项、关键决策与理由、失败/否决方案、工作集（改动文件/命令/结果）、风险与注意事项、待验证项、下一步（共 8 项）。复用 `CompactPromptTemplate` 已有第 10/11/12 项（关键约束与决策 / 风险与注意事项 / 建议接手路径）的语义，但输出落盘为文件，不直接当摘要替换历史。
2. **硬切窗口**：达到阈值后，构造替换历史 = `初始系统上下文 + 交接文档（作为 user message）+ 最近 N 条完整消息`；不调用 LLM 生成摘要。旧消息全部进入档案，不残留在模型可见历史里。
3. **档案检索**：旧消息通过 `IContextArchiveService.SaveFoldArchiveAsync` 存档；新窗口注册 `recall_history` 工具（复用 `RecallToolHandlers` 的 list/read 语义），模型需要旧细节时按需检索。

## 3. 开关设计（全量配置）

### 3.1 三级布尔开关（按 ADR 0253 样板，1 总 + 2 子）

| key | env | type | default | fail_safe | parent | 作用 |
|---|---|---|---|---|---|---|
| `ContextHandoff` | `JCC_CONTEXT_HANDOFF` | bool | false | true | — | 总开关；关闭时逐位走现有渐进式压缩 |
| `ContextHandoffShadow` | `JCC_CONTEXT_HANDOFF_SHADOW` | bool | true | true | `ContextHandoff` | 影子模式；总开关开启后先只写文档、不切窗口，验证文档质量 |
| `ContextHandoffHistorySearch` | `JCC_CONTEXT_HANDOFF_HISTORY_SEARCH` | bool | true | true | `ContextHandoff` | 正式模式下暴露 `recall_history` 工具；关闭用于消融「档案检索」贡献 |

**三臂矩阵**：

| 臂 | `ContextHandoff` | `ContextHandoffShadow` | `ContextHandoffHistorySearch` | 行为 |
|---|---|---|---|---|
| A 对照（Legacy） | 0 | — | — | 现有渐进式压缩，逐位不变 |
| B 实验（Handoff） | 1 | 0 | 1 | 交接文档 + 硬切 + 档案检索 |
| C 影子（Shadow） | 1 | 1 | —（不切窗，不注册） | 只写文档并落台账，历史不动 |
| D 消融（Handoff 无检索） | 1 | 0 | 0 | 交接文档 + 硬切，不注册 `recall_history` |

- 开关是进程级环境变量，`AutoCompactService` 构造期快照；**一臂一进程**，进程内不得切换。
- 启动诊断打印一行：`[CTX-HANDOFF] enabled=… shadow=… history=… triggerPercent=…`，用于分组与二值验收。
- 唯一判定入口：在 `Abstractions.Primitives.Shared` 新增 `JccContextHandoffMode`（与 `JccExecutionMode` 同层同命名空间），暴露 `Enabled`、`Shadow`、`HistorySearch`、`Mode`（`Legacy|Shadow|Handoff|HandoffNoArchive`）；消费点只问该入口，禁止各自组合三个 env。

### 3.2 数值参数（放 `params-cognition.yaml`，不进 `flags.yaml`）

| key | env | type | default | 说明 |
|---|---|---|---|---|
| `ContextHandoff.TriggerPercent` | `JCC_PARAM_CONTEXT_HANDOFF_TRIGGER_PERCENT` | int | 80 | 达到上下文窗口 80% 时触发交接；必须低于现有 `ShouldAutoCompact` 硬阈值（约 83.5% @200K），给写文档留出余量 |
| `ContextHandoff.RecentMessagesToKeep` | `JCC_PARAM_CONTEXT_HANDOFF_RECENT_MESSAGES_TO_KEEP` | int | 6 | 新窗口保留的最近完整消息条数（按 tool-call 组对齐，不拆组） |
| `ContextHandoff.CheckpointMaxTokens` | `JCC_PARAM_CONTEXT_HANDOFF_CHECKPOINT_MAX_TOKENS` | int | 2000 | 交接文档 token 上限；超限拒绝切换并回退 Legacy |
| `ContextHandoff.WriteTimeoutMs` | `JCC_PARAM_CONTEXT_HANDOFF_WRITE_TIMEOUT_MS` | int | 60000 | 写文档/存档超时；超时即回退 Legacy，不阻塞回合 |

## 4. 状态机（收敛状态与拒绝条件）

| 当前状态 | 事件 | 动作 | 下一状态 |
|---|---|---|---|
| `Legacy` | `ContextHandoff=0` | 走原 `CompactAsync` 管道 | `LegacyCompacted`（终点） |
| `Legacy` | `ContextHandoff=1 && Shadow=1 && 达阈值` | 生成交接文档 + 存档 + 写台账，不改历史 | `ShadowRecorded`（终点） |
| `Legacy` | `ContextHandoff=1 && Shadow=0 && 未达阈值` | 无动作 | `Legacy` |
| `Legacy` | `ContextHandoff=1 && Shadow=0 && 达阈值 && AutoCompactEnabled` | 生成并校验交接文档 | `HandoffWriting` |
| `HandoffWriting` | 文档校验通过 + 存档成功 | 构造 replacement history（初始上下文 + 文档 + 最近 N 条） | `WindowSwitched` |
| `HandoffWriting` | 文档超限 / 校验失败 / 写超时 / 存档失败 | 不安装新历史；调用原 `next()` 回退 | `LegacyCompacted`（终点） |
| `WindowSwitched` | `HistorySearch=1` | 注册 `recall_history` 工具 | `ActiveWithArchive`（终点） |
| `WindowSwitched` | `HistorySearch=0` | 不注册工具 | `ActiveNoArchive`（终点） |
| 任意 | `AutoCompactEnabled=0` 或线程禁用自动压缩 | 拒绝切窗，原历史不动 | `Rejected`（终点） |

- **拒绝语义**：`AutoCompactEnabled=false`、`new_context` 等价能力不可用、或当前会话处于临时结构化线程时，一律 `Rejected`，不得「先切后补」。
- **失败语义**：交接文档写失败、存档失败一律 fail-safe 回退 Legacy，不允许「空文档切窗」。
- **状态机实例化**：本状态机按一次压缩事件实例化；`WindowSwitched`/`LegacyCompacted`/`ShadowRecorded` 是本次事件的终点，下一轮压缩重新从 `Legacy` 开始，不是会话永久状态。
- **权限**：本机制不触发工具执行权限；`recall_history` 是只读档案查询，不新增写入权限。若后续扩展为可执行工具，必须单独过 ADR 0196 fail-closed 评审。

## 5. 实现落点（如何制作）

### 5.1 开关与配置

1. `modules/abstractions/abstractions_primitives_shared/shared/JccFeatureFlag.cs`：新增 `ContextHandoff`、`ContextHandoffShadow`、`ContextHandoffHistorySearch` 三个枚举项及 XML 注释（含 env、默认值、fail_safe）。
2. `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs`：新增三个 `*Enabled` 便利属性。
3. `resources/config/feature_flags/flags.yaml`：新增三条 flag，`parent` 按 §3.1；`fail_safe: true`。
4. `resources/config/feature_flags/params-cognition.yaml`：新增 §3.2 四个参数。
5. 新增 `modules/abstractions/abstractions_primitives_shared/shared/JccContextHandoffMode.cs`：唯一判定入口，构造期快照，提供 `Mode` 枚举。
6. 启动诊断：在宿主启动诊断处追加 `[CTX-HANDOFF]` 行（与 `[TOOL-STATE]` 同风格）。

### 5.2 新增服务（拆成三个小类，禁止上帝类）

| 类 | 职责 | 依赖 |
|---|---|---|
| `ContextHandoffCheckpointWriter` | 构建交接文档：结构化模板 → 复用现有摘要调用链生成 → 校验 8 个字段完整率与 token 上限 | 现有摘要服务、`ContextHandoffOptions` |
| `ContextHandoffWindowSwitcher` | 构造 replacement history：初始上下文 + 文档 + 最近 N 条完整消息（按 tool-call 组对齐） | `IMicrocompactService`（token 估算） |
| `ContextHandoffArchiveIndexer` | 切换前把被替换消息存档、登记 archive 元数据；提供 `recall_history` 注册入口 | `IContextArchiveService`、`RecallToolHandlers` |

- 每个类只做一件事；`ContextHandoffMiddleware` 只做编排（`WriteCheckpointAsync → ArchiveAsync → SwitchWindowAsync → RegisterArchiveToolAsync` 链式调用），不写业务细节。先存档再切窗：存档失败则不切窗。
- 新增接口放在 `modules/cognition/brain_context_compact/core/IContextHandoffService.cs`；`ContextHandoffOptions` 放同目录；实现放 `services/core/`；中间件放 `services/middleware/ContextHandoffMiddleware.cs`。

### 5.3 接入压缩管道

1. `resources/composition/nodes/chat.yaml` 的 `compact-pipeline` 节点序列中，在 `compact-pipeline:microcompact-mw` 与 `compact-pipeline:session-memory-compact-mw` 之间插入 `compact-pipeline:context-handoff-mw`。前序中间件已产生 `CompactContext.Result` 时管道短路，Handoff 不执行——纯规则清理（Microcompact）已足够时不硬切，属于预期行为。
2. 新增对应 `NodeFactory`（参考现有 `CompactCrashSnapshotNodeFactory` 的写法）。
3. `resources/composition/services/context.yaml` 注册三个服务与 `service/ICompactMiddleware`（`ContextHandoffMiddleware`）。
4. `AutoCompactService.ShouldAutoCompact`：`JccContextHandoffMode.Mode != Legacy` 时用 `ContextHandoff.TriggerPercent` 与 `ContextWindowTokens` 计算阈值；Shadow 与 Handoff 使用同一触发点，区别只在 Shadow 不安装新历史；`Legacy` 仍用原 `CompactThresholds` 逻辑。
5. 触发点 `SessionController.TryTriggerAutoCompact` 不改；`CompactAsync` 的 `Trigger=Auto/Manual` 语义不变。
6. `CompactLevel` 增加 `ContextHandoff`；`CompactResult` 复用现有 `Summary/PreCompactTokenCount/PostCompactTokenCount/MessagesRemoved/MessagesPreserved`，新增 `Metadata["handoffId"]`、`Metadata["archiveId"]`、`Metadata["checkpointTokens"]`。
7. 桥协议：复用 `CompactCompleted` 事件（`IsAuto` 区分），不新增协议字段；如 UI 需要展示「已交接」状态，后续单独扩展。

### 5.4 档案检索工具

- 复用 `modules/mcp/mcp_tool_handlers/dev/RecallToolHandlers.cs` 的 `ListArchivesAsync` / `ReadArchiveAsync`；新增一个只读工具 `recall_history`（参数：`query` 或 `fold_id`、`limit`），仅在 `ContextHandoffHistorySearch=1` 且 `ContextHandoff` 正式模式下注册。
- 工具提示词写明：**优先查档案，不要重新执行已失败的命令**；返回原文片段与来源 archive id。
- 工具注册面随开关变化，必须在实验记录中写明「D 臂工具面少一个只读工具」，避免把工具面差异误归因于交接文档。

### 5.5 可观测与台账

- 每次交接写一条 JSONL：`runId / arm / sessionId / mode / triggerTokens / checkpointTokens / archiveId / switchResult / fallbackReason / elapsedMs`。
- 台账放 `.xxx/logs/context-handoff/`（临时实验数据，不进仓库）。
- 指标采集不阻塞主链路：写台账失败只告警，不影响压缩。

## 6. 实验设计

### 6.1 变量与分组

- **自变量**：`ContextHandoff` 三级开关（A/B/C/D 四臂，见 §3.1）。
- **控制变量**：同一模型与参数、同一任务集与随机顺序（配对）、同一工作目录与权限模式、同一工具清单（D 臂少 `recall_history`，单独记录）、其余提示词段与上下文预算一致。
- **实验单位**：一次完整任务（从首个用户指令到任务验收），不是单轮对话。

### 6.2 指标

| 类别 | 指标 | 观测口径 |
|---|---|---|
| 主指标 | 任务验收通过率 | 按任务预设验收项自动/人工判定；二次复跑同判 |
| 连续性 | 压缩后继续任务成功率 | 压缩事件后到任务完成期间无「用户重新解释」、无「重复执行已失败命令」 |
| 重复劳动 | 重复工具调用次数、重复读取同一文件次数 | trace / 工具调用统计（按参数 hash 去重） |
| 成本 | 输入 token、缓存命中 token、输出 token、压缩调用次数 | LLM 日志/费用台账 |
| 交接质量 | 文档字段完整率、文档 token 数、校验失败率 | 自动检查 8 个字段是否非空；超限/校验失败计失败 |
| 档案检索 | `recall_history` 调用次数、命中率、检索后是否减少重复读取 | 工具调用结果与后续行为 |
| 稳定性 | 上下文溢出/降级次数、切窗失败回退次数、任务中断 | 运行日志与 `CompactCompleted` 事件 |
| 时延 | 压缩耗时 p50/p95、任务 wall-clock | 运行日志时间戳 |

### 6.3 判据与样本

- 先跑 5 个任务做开关与证据健康检查（确认 A 臂无 handoff 日志、B 臂有 `WindowSwitched`、C 臂只写文档不切窗），再放量。
- 每臂 ≥ 30 个长任务（≥ 8 轮或 ≥ 120K token，覆盖读、写、Shell 长命令、显式多文件改造四类），同一任务集跨臂配对、随机顺序。
- **采纳 Handoff**：B 的验收通过率相对 A 提升 ≥ 10 个百分点，或非劣（差值置信区间不跨 0）且重复工具调用下降 ≥ 30%，同时 token 总成本不升超 10%、p95 任务时延不升超 20%。
- **保留双轨**：B 未达上述判据，或切窗失败回退率 > 5%，或档案检索未命中导致重复劳动上升。
- **归因**：B 相对 D 的差值 = 档案检索贡献；C 的文档字段完整率 ≥ 90% 才允许进入 B 放量。
- 判据跑之前确定，不得看完数据再改；结论写入 TASK 台账。

### 6.4 暴露记录

- 每臂启动记录环境快照与 `[CTX-HANDOFF]` 启动诊断原样输出。
- 每任务记录 `runId / arm / commit / model / taskId / 指标原始值`；同任务跨臂用同一 `taskId` 配对。
- B 臂必须核对：出现 `WindowSwitched`、`archiveId` 非空、`recall_history` 可调用；C 臂必须核对：无 `WindowSwitched`、无历史替换。
- 出现「B 臂仍在走 Legacy 压缩」即记暴露失败，按 §6.5 排查。

### 6.5 风险与控制

| 风险 | 控制 |
|---|---|
| 中途改 env 造成臂污染 | 一臂一进程；构造期快照；启动诊断 |
| 交接文档质量差，切窗后模型无法继续 | 影子模式先验收字段完整率 ≥ 90%；文档超限/校验失败一律回退 Legacy |
| 档案检索成为第二个上下文消耗源 | `recall_history` 返回有 token 上限（默认 4K），只返回命中片段；超限截断并记日志 |
| 工具面差异污染归因 | D 臂关闭 `recall_history` 时记录「工具面差一个只读工具」；只用 B vs D 归因检索贡献 |
| 切窗破坏 tool-call/result 配对 | `ContextHandoffWindowSwitcher` 按完整 tool-call 组对齐最近 N 条；不拆组；单测覆盖 |
| 写文档阻塞回合 | `WriteTimeoutMs` 硬超时；超时回退 Legacy，不等待 |

## 7. 分批实施

| 批次 | 改动面 | 退出判据 | 验证证据 |
|---|---|---|---|
| P1 开关 + 影子 | 三个 flag、`JccContextHandoffMode`、启动诊断、`ContextHandoffCheckpointWriter`、影子台账 | 编译 0 警告；开关关→开各跑一次，C 臂无历史变化、有文档记录 | 启动诊断原样输出 + 两次台账 JSONL |
| P2 硬切 + 档案 | `ContextHandoffWindowSwitcher`、`ContextHandoffArchiveIndexer`、`recall_history` 工具、管道节点 | B 臂出现 `WindowSwitched`；旧消息可在档案中读回；tool-call 组不被拆 | 真机日志 + 档案读取输出 |
| P3 消融 + 放量 | D 臂、指标采集、30 任务实验 | 按 §6.3 判据出结论 | TASK 台账与四列验收表 |

每批完成即提交，不一次性大改；前批退出判据未满足不得进入下一批（ADR 0243）。

## 8. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ContextHandoff` / `ContextHandoffShadow` / `ContextHandoffHistorySearch` 三级开关与 `flags.yaml` 登记 | `AutoCompactService`、启动诊断、`/context` | 是 | 是（真机二值诊断 + `Verify-FeatureFlagCatalog.py`） |
| `ContextHandoff.TriggerPercent` 等四个参数与 `params-cognition.yaml` 登记 | `ContextHandoffOptions` | 是 | 是（阈值单测 + 启动诊断 `triggerPercent=80`） |
| `ContextHandoffCheckpointWriter`（8 字段模板 + 校验） | `ContextHandoffMiddleware` / `IContextHandoffService` | 是 | 是（影子真机 8/8 字段、tokens=98） |
| `ContextHandoffWindowSwitcher`（replacement history） | `compact-pipeline` 节点 | 是 | 是（B 臂真机 `window_switched` + 第二回合请求含交接文档，单测 tool-call 组不拆） |
| `ContextHandoffArchiveIndexer` + `recall_history` | 工具清单 / 提示词 | 是 | 是（B 臂真机工具清单含 `recall_history`、调用读回旧消息；单测 3 例） |
| `[CTX-HANDOFF]` 启动诊断与 JSONL 台账 | 实验分组 | 是 | 是（关→开原样输出 + B/C/D 臂台账 JSONL） |
| `ContextHandoffMode.HandoffNoArchive`（D 臂）与 `recall_history` 工具面过滤 | 工具注册面 / 消融归因 | 是 | 是（D 臂真机 421 工具不含 `recall_history`、`ActiveNoArchive`、台账 `arm=D`） |
| 指标汇总与 §6.3 判据（`Summarize-ContextHandoffExperiment.py`） | 实验分析 | 是 | 是（B/D 真机台账 + 4×30 合成任务自测；真实 30 任务实验待模型凭据） |

> 未实施前「已实现 / 已验收」必须保持「待实现 / 待验收」，不得用单测替代真机验收（ADR 0241 第二十五条）。

## 9. 回滚与兼容

- 回滚只需 `JCC_CONTEXT_HANDOFF=0`：`ContextHandoffMiddleware` 直接 `next()`，走原 `Microcompact → SessionMemoryCompact → ReactiveCompact`，与改造前逐位一致。
- 影子模式是默认安全档：总开关开启后先不改变行为，只写文档与台账；确认文档质量后再设 `ContextHandoffShadow=0` 进入正式臂。
- 不修改 `CompactThresholds` 默认值；`AutoCompactEnabled=false` 的既有语义完全保留。
- `recall_history` 仅在 `ContextHandoffHistorySearch=1` 时注册；关闭即回到无该工具的工具面。

## 10. 设计依据与自审

- **为什么拆三个类**：交接文档生成、窗口替换、档案检索是三个独立变化方向；合并成一个 `ContextHandoffService` 会形成多字段、多参数、多职责的上帝类，违反「类职责单一/参数对象化」的代码审查要求。中间件只做链式编排，便于单测替换任一环节。
- **为什么用三布尔而非单一 bool**：单一 bool 无法表达 shadow 安全档，也无法做「有交接文档 / 无档案检索」的消融；三布尔与 ADR 0253 的 1 总 + 2 子结构一致，符合 ADR 0241 第十三条。
- **为什么保留 Legacy 兜底**：交接文档质量、写超时、档案服务不可用都是真实故障面；fail-safe 回退比「新路径失败就中断」更符合 Agent 永不因上下文问题崩溃的既有原则（ADR 0156）。
- **复杂度控制**：新增 3 个服务类 + 1 个中间件 + 1 个判定入口；`ContextHandoffMiddleware` 预计 < 120 行；三个服务各自 < 250 行；禁止新增全局锁，模式快照在构造期完成。
- **不做的方案**：只把现有摘要提示词改得更长（无法解决连续压缩累积丢失）；只启用 `SessionMemoryCompact`（仍是摘要替换，无档案检索）；完全关闭压缩（会触发上下文溢出，违反 ADR 0156）。

## 11. 关联与落地顺序

1. 本文件评审通过后，按 §7 P1 先落开关与影子模式，建立 TASK 台账。
2. P1 二值验收通过后，再落 P2 硬切与档案检索。
3. P3 按 §6 跑 A/B/C/D 四臂实验，结论回写 TASK 台账；若采纳，另立 ADR 固化「上下文交接」为正式能力；若不采纳，保留本文件为实验记录并关闭开关。