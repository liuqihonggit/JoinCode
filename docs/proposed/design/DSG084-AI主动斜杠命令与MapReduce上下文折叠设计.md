# DSG084 — AI 主动斜杠命令与 MapReduce 上下文折叠及按需检索设计

> 根因：现有会话压缩在自动与手动链上都是单次全量摘要（`SessionController.RunAutoCompactAsync` / `CompactCommand` → `CompactHistoryAsync`），摘要一写原始细节不可回查；`ContextFoldExecutor` 的存档只有整包 archive 且全部落 `default` 桶，缺乏 `map[id]` 层级索引与默认不可见的二次检索；斜杠命令给模型的入口要么把命令注册进 MCP 表面（`SlashToMcpAdapter`）要么新起子进程 `jcc slash_call`（拿不到活会话），模型无法在上下文接近上限时主动触发压缩。
> 触发条件：让模型主动调用斜杠命令（尤其压缩）、把会话折叠改成 MapReduce 并保留 `map[id]` 二次检索，或调整斜杠命令/档案检索工具面与压缩主链接线时适用；压缩主链、archive schema 或工具暴露模型发生结构性替换时须重新设计。
> 有效期：2027-12-29（到期复审；条件变化即重估）

- 状态：proposed（2026-12-29）
- 关联：[ADR 0053](../../implemented/adr/context_prompt/0053-context-compaction-layered-mechanism.md) · [ADR 0156](../../implemented/adr/context_prompt/0156-context-window-proactive-prevention.md) · [DSG068](DSG068-jcc工具三级暴露与MCP-CLI同构设计.md) · [DSG082](DSG082-上下文交接与渐进式压缩AB实验设计.md) · [TASK378](../../implemented/task/TASK378-上下文交接与渐进式压缩切换AB实验落地.md) · [ADR 0241](../../implemented/adr/architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../../implemented/adr/architecture/0243-governance-elasticity-and-binary-verification.md) · [ADR 0253](../../implemented/adr/architecture/0253-all-foreground-execution-mode-switches.md)
- 配套实施台账实施时另建 TASK 文档；本文件只负责方案、开关、状态机、分阶段验收与实验判据。

## 0. 行为流程图（先看终点）

```mermaid
flowchart TD
    A[回合结束或有容量信号] --> B{模型调用通用入口 slash_call?}
    B -- 否 --> L[Legacy：用户 /compact 或阈值自动压缩]
    B -- 是 --> C{总开关 AiSlashInvoke?}
    C -- 否 --> R[Rejected：入口不可见/拒绝，无副作用]
    C -- 是 --> D{命令在 AI 白名单且参数合法?}
    D -- 否 --> R
    D -- 是 --> E{影子模式 AiSlashInvokeShadow?}
    E -- 是 --> S[ShadowRecorded：只写意图台账，不改历史]
    E -- 否 --> F{当前处于工具调用中?}
    F -- 是 --> Q[Queued：挂起到回合结束]
    Q --> G[Executing]
    F -- 否 --> G
    G --> H{ContextMapFold 总开关?}
    H -- 否 --> L2[LegacyCompacted：走原摘要压缩]
    H -- 是 --> I{ContextMapFoldShadow?}
    I -- 是 --> M[ShadowRecorded：只写 map 索引与台账，不切窗]
    I -- 否 --> J[分块 Map → Reduce 成交接文档/顶层 map]
    J --> K{索引写入与窗口切换成功?}
    K -- 否 --> L2
    K -- 是 --> N{ContextMapRetrieval?}
    N -- 是 --> O[ActiveWithMap：窗口注入 map 指针，recall_map 默认不可见、按需发现]
    N -- 否 --> P[ActiveNoMap：消融臂，无指针与检索入口]
```

**终点只有六个**：`LegacyCompacted`（原压缩完成）、`ShadowRecorded`（影子记录完成，历史不变）、`ActiveWithMap`（新窗口继续，指针可查）、`ActiveNoMap`（新窗口继续，无检索）、`Rejected`（拒绝，无副作用）、`FallbackLegacy`（新路径失败回退原压缩）。没有「切一半留一半」的中间态。

## 1. 现状缺口（实现前必须认账的六处断链）

| 编号 | 缺口 | 现状证据 | 不补的后果 |
|---|---|---|---|
| G1 | AI 调命令无活会话通路 | `CliModule.ConfigureAsync` 把 15 个 `ExposeToMcp=true` 命令经 `SlashToMcpAdapter` 注册进 `IToolRegistry`（MCP 表面，`mcp_serve` 默认 `all`）；`jcc tool call slash <cmd>` 经 `CliNodeRunner.ForwardAsync` 新起 `jcc slash_call` 进程，`McpCliCommand.WithHostAsync` 新建宿主 | 模型调 `/compact` 压的是子进程里的另一个会话；若改为全量注册 MCP 则首轮上下文膨胀 |
| G2 | 生产压缩链是单发摘要 | `SessionController.RunAutoCompactAsync` 与 `CompactCommand` 都走 `SendMessageAsync(compactPrompt)` → `CompactHistoryAsync`；TASK378 §2 记明 `compact-pipeline` 当前无生产调用方 | 纵深压缩管道形同虚设；摘要一写原始对话不可回查（该路径无存档、无指针） |
| G3 | 没有 MapReduce 的 map | `FoldSummarizer` 把整个 head 拼成 transcript 一次 LLM 调用；`FoldArchiveJson` 只有 `FoldId/Timestamp/MessageCount/Summary/Messages[{Role,Content}]` | 长历史单次摘要仍超载/丢细节；无子节点 id、无消息区间、无工具元数据 |
| G4 | 档案无会话隔离 | `ContextFoldExecutor.cs:105`、`ContextHandoffArchiveIndexer.cs:36`、`RecallToolHandlers`、`RecallHistoryToolHandlers.cs:51` 全部硬编码 `SessionId.From("default")` | 所有会话档案混一桶；无法定位「本次/上次会话」 |
| G5 | 检索工具面弱且常驻/受门控 | `recall_history` 仅 `ContextHandoffMode.Handoff && HistorySearch` 时注册；query 是遍历 archive JSON 逐条 `Contains`；`SearchArchivesAsync` 只搜 `Summary` | 无法按 `map[id]` 逐层下钻，也未做到「默认不可见」 |
| G6 | 指针不注入窗口 | `HandoffHistoryHandler` 只插 `[上下文交接文档]\n{handoffDocument}`；`archiveId` 只在 `ContextHandoffService` 的 Diag/ledger/outcome | 新窗口模型不知道档案存在与 id，召回只能盲搜 |

**现有可复用底座**：`SlashCommandRunner`（TUI/GUI/CLI 共享执行链）、`GeneratedSlashCommandSchemaCatalog` + `SlashCommandArgValidator`、`ToolSearchEngine` 的 `map[主分组][子分组][工具名]` / `select:` / `list_groups`、`DeferredToolInfo` / `DiscoveredToolSet` / `AnthropicQueryService.FilterDeferredTools`、`EffectiveTools` + `tool_exposure.yaml`、`ContextArchiveService`、`ContextFoldExecutor`、`ContextHandoffService` + `ContextHandoffStateMachine` + `ContextHandoffLedger`、`CompactOutputGuard`、`CtxInspectToolHandlers`。

## 2. 假设（实验/验收要证明的东西）

| 编号 | 假设 | 方向与判据 |
|---|---|---|
| H1 主动压缩可用 | 模型经 1 个通用入口可在活会话内触发压缩；回合边界安全（tool-call 组不拆、回合不断） | 正式臂 C 的 AI 主动压缩成功率 ≥ 95%，压缩导致回合中断/配对错误 = 0 |
| H2 防遗忘 | MapReduce + `map[id]` 二次检索比单次摘要减少压缩后的遗忘（用户重新解释、重复读取同一文件、重复执行已失败命令） | C 相对 A 上述三项合计下降 ≥ 30%，且任务验收通过率不低于 A |
| H3 首轮上下文不膨胀 | 97 个斜杠命令不逐个进首轮 tools 字段/工具描述；只新增 1 个极简入口 schema，检索工具默认不可见 | 首轮 tools 字段只多 1 个 `slash_call`；`recall_map` 压缩前不出现；目录不逐条列 97 命令 |
| H4 成本与检索可控 | map+reduce 成本可接受，二次检索有 token 上限且命中有效 | 压缩阶段 token ≤ 单次摘要的 1.5 倍；单次 `recall_map` ≤ 4K token；检索命中率 ≥ 70% |
| H5 接线可验收 | 每个接线点有静态门禁 + 真机探针可判定，缺接线/失效必红 | 反事实注入（摘掉一个消费点）门禁/探针必红；退场阶段均留原样证据 |

## 3. 候选方案与取舍（多候选对比）

### 3.1 斜杠命令的模型入口

| 候选 | 做法 | 首轮上下文 | 活会话 | 取舍 |
|---|---|---|---|---|
| A 全量 MCP 注册 | 97 个命令逐个进 `IToolRegistry`/tools 字段 | 巨大（97 份 schema） | 有 | 否决：正是要避免的膨胀 |
| B 维持 `jcc slash_call` 子进程 | 保持现 CLI 转发 | 小（组目录一行） | **无** | 否决：`/compact` 压不到当前会话 |
| C 只修 `SlashToMcpAdapter` 参数 schema | 15 个 `ExposeToMcp` 命令保留 MCP 适配器 | 中（15 份 schema，且 `mcp_serve` all） | 有 | 否决：首轮/服务端表面仍膨胀 |
| D 选定：单一 in-process 通用入口 + 按需 schema | 1 个 `slash_call` 工具（参数 `command`+`args`），与用户输入共用 `SlashCommandRunner`，注入当前 services/SessionId；命令清单与参数 schema 由 `tool_search`/`slash_schema`/`jcc-tool-slash.exe <cmd> -h` 按需读；命令白名单 YAML fail-closed | 仅 1 个极简 schema | **有** | 采纳：上下文增量最小，活会话可用；待补回合边界挂起队列 |

### 3.2 折叠与防遗忘

| 候选 | 做法 | 遗忘风险 | 成本 | 取舍 |
|---|---|---|---|---|
| A 单次摘要（现状基线） | `CompactPromptTemplate` 一次总结 + `CompactHistoryAsync` | 高：细节永久丢 | 1 次调用 | 对照臂保留，不采纳为正式路径 |
| B 单次摘要 + 整包 archive 指针 | 只补指针与 session 桶，召回整包 JSON | 中：能回查但无法定位 | 1 次摘要 + 读整包 | 否决：长会话单次摘要仍 degraded，召回是暴力读 |
| C 仅保留原文不摘要 | 完全靠按需读 | 低细节丢，但继续任务缺摘要 | 读多 | 否决：压缩后无任务连续性 |
| D 选定：MapReduce 分块 map → reduce 交接文档，原文按节点存档 | 按 tool-call 组 + token 预算切块；每块结构化 map（字段+子 id）；reduce 成交接文档/顶层 map；窗口注入指针，按 `map[id]` 下钻读原文 | 低：未入摘要的细节可按 id 找回 | N 次 map + 1 次 reduce | 采纳：防遗忘核心；summary 不二次摘要，节点不可变 |

### 3.3 二次检索入口

| 候选 | 做法 | 上下文占用 | 定位能力 | 取舍 |
|---|---|---|---|---|
| A 现有 4 个 `recall_*` / `recall_history` | 沿用 | 组目录 + 门控注册 | 仅 `query|fold_id`，子串扫描 | 否决：分散、无层级、常驻/受 handoff 门控 |
| B 选定：单一 `recall_map` 工具 | `map_id` 空=会话根/上次会话入口；`map_id=map[...]`=节点摘要+子 id；`read`=原文片段；`query`=摘要索引关键词检索；统一 token 上限 | **默认不可见**（显式 deferred，指针注入后才发现展开） | 可按层级下钻、按 id 精确读原文 | 采纳：与 `tool_search` 的 `map[...]` 心智一致；压缩前零暴露 |
| C 让模型用 Read 直接读 archive 目录 | 无索引全靠路径猜测 | 低 | 差：模型不知目录结构、易读超大文件 | 否决 |

## 4. 开关、参数与状态机

### 4.1 多级开关（全量配置，实施时进 `JccFeatureFlag.cs` / `JccFeatureFlags.cs` / `flags.yaml`）

| key | env | type | default | fail_safe | parent | 作用 |
|---|---|---|---|---|---|---|
| `AiSlashInvoke` | `JCC_AI_SLASH_INVOKE` | bool | false | true | — | 总开关：模型可见通用 `slash_call` 入口并允许排队执行 |
| `AiSlashInvokeShadow` | `JCC_AI_SLASH_INVOKE_SHADOW` | bool | true | true | `AiSlashInvoke` | 影子：只落调用意图台账与 Diag，不执行命令 |
| `AiSlashInvokeCompact` | `JCC_AI_SLASH_INVOKE_COMPACT` | bool | true | true | `AiSlashInvoke` | 白名单内允许 `/compact`（关闭时其它命令也不放开） |
| `ContextMapFold` | `JCC_CONTEXT_MAP_FOLD` | bool | false | true | — | 总开关：压缩走分块 Map → Reduce → map 索引 |
| `ContextMapFoldShadow` | `JCC_CONTEXT_MAP_FOLD_SHADOW` | bool | true | true | `ContextMapFold` | 影子：只写 map 索引与台账，不切窗口不改历史 |
| `ContextMapRetrieval` | `JCC_CONTEXT_MAP_RETRIEVAL` | bool | true | true | `ContextMapFold` | 正式臂注入 map 指针并允许 `recall_map` 按需发现；关闭为消融 D 臂 |

**四臂矩阵**：

| 臂 | `AiSlashInvoke` | `AiSlashInvokeShadow` | `ContextMapFold` | `ContextMapFoldShadow` | `ContextMapRetrieval` | 行为 |
|---|---|---|---|---|---|---|
| A 对照（Legacy） | 0 | — | 0 | — | — | 原手动/阈值压缩，逐位不变 |
| B 影子 | 1 | 1 | 1 | 1 | — | 记录模型斜杠调用意图 + 写 map 索引台账，不改历史/行为 |
| C 正式（Handoff+Map） | 1 | 0 | 1 | 0 | 1 | 可 AI 触发压缩；MapReduce 切窗 + 指针 + `recall_map` 按需发现 |
| D 消融（无检索） | 1 | 0 | 1 | 0 | 0 | 同 C 但不注入指针、不暴露 `recall_map`（归因检索贡献） |

- **用户日常入口**：`/compaction` 斜杠命令（默认 `claude-code`：每轮微压缩旧工具结果 + 阈值单次摘要）；`/compaction mode claude-code|map-reduce|handoff` 切换策略，`/compaction model on|off` 开关模型主动压缩（与策略正交），持久化到 `current.compactionMode` / `current.compactionModelProactive`。下表环境变量仅作 AB/探针覆盖，优先于用户设置。
- 唯一判定入口：新增 `JccAiContextMapMode`（同 `JccContextHandoffMode` 位置/命名风格），暴露 `AiSlashEnabled/Shadow/CompactAllowed/MapFoldEnabled/MapFoldShadow/Retrieval` 与模式枚举；用户策略统一经 `JccCompactionRuntime` / `JccCompactionMode` 解析；消费点只问它们，禁止各自拼 env。
- 开关为进程级环境变量，构造期快照，**一臂一进程**。
- 启动诊断打印两行（供二值验收原样留存）：
  - `[AI-SLASH] enabled=… shadow=… compact=… allowlist=…`
  - `[CTX-MAP] enabled=… shadow=… retrieval=… chunkBudget=…`
- 优先级：`ContextMapFold=1` 时压缩走 map 路径；`ContextMapFold=0` 时回落到既有 `ContextHandoff`/Legacy，不改后者语义。

### 4.2 数值参数（实施时进 `params-cognition.yaml`）

| key | env | type | default | 说明 |
|---|---|---|---|---|
| `ContextMapFold.ChunkTokenBudget` | `JCC_PARAM_CONTEXT_MAP_FOLD_CHUNK_TOKEN_BUDGET` | int | 12000 | 单块 map 的 token 预算；按 tool-call 组对齐，不拆组 |
| `ContextMapFold.MapSummaryMaxTokens` | `JCC_PARAM_CONTEXT_MAP_FOLD_MAP_SUMMARY_MAX_TOKENS` | int | 800 | 单块 map 输出上限；超限/格式错拒绝该块并回退 Legacy |
| `ContextMapFold.ReduceMaxTokens` | `JCC_PARAM_CONTEXT_MAP_FOLD_REDUCE_MAX_TOKENS` | int | 2000 | 顶层交接文档/根 map 上限；超限拒绝切窗 |
| `ContextMapFold.WriteTimeoutMs` | `JCC_PARAM_CONTEXT_MAP_FOLD_WRITE_TIMEOUT_MS` | int | 60000 | 生成/存档/切换硬超时，超时回退 Legacy 不阻塞回合 |
| `ContextMapRetrieval.MaxTokens` | `JCC_PARAM_CONTEXT_MAP_RETRIEVAL_MAX_TOKENS` | int | 4000 | 单次 `recall_map` 返回上限（超限截断并记日志） |

### 4.3 状态机（实施时登记 `resources/jcca/state_machines.yaml`）

**状态机 1：`AiSlashInvokeStateMachine`（按一次模型调用实例化）**

| 当前状态 | 事件 | 动作 | 下一状态 |
|---|---|---|---|
| `Idle` | 模型调用 `slash_call`，总开关关/命令不在白名单/参数非法 | 拒绝，返回结构化错误 + schema 提示 | `Rejected`（终点） |
| `Idle` | 总开关开 + 影子开 | 写 ledger `shadow_recorded`，不改历史 | `ShadowRecorded`（终点） |
| `Idle` | 总开关开 + 影子关 + 工具调用进行中 | 记录待执行请求（session 队列） | `Queued` |
| `Idle` | 总开关开 + 影子关 + 回合末 | 立即执行 | `Executing` |
| `Queued` | 回合结束（OnDone/工具组收口） | 取请求调 `SlashCommandRunner` | `Executing` |
| `Queued` | 回合取消/超时/会话结束 | 丢弃并记 `fallbackReason` | `Rejected`（终点） |
| `Executing` | 压缩成功且窗口切换成功 | 发 `CompactCompleted` 事件、清 status | `Completed`（终点） |
| `Executing` | 命令失败/超时/白名单外/依赖缺失 | 不切窗、历史不动，记台账 | `FallbackLegacy`（终点） |

**状态机 2：`ContextMapFoldStateMachine`（按一次压缩事件实例化）**

| 当前状态 | 事件 | 动作 | 下一状态 |
|---|---|---|---|
| `Idle` | `ContextMapFold=0` | 无动作 | `LegacyCompacted`（终点） |
| `Idle` | 影子开 | 切块 + map + reduce + 写索引/ledger，不切窗 | `ShadowRecorded`（终点） |
| `Idle` | 正式 + 全部块/根文档校验通过 + 存档成功 | 构造替换历史并切换窗口 | `Switched` |
| `Idle` | 任一块超限/格式错/超时/存档失败 | 放弃索引与切窗，`next()` 回退 Legacy | `LegacyCompacted`（终点） |
| `Switched` | `ContextMapRetrieval=1` | 注入 map 指针 + 登记 `recall_map` 引用 | `ActiveWithMap`（终点） |
| `Switched` | `ContextMapRetrieval=0` | 不注入指针/不登记 | `ActiveNoMap`（终点） |

- **拒绝语义**：白名单外命令（`exit`/`clear`/`reset_config`/`login` 等）一律 `Rejected`，不得执行后再报错；`AutoCompactEnabled=false` 或线程禁用自动压缩时拒绝切窗。
- **失败语义**：任何块 map/reduce/索引/存档失败都回退 Legacy，禁止「空文档切窗」；失败只告警不抛出到回合。

## 5. 实现落点（怎么制作）

### 5.1 活会话斜杠入口

1. **通用工具**：新增 `AiSlashToolHandlers`（`[McpToolDispatch]`）；名字 `slash_call`，参数 `command:string` + `args:object|string`（最小 schema）；描述写明「仅支持白名单命令；参数格式用 `jcc-tool-slash.exe <cmd> -h` 或 `slash_schema` 查看」。
2. **可见性**：仅 `JccAiContextMapMode.AiSlashEnabled` 时把该工具加入当前模型可调用面（经 `EffectiveTools`/`tool_exposure.yaml` 新增条目，或基础工具条件集合）；97 个命令保持 CLI 组目录与 `tool_search` 目录，**绝不逐个进首轮 tools 字段**。
3. **参数校验**：复用 `GeneratedSlashCommandSchemaCatalog` + `SlashCommandArgValidator.Validate`；错误直接返回正确写法（含 schema）。
4. **白名单**：新增 `resources/config/ai_slash_allowlist.yaml`（fail-closed：未登记=拒绝），首批仅 `compact`；`AiSlashInvokeCompact=0` 时即便白名单有也拒绝。
5. **挂起队列**：新增 session 级 `IPendingSlashRequestQueue`（由 `SessionController` 构造持有/DI 单例按 session 隔离）；工具调用只入队并返回「已排队，回合结束后执行」；`SessionController` 在 `OnDone` 之后（回合已完成、历史不再变化）消费队列并调 `SlashCommandRunner.RunAsync("/" + command + " " + args, services, eventConsumer: consumer, ...)`。禁止在工具执行栈内直接清历史。
6. **台账**：`.xxx/logs/ai-slash/ledger.jsonl`，字段：`runId / arm / sessionId / command / state / reason / elapsedMs / timestamp`；写失败只告警。

### 5.2 MapReduce 折叠与 map[id] 索引

1. **新增服务**（`modules/cognition/brain_context_compact`，小类拆分，禁止上帝类；唯一编排入口 `IContextCompactionCoordinator`）：
   - `SessionChunkPartitioner`：按 Assistant+后续 Tool 为一组（复用 `ContextHandoffWindowSwitcher.BuildGroups` 的成组规则，抽公共）与 `ChunkTokenBudget` 切块；输出 `Chunk{Index, StartMessageIndex, EndMessageIndex, Messages}`，不拆 tool-call 组，超预算单组独立成块但记警告。
   - `ContextMapSummarizer`：每块一次 LLM 调用（可并行但结果按 chunk index 排序），提示词要求固定字段输出；用 `CompactOutputGuard` 校验乱码/塌缩/格式；失败整次回退。
   - `ContextMapReducer`：输入各块 map 摘要（不是原文）→ 输出 8 字段交接文档（复用 `ContextHandoffFields` 校验）+ 根 map 摘要；token 上限 `ReduceMaxTokens`。
   - `IContextMapIndexStore` / `FileContextMapIndexStore`：落盘 `{AppData}/notebook/{sessionId}/index.json` 与 `{sessionId}/{nodeId}.json`；写新文件前校验节点引用完整。
2. **索引 schema**（AOT 兼容 JsonContext）：
   - 节点 `map-{session短id}-{seq}-{8位hash}`：`nodeId / sessionId / parentId / kind(map|root) / range{start,end} / tokenCount / timestamp / summary{目标,已完成,决策与理由,失败与否决,文件与命令,风险,待验证,下一步} / childIds / messages[{role, content, toolName, toolArgs, toolResult}]`。
   - `index.json`：`sessionId / createdAt / updatedAt / rootMapId / nodes[{nodeId, parentId, range, summaryPreview, childIds, timestamp}] / archivedCount / schemaVersion`。
   - 全局 `{AppData}/notebook/index.json`：`sessions[{sessionId, title, lastActiveAt, rootMapId}]` 供「上次会话」入口（只追加/更新元数据，不含正文）。
3. **会话隔离**：新写入一律用真实 `SessionId`；旧 `default` 桶保持只读兼容（既有 recall 工具在 Legacy 模式下仍可用），不做破坏性迁移；`ContextHandoffArchiveIndexer`/`ContextFoldExecutor` 在 map 模式下也改传真实 sessionId。
4. **统一编排 `ContextCompactionCoordinator`**：`RunAutoCompactAsync`（自动阈值）、`CompactCommand`（手动 `/compact`）、AI 排队的 `/compact` 三个入口只调它；它按开关选 `Legacy`（原单发摘要，保持逐位不变）/ `Shadow` / `MapFold`。禁止三处各写一套摘要。
5. **原始对话不可丢**：map 模式不调用 `CompactHistoryAsync` 的旧清空逻辑；由新 admin 操作 `MapFoldHistory`（或扩展现有 `HandoffHistory` 操作）写「静态前缀 + 交接文档 + `[context-map: root={rootMapId}]` 指针 + 最近 N 条保留消息」；原 ArchivedMessages 已存节点文件。
6. **指针契约**：注入的新窗口消息固定包含：
   - `[上下文交接文档]\n{reduceDocument}`
   - `[context-map: root={rootMapId} — use recall_map(map_id="{rootMapId}") to drill down; archivedMessages={count}]`
   指针消息元数据写 `ToolReferences:["recall_map"]`（供 `DiscoveredToolSet` 发现）；无检索臂不写第二行与引用。

### 5.3 默认不可见的 `recall_map`

1. **工具**：新增 `RecallMapToolHandlers`（`ToolCategory.Notebook`），名字 `recall_map`；参数：`map_id`(默认空=当前会话根 + 上次会话入口)、`read`(bool，读节点原文片段)、`query`(关键词，摘要索引检索)、`limit`(默认 5)。支持 `map[<id>]` 写法（与 `tool_search` 的 `map[...]` 心智一致，也接受裸 id）；返回内容受 `ContextMapRetrieval.MaxTokens` 截断。
2. **默认不可见**：`recall_map` 不进入首轮 tools 字段；把 `ToolSpecStore.UpdateSpecs` 的延迟规则从「仅名字含 `.`」扩展为「显式延迟清单（`tool_exposure.yaml` 新增 `deferred_tools`，含 `recall_map`）+ 原 `.` 规则」，未发现时替换为占位定义 + `tool_search`；指针消息的 `ToolReferences` 使下一轮 `DiscoveredToolSet` 注入完整 schema（`ToolReferenceExtractor` 需支持读取任意角色消息的 `ToolReferences` 元数据，或由压缩处理器直接登记发现集）。
3. **旧工具兼容**：`recall_list/read/search` 与 `recall_history` 保持原样；`recall_map` 为新增单一入口；`ContextHandoff` 臂不受影响。
4. **CLI 等价入口**：`jcc tool call code recall_map --map_id ...` 可用于手工/验收探针（不改变模型工具面）。

### 5.4 关键接线点（静态门禁要逐个盯）

| 接线点 | 文件 | 必须发生什么 |
|---|---|---|
| 开关枚举/读取 | `JccFeatureFlag.cs` / `JccFeatureFlags.cs` / `flags.yaml` / `JccAiContextMapMode.cs` | 6 个 key 注册且 `parent` 正确；启动诊断两行 |
| 参数目录 | `params-cognition.yaml` / `ContextMapFoldOptions` | 5 个参数注册，构造期快照 |
| 通用工具可见性 | `EffectiveTools` / `tool_exposure.yaml` / `McpParts` | `AiSlashInvoke=1` 才出现 1 个 `slash_call`；97 条 slash 命令不在首轮 tools；`recall_map` 不在首轮 |
| 活会话执行 | `AiSlashToolHandlers` / `IPendingSlashRequestQueue` / `SessionController` / `SlashCommandRunner` | 入队→回合末执行→完成事件；禁止工具栈内清史 |
| 统一压缩编排 | `ContextCompactionCoordinator` / `SessionController.Processing.cs` / `CompactCommand.cs` | 自动、手动、AI 三入口都走它；map 模式不再直调 `CompactHistoryAsync` |
| MapReduce | `SessionChunkPartitioner` / `ContextMapSummarizer` / `ContextMapReducer` / `ContextMapFoldStateMachine` | 分块不拆组；每块有稳定 id/range/summary；失败回退 Legacy |
| 索引与隔离 | `FileContextMapIndexStore` / `ContextHandoffArchiveIndexer.cs` / `ContextFoldExecutor.cs` | 新写入落 `notebook/{sessionId}`；`index.json` 含 sessionId/rootMapId/childIds |
| 指针注入 | `MapFoldHistoryHandler`（或扩 `HandoffHistoryHandler`） | 新窗口含 `[context-map: root=…]` 与 `ToolReferences:["recall_map"]` |
| 按需发现 | `ToolSpecStore.cs` / `ToolReferenceExtractor.cs` / `AnthropicQueryService.FilterDeferredTools` | `recall_map` 默认占位；指针出现后 schema 注入 |
| 状态机登记 | `resources/jcca/state_machines.yaml` | 两个状态机登记（type/file/mechanism） |

## 6. 分阶段实施与阶段性验收（核心）

**纪律**：前一批退出判据未满足不进入下一批（ADR 0243）；每批先落门禁/探针再写实现（先红后绿）；「已验收」必须附真实命令输出、请求报文原样片段或 ledger 原样行，禁止只给结论。真机统一用隔离 appdata 与工作目录 + 本地 mock OpenAI 兼容服务端脚本化对话（参考 TASK378 探针设施），证据存 `.xxx/ai-ctx-map/<阶段>/<off|on>/`。

### P0 契约、门禁与探针先行（无产品行为变化）

- **产出**：
  1. `non_deliverables_tools/scripts/Verify-AiSlashMapWiring.py`：静态核对开关/参数/工具面/接线点清单（第 5.4 节逐行断言：文件存在、类型/符号引用存在、`JccAiContextMapMode` 判定未被绕过、白名单 fail-closed、`recall_map` 在显式延迟清单且不在首轮 tools、97 个 slash 命令未进入首轮 tools）。挂 `ci-architecture.yml`。
  2. `non_deliverables_tools/scripts/Probe-AiContextMapFlow.py`（或复用 e2e mock 脚本）：给定臂环境变量启动 jcc，记录首轮/压缩后/召回后的真实请求体（tools 名与描述字符数、messages 关键片段）、appdata 文件清单与 ledger 行；输出机器可判定的 PASS/FAIL 摘要。
  3. 验收矩阵说明与本文件更新（阶段勾选规则）。
- **退出判据**：门禁在当前树干跑**红**且失败项逐条对上第 5.4 节（证明不是空转门禁）；探针在 Legacy 臂可跑通并输出 `A-legacy` 基线快照；全仓文档门禁 `Verify-DocMetadata.py` 通过。
- **反事实**：临时摘掉任一接线点（如把 `SessionController` 对编排器的调用注释）→ 门禁必红；恢复后绿。留存两次输出。

### P1 活会话斜杠入口（`AiSlashInvoke`）

- **范围**：开关、白名单、通用工具 `slash_call`、`AiSlashInvokeStateMachine`、挂起队列、回合末消费、台账、Diag。
- **自动验收**：
  - 单测：白名单内 `compact` 允许、白名单外（`exit`/`clear`/`reset_config`）拒绝；参数非法返回 schema 提示；影子只落台账不执行；`Queued → Executing → Completed` 与取消 `→ Rejected` 迁移；状态机登记门禁通过。
  - 门禁：`Verify-AiSlashMapWiring.py` 中斜杠相关项全绿；`Verify-SlashCommandPolicies.py` / `Verify-ToolSurface.py` 通过；97 条斜杠命令不在首轮 tools 的断言通过。
- **真机二值验收（关→开，同一脚本化输入）**：
  - `off`（`JCC_AI_SLASH_INVOKE=0`）：首轮 tools 无 `slash_call`；模型若输出 `slash_call` 工具调用，宿主按未知/拒绝处理；`[AI-SLASH] enabled=False…`；ledger 空；压缩计数 0。
  - `on` 影子（`=1` + `SHADOW=1`）：出现 `slash_call`；模型返回的 `slash_call(command="compact")` 记为 `shadow_recorded`；历史不变、无 compact 请求、无窗口变化；ledger 原样行。
  - `on` 正式（`=1` + `SHADOW=0` + `COMPACT=1` + `ContextMapFold=0`）：模型 `slash_call compact` → 工具结果「已排队」→ 回合结束后触发压缩 → 下一回合请求含摘要且历史缩短 → `[AI-SLASH] state=Completed`；**不得**出现工具调用半截被清导致 API 报错（请求日志无 tool_call/result 配对错误）。
  - 拒绝路径：模型调白名单外命令（`exit`）→ 返回拒绝且 session 未退出、历史不变。
- **退出判据**：三组开关真机输出 + ledger + 下一回合请求原文齐全；反事实摘掉回合末消费点 → 探针在「排队后未执行」处必红。

### P2 MapReduce 折叠与会话隔离索引（`ContextMapFold`）

- **范围**：切块器、map 摘要器、reduce、索引存储（真实 session 桶 + 全局会话索引）、`ContextMapFoldStateMachine`、统一编排器接入自动/手动/AI 三入口、指针注入（先不接检索发现）。
- **自动验收**：
  - 单测：tool-call 组不拆；每块 id 唯一且含 range；超预算单组独立成块并告警；块 map 格式错/超限/超时 → 整次回退 Legacy 且不切窗；reduce 8 字段校验；`index.json` 字段含 sessionId/rootMapId/childIds；`ContextMapFoldShadow=1` 不调用切窗；三入口都只经编排器。
  - 门禁：`Verify-AiSlashMapWiring.py` map 相关项、`Verify-NodeConsistency.py`、`Verify-FeatureFlagCatalog.py`、`Verify-ConstClassification.py` 通过。
- **真机二值验收（关→开，mock LLM 产出结构化 map）**：
  - `off`：出现 Legacy 单发摘要请求，`notebook/<sessionId>/index.json` 不存在，无 `[CTX-MAP]` 日志。
  - `on` 影子：`[CTX-MAP] shadow=recorded chunks=N rootMapId=…`；索引文件与 ledger 存在，但下一回合请求仍走 Legacy 摘要且旧历史未被替换。
  - `on` 正式（`SHADOW=0`）：`chunks ≥ 2`（用超 `ChunkTokenBudget` 的合成历史）；切窗后下一回合请求含 `[上下文交接文档]` 与 `[context-map: root=…]`，不含被移出的旧原始消息口令；`notebook/<sessionId>/index.json` 可读回 root 与 childIds；ledger `window_switched` + `archiveId/rootMapId` 非空；无 `CompactHistoryAsync` 旧路径调用痕迹。
  - 三入口一致性：自动阈值、手动 `/compact`、AI 队列入队触发的压缩均写同一份 ledger 结构并产出索引；任一入口缺接线探针必红。
- **退出判据**：off/on 原样请求与文件树/ledger 证据齐全；把编排器里 map 分支暂时切回旧摘要 → 探针在「缺索引/缺指针」处必红。

### P3 默认不可见检索与上次会话（`ContextMapRetrieval`）

- **范围**：`recall_map` 处理器、显式延迟清单、指针 `ToolReferences` 发现、上次会话入口、token 上限。
- **自动验收**：
  - 单测：`recall_map` 仅由显式延迟清单登记；`map_id` 空返回当前根+上次会话入口；`map[...]`/裸 id 返回节点摘要+childIds（非原文）；`read=true` 返回原文片段且截断 ≤ `MaxTokens`；`query` 命中 map 摘要并返回 id；`ContextMapRetrieval=0` 时指纹不注入、工具不发现；`ToolReferenceExtractor` 能从指针消息元数据提取 `recall_map`。
  - 门禁：首轮 tools 无 `recall_map`；压缩前 `EffectiveTools.Mcp`/请求 tools 名不含 `recall_map`；工具描述字符数新增预算断言（`slash_call` schema ≤ 600 字符，避免隐性膨胀）。
- **真机二值验收（关→开）**：
  - `off`（消融 D，`ContextMapRetrieval=0`）：切窗请求含交接文档+根摘要但无 `[context-map: …]` 指针；tools 无 `recall_map`；模型脚本尝试调用 `recall_map` 被拒。
  - `on`：压缩前首轮请求 tools 无 `recall_map`（默认不可见）；压缩后下一轮指针出现且 `recall_map` schema 被注入；模型调用 `recall_map(map_id="map[<root>]")` 返回 childIds 与摘要；再 `recall_map(map_id="<child>", read=true)` 读回被移出的旧口令/旧错误原文且长度 ≤ 4K token；`query="XX001"` 命中对应 map id；新起进程换会话后 `recall_map()` 返回「上次会话」会话条目并可读回其根 map。
  - 隔离验收：两个隔离会话（A/B）分别在 `notebook/<sessionA>`、`notebook/<sessionB>` 下生成索引，A 的 `recall_map()` 不含 B 的 root（除全局会话索引元数据外）。
- **退出判据**：off/on 请求 tools 列表差异、工具返回原文、文件树与跨会话输出齐全；反事实把指针行删掉 → 探针在「工具未发现/未注入」处必红。

### P4 全链 AB 实验（按 §7 判据）

- **范围**：四臂 A/B/C/D；指标脚本（复用 DSG082 的 `Summarize-ContextHandoffExperiment.py` 模式，新增 `Summarize-AiContextMapExperiment.py` 读 slash/map ledger 与任务记录）。
- **验收**：先每臂 5 任务烟测（确认臂切换诊断、ledger 可区分、无报错），再每臂 ≥ 30 个长任务（≥ 8 轮或 ≥ 120K token，覆盖读/写/Shell/多文件改造）。每任务记录 `runId/arm/commit/model/taskId/指标原始值`，跨臂同 `taskId` 配对、随机顺序；缺模型凭据时明确记录阻塞，不得伪造结论。
- **退出判据**：按 §7 判据输出采纳/保留双轨结论并写入 TASK；若采纳另立 ADR 固化正式能力。

### 6.1 验收矩阵（一眼看哪一阶段用什么证明）

| 阶段 | 静态门禁 | 单元/契约 | 真机「关→开」二值 | 反事实注入（摘线必红） |
|---|---|---|---|---|
| P0 | `Verify-AiSlashMapWiring.py` 首跑红→绿 | — | Legacy 基线探针 | 摘任一接线点 → 门禁红 |
| P1 | 斜杠项 + 现有 `Verify-SlashCommandPolicies.py` / `Verify-ToolSurface.py` | 白名单/参数/影子/状态机 | off / 影子 / 正式三组请求对照 | 摘回合末消费 → 探针红 |
| P2 | map 项 + `Verify-NodeConsistency.py` / `Verify-FeatureFlagCatalog.py` / `Verify-ConstClassification.py` | 切块/组不拆/回退/索引 schema | off / 影子 / 正式（chunks≥2、指针、文件树、三入口） | 切回旧摘要 → 探针红 |
| P3 | 首轮 tools 无 `recall_map` + 描述长度预算 | `recall_map` 各动作/发现/消融/隔离 | off(消融) / on（下钻/原文/搜索/上次会话） | 删指针行 → 探针红 |
| P4 | 指标脚本自测 | 判据计算 | 四臂 ≥30 任务配对 | 合成异常数据验证判据不误判 |

## 7. 实验设计与判据（AB/AAB/消融）

### 7.1 变量与分组

- **自变量**：§4.1 的开关组合（A 对照 / B 影子 / C 正式 / D 消融无检索）。一臂一进程，构造期快照，启动诊断确认分组。
- **控制变量**：同一模型与参数、同一任务集与仓库初始提交、同一工作目录与权限模式、同一 mock/真实工具清单（D 臂少 `recall_map` 与指针，按设计记录工具面差异）、其余提示词与上下文预算一致。
- **实验单位**：一次完整任务（从首个指令到验收），不是单轮对话。

### 7.2 指标

| 类别 | 指标 | 观测口径 |
|---|---|---|
| 主指标 | 任务验收通过率 | 任务预设验收项自动/人工判定 |
| 防遗忘 | 用户重新解释次数、重复读取同一文件次数、重复执行已失败命令次数 | trace/工具调用按参数 hash 去重；任务日志审阅 |
| 主动压缩 | AI 主动压缩请求数、成功切窗率、回合中断/配对错误数 | `[AI-SLASH]`/ledger 与请求日志 |
| 首轮上下文 | 首轮 tools 数、工具描述 token、系统提示中 slash 相关字符 | 请求体抓取；H3 门槛：仅多 1 个 `slash_call` schema（≤ 600 字符），97 命令零逐条出现 |
| 成本 | 输入/输出 token、压缩阶段 token、压缩调用次数、wall-clock | LLM 日志/台账；对照单次摘要 |
| 检索 | `recall_map` 调用次数、命中率、返回 token、检索后重复劳动下降 | ledger + 工具结果 |
| 结构 | chunks 数、节点完整率、索引写入失败率、回退率 | 台账与文件巡检 |

### 7.3 判据与结论

- **H1 成立**：C 的 AI 主动压缩成功切窗率 ≥ 95%，回合中断/配对错误 = 0。
- **H2 成立**：C 相对 A 的三项遗忘指标合计下降 ≥ 30%，且任务验收通过率不低于 A（非劣，置信区间不跨 0）。
- **H3 成立**：首轮 tools 描述 token 增幅 ≤ 1 个 `slash_call` schema（≤ 600 字符），97 个 slash 命令零逐条进入首轮工具面。
- **H4 成立**：C 压缩阶段 token ≤ A 单次摘要的 1.5 倍；单次 `recall_map` 返回 ≤ 4K token；检索命中率 ≥ 70%；p95 压缩耗时增幅 ≤ 20%。
- **归因**：C 相对 D 的差值 = 检索贡献（H2 的改善须能在 C vs D 复现才归因于 `map[id]` 检索，而非仅 map 摘要）。
- **保留双轨**：未达判据、回退率 > 5%、或索引/指针写入失败率 > 1% 则保留开关默认关闭并记结论。
- **预设纪律**：判据在看数据前固定；结论写入 TASK 台账；不得用单测或合成数据替代真实实验结论。

## 8. 防遗忘接线 / 防失效机制（贯穿始终）

1. **门禁自动对账**：新增 `Verify-AiSlashMapWiring.py` 把第 5.4 节接线表变成机器断言（符号/注册/开关/工具面/延迟清单/状态机），并接入 `ci-architecture.yml`；每次改动必须全绿。原有 `Verify-FeatureFlagCatalog.py`（层级/参数登记）、`Verify-ConstClassification.py`（新增数值常量）、`Verify-DocMetadata.py`、`Verify-SlashCommandPolicies.py`、`Verify-ToolSurface.py`、`Verify-NodeConsistency.py` 一并跑。
2. **反事实自测**：每个阶段至少做一次「故意摘掉消费点/恢复旧路径」，确认门禁或探针变红再还原；把两次输出写进阶段验收记录。没有反事实证据不允许进入下一阶段。
3. **真机二值**：任何带开关的行为变更按 AGENTS 铁律由 AI 亲手执行「关 → 开」各一次同一输入对比，留存两次原样输出/请求体/文件树/ledger 及差异；缺一侧或只贴单组结果 = 未验收。
4. **四列台账**：§9 四列表实时更新，未实施保持「待实现/待验收」；「已验收」必须附命令、原样输出与证据路径，禁止只写勾。
5. **单一编排入口**：三处压缩入口与通用斜杠执行只有一套编排/校验代码；门禁检查禁止旁路（如再出现直接 `CompactHistoryAsync` 的新调用点、或新起子进程的 slash 调用）即红。
6. **失效可观测**：ledger JSONL 字段固定（`runId/arm/sessionId/command/trigger/state/chunkCount/rootMapId/archiveId/pointerInjected/recallCalls/recallHits/fallbackReason/elapsedMs/timestamp`）；`pointerInjected=false`、`rootMapId` 空、回退、超时都落行；Diag 带 `[AI-SLASH]`/`[CTX-MAP]` 标签供 grep 与探针断言。
7. **数据保护**：新写入按真实 `SessionId` 分目录；旧 `default` 桶只读兼容、不搬不删；索引/台账写失败只告警不改主流程（失败回退 Legacy）。

## 9. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 6 个多级开关 + 5 个参数 + `JccAiContextMapMode` + 启动诊断两行 | 编排器、工具可见性、`SessionController`、`CompactCommand` | 是（P1） | 是（`Verify-FeatureFlagCatalog.py`：93 开关 / 1215 参数；探针诊断 `[AI-SLASH]`/`[CTX-MAP]`，见 `.xxx/ai-ctx-map/<arm>/summary.json`） |
| `slash_call` 通用工具 + 白名单 YAML + schema 校验 | 首轮的条件工具面、`SlashCommandRunner` | 是（P1） | 是（`AiSlashInvokeTests` 6/6；`ai-shadow`/`ai-on` 真机探针通过；slash schema 598 字符 ≤600，`requests.json` 可核） |
| `IPendingSlashRequestQueue` + `AiSlashInvokeStateMachine` + 回合末消费 | `SessionController`、回合事件 | 是（P1） | 是（`ai-on` 探针 9 项：Queued→Completed、下一回合含摘要且旧口令移除、无配对错误） |
| `SessionChunkPartitioner` + `ContextMapSummarizer` + `ContextMapReducer` | `ContextCompactionCoordinator` | 是（P2） | 是（`ContextMapFoldTests` 6/6；`map-shadow`/`map-on`/`map-ai` 探针通过，chunks=2） |
| `FileContextMapIndexStore`（`{sessionId}/index.json` + 节点 + 全局会话索引） | 编排器、`recall_map` | 是（P2） | 是（`map-on`/`map-ai`：`map_index_files_exist`、ledger `window_switched` 且 `rootMapId` 非空） |
| `MapFoldHistoryHandler` 指针注入 + `ToolReferences:["recall_map"]` | 替换历史、`ToolReferenceExtractor` | 是（P2） | 是（`pointer_in_window`/`pointer_diag` 真；`ToolReferenceExtractorTests` 6/6） |
| `recall_map` 工具 + 显式延迟清单 + 按需发现 | `ToolSpecStore` / `FilterDeferredTools` / 指针 | 是（P3） | 是（`RecallMapToolHandlersTests` 4/4；`map-on`/`map-ai` 17 项：压缩前无 `recall_map`、指针后发现并读回原文；`map-ablation` 15 项通过） |
| `Verify-AiSlashMapWiring.py` + `Probe-AiContextMapFlow.py` + 指标脚本 | CI、每阶段验收 | 是（P0–P4） | 是（接线门禁 `[OK]` 并入 `ci-architecture.yml`；8 臂探针全绿；`Summarize-AiContextMapExperiment.py --selftest` 18 项通过；真实四臂 30 任务实验因模型凭据 401 阻塞，未出采纳结论） |
| 状态机登记（`AiSlashInvokeStateMachine` / `ContextMapFoldStateMachine`） | `state_machines.yaml` | 是（P1/P2） | 是（`Verify-JccaRegulation.py`：22 个关键流程状态机登记核对通过） |
| `/compaction` 用户压缩模式入口：默认 `claude-code`，`mode claude-code|map-reduce|handoff` + `model on|off` 持久化 | `CompactionCommand` / `JccCompactionRuntime` / `ChatContextManager`（请求级微压缩）/ `AutoCompactService` / `CompactCommand` | 是 | 是（命令单测 14/14；策略与微压缩单测 11/11；真机 `/compaction` 会话输出默认 `claude-code` 并写回 `settings.yml`；`mode-map` 探针 17 项通过） |

> 未实施前「已实现 / 已验收」必须保持「待实现 / 待验收」，不得用单测或合成数据替代真机验收（ADR 0241 第二十五条）。

## 10. 回滚与兼容

- 回滚只需总开关置 0：`AiSlashInvoke=0` 时首轮 tools 与模型行为逐位回到改造前；`ContextMapFold=0` 时压缩回落到既有 `ContextHandoff`/Legacy，不写索引、不改历史。
- 影子是默认安全档：总开关开启后先影子验证台账与索引质量，再关影子进入正式臂。
- 旧 `default` 桶档案与既有 `recall_*`/`recall_history` 工具保持可读；不删除、不搬移旧文件；`ContextHandoff` 实验臂与开关语义不变。
- 新工具 `recall_map` 默认不可见且由 `ContextMapRetrieval` 门控，关闭即回到无该工具的工具面。
- 索引/指针/台账任一写入失败一律 fail-safe 回退 Legacy，不阻塞回合、不抛异常到上层。

## 11. 设计依据与自审

- **为什么用一个通用斜杠入口而不是 97 个 MCP 工具**：上下文增量最小（1 个 schema），且 in-process 才能拿到当前会话；白名单 fail-closed 防止模型误触 `exit`/`clear`。
- **为什么必须挂起到回合末**：模型在工具调用栈中触发清历史会拆散 tool-call/result 配对；队列化把「请求」与「执行」解耦，回合结束历史稳定后再压缩，失败也不影响已成功回合。
- **为什么 MapReduce 而非单次摘要**：单次摘要 lossy 且不可回查；分块 map 每块有稳定 id/字段，reduce 只消费 map 摘要，原文留给按需读；同时保留 `isCompactSummary` 不可变节点语义，不把摘要再摘要，避免多次压缩漂移。
- **为什么按 session 桶 + 全局会话索引**：修掉 `default` 硬编码，做到本会话 map 根可定位、上次会话可发现，同时不破坏旧桶兼容。
- **为什么默认不可见**：检索工具压缩前零暴露（H3），只在压缩后的指针消息里按需发现；复用延迟工具/发现集机制而非新增常驻 schema。
- **为什么验收先行**：接线点分散在开关、工具面、编排器、索引、指针、发现六层，任何一处漏接都表现为「看起来实现了但模型用不到」；静态接线门禁 + 反事实注入 + 真机二值 + 四列台账四重保证，缺哪一层都会被红门发现。
- **不做的方案**：全量命令 MCP 暴露（膨胀）、子进程 `slash_call`（无活会话）、单次摘要继续作为正式路径（遗忘高）、摘要的摘要（漂移）、把 map 目录直接丢给模型 Read（无索引易爆）。
