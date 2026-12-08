# DSG055 — D-ToT 确定性前置检查状态机 + 提示词 yml 化全量改造

> 状态：accepted（P1-P5 全部落地并合并 PR #802；含 jcc.exe 真机 4 场景验收，见 §11）
> 日期：2026-12-01
> 关联：ADR 0097（Workflow 检查点续跑）、ADR 0137（16 域就近隔离）、ADR 0086（核心技术选型）

## 0. 背景与问题

### 0.1 用户观察到的两个问题

1. **已实现任务被重新规划**：多轮对话中第二句才给出任务时，模型缺乏"该任务已实现过"的感知，热心写规划却不去检索 git 历史 / 文档历史 / 代码现状。这是模型能力曲线上的**确定性需求拐点**——需要一个确定性结构弥补，而不是靠模型自觉。
2. **ToT 有害性**：模型遇阻力就换搜索空间（"让我换个方向"），不解析背后原因。换向（奇异点）必须被门控：只有确定性边界处才允许出现。

### 0.2 设计定义

**D-ToT = 把思维树 ToT 实现为确定性状态机（DAG 形态）**：

- ToT 本质是 TODO 任务表，按 DAG 处理；
- 状态机本身是 DAG，节点转移全部是**可判定谓词**（非 LLM 自由发挥）；
- 任务未确定前先走**前置检查链**（是否已实现过 → 是否已完成 → 用户重提目的 → 快速回显），逐条暴露、逐条打勾、全程不允许用户插入干预；
- 追问只发生在**状态机显式声明的确定边界**（呼应"在该插入的时候打断"），不是任意时刻。

## 1. 现状盘点（代码探索结果）

### 1.1 提示词体系现状

| 机制 | 规模 | 形态 | 位置 |
|------|------|------|------|
| `[PromptTemplate]` | 11 个静态类 | C# 字符串字面量 + `$""` 内插，源码生成器 `PromptTemplateGenerator` 扫描特性生成注册表（`GetContent(name)` switch） | `modules/cognition/prompts/templates/`、`modules/storage/clock/goal/infrastructure/`、`modules/mcp/mcp/core/management/`、`modules/services/dream/models/` 等 |
| `[PromptSection]` | 40+ 个静态类 | C# 代码动态拼装（StringBuilder / items 循环），`SystemPromptSection.Cached` | `modules/cognition/prompts/sections/{system,workflow,tools,rules}/` |
| yml 提示词文件 | **0 个** | — | — |

属性定义：`modules/abstractions/abstractions_primitives_attributes/src/PromptTemplateAttribute.cs`（Name / Category / Description / ContentMember / HasParameters）。

### 1.2 可复用基建（已确认存在）

| 需求 | 现有实现 | 位置 |
|------|---------|------|
| DAG 图执行 | GoalGraphEngine（事件驱动、Agent/函数/Join 节点、`RegisterFunction`） | `modules/storage/clock/goal/core/goal_graph/GoalGraphEngine.cs` |
| DAG + 断点续跑 | WorkflowTask（Dag 模式 + WorkflowStateStore 原子快照） | `modules/storage/scheduling/tasks/core/WorkflowTask.cs` |
| L0 挂载点 | QueryEngine middleware 管道（`-p` 链路必经） | `modules/cognition/brain_query/query2/token_budget/core/QueryEngine.cs` L114-L156 |
| 循环观察 | LoopObservationHandler + RetryHandler | GoalGraphEngine.cs L79-L84 |
| 完成审计提示词 | ContinuationPromptBuilder（已含 "Avoid repeating work already done" + 完成审计协议） | `modules/storage/clock/goal/infrastructure/ContinuationPromptBuilder.cs` L27-L52 |
| **yml 嵌入资源模式** | EmbeddedResource + LogicalName（policies / profiles / node.yaml） | `modules/apps/cli/JoinCode.csproj` L57-L58、`modules/composition/composition/Composition.csproj` L49-L51 |
| **手写 YAML 解析 + 外部覆盖** | NodeProfileLoader（`JCC_PROFILE_DIR` 同名整体覆盖，fail-closed） | `modules/composition/composition/node_registry/profile/NodeProfileLoader.cs` |
| 三路检索工具 | 内置 grep、git 检索（MCP009）、vault_memdir 记忆 | — |
| 功能开关 | JccFeatureFlags 门面 + JccFeatureFlag 枚举 | 项目规则"开关优先" |

### 1.3 确认缺口

- **L0 前置检查完全不存在**：QueryEngine 管道现只有 ApiKeyCheck 类门禁，无"任务是否已实现过"检查——问题 0.1-1 的根因。
- **L2 只有观察没有门控**：LoopObservationHandler 能检测循环，但"换向需根因证据 + 次数上限"的强制门不存在。
- **提示词全部硬编码在 C#**：改一个字要重编译；无法像 profiles 一样外部覆盖调优。

## 2. D-ToT 状态机节点与属性设计

### 2.1 节点通用属性 schema

每个节点必须声明以下属性（构成 `DToTNodeDefinition`，序列化为 yml）：

| 属性 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `NodeId` | string | ✅ | 全局唯一，前缀 `dtot.`（如 `dtot.check.history`） |
| `Kind` | enum | ✅ | `Deterministic`（纯工具，无 LLM）/ `LlmBounded`（有界 LLM 调用）/ `UserInteraction`（ask_user） |
| `Inputs` | list | ✅ | 消费的证据/上下文类型（引用上游节点 Output 名） |
| `Tools` | list | ❌ | 绑定的确定性工具（Deterministic 节点必填） |
| `Outputs` | list | ✅ | 产出的证据类型名 |
| `Transitions` | dict | ✅ | `可判定谓词描述 → 目标 NodeId`；禁止"模型自行判断" |
| `PromptTemplate` | string | ❌ | 绑定的 yml 提示词模板名（仅 LlmBounded 节点） |
| `EvidenceRequired` | bool | ✅ | 转移是否必须携带证据 artifact（所有 Deterministic 节点为 true） |
| `Timeout` | duration | ✅ | 节点级超时，超时即走 fallback 转移 |
| `MaxTokens` | int | ❌ | LlmBounded 节点的 LLM 调用预算上限 |

### 2.2 六节点状态机（L0 前置检查）

```
S0 receive ──► S1 check_history ──► S2 verify_completion ──► S3 clarify_intent ──► S4 echo ──► S5 dispatch
                    │                                                │
                    └────── 无命中: 直跳 S4（标记"新任务"） ──────────┘
```

| 节点 | Kind | 输入 | 工具 | 输出 | 转移（全部可判定） |
|------|------|------|------|------|------|
| **S0** `dtot.receive` | Deterministic | 用户消息 | — | `TaskDescription` | 消息含任务语义 → S1（语义判定用轻量规则：动词+宾语+路径/功能词，不调 LLM） |
| **S1** `dtot.check.history` | Deterministic | TaskDescription | ① git log 关键词检索 ② `docs/implemented`+`docs/proposed` 全文检索 ③ vault_memdir 记忆检索（三路并行） | `HistoryEvidence[]`（每条含 source/query/hits/confidence） | 任一路 hits ≥ 1 → S2；三路全空 → S4（标记 `isNewTask`） |
| **S2** `dtot.verify.completion` | Deterministic | HistoryEvidence + TaskDescription | grep 定位实现代码 + 测试文件存在性检查 | `CompletionVerdict`（`fully / partial / absent`） | verdict ≠ absent → S3；absent → S4 |
| **S3** `dtot.clarify.intent` | LlmBounded + UserInteraction | HistoryEvidence + CompletionVerdict | 提示词模板 `dtot.clarify_intent`（见 §4）做三分支判定 → **一次性批量 ask_user** | `IntentClarification`（`purpose` / `defect` / `requirement_change` + 用户补充信息） | 用户答复完整 → S4；答复矛盾 → 重新追问（上限 2 次） |
| **S4** `dtot.echo` | Deterministic | 全部上游证据 | — | `EchoChecklist`（逐条打勾清单：每项 = 检查项 + 证据引用 + ✅/❌） | 信息足够 → S5；信息不足（证据引用为空 ≥ 1 项）→ 回 S1 补检索（上限 1 次） |
| **S5** `dtot.dispatch` | Deterministic | EchoChecklist | — | 路由决策 | isNewTask=true → 放行 L1 DAG 执行；否则 → 生成"现状回显 + 差异确认"答复（不重新规划） |

**关键设计约束**：

1. **LLM 只出现在 S3**，且是有界调用（提示词模板固定 + MaxTokens 上限 + 输出必须是三选一枚举 + 理由，解析失败即降级为 ask_user 全量追问）。
2. **S3 是唯一允许打断用户的节点**——多轮对话中的"插入"收拢到确定边界，保证其余链路的连续性可验证、可作为新语料。
3. **证据绑定**：每次转移携带 `EvidenceRecord { nodeId, source, query, hits, timestamp }`，落盘到状态快照。
4. **状态快照**：`dtot_{taskId}.state.json`，复用 ADR 0097 WorkflowStateStore 的原子快照模式；断点可续跑，全程可审计。

### 2.3 L1（复用，不改）

GoalGraphEngine / WorkflowTask 原样复用。D-ToT 状态机是 DAG 的线性特例，S5 放行后由现有目标图/工作流接管。

### 2.4 L2 奇异点门控（换向规则）

在 LoopObservationHandler / RetryHandler 之上新增**换向门**，三条硬规则：

1. **换向只允许发生在 DAG 节点边界**——节点执行中途不得放弃；
2. **换向前必须产出根因分析 artifact**（`DirectionChange { reason, evidence, whyNewDirection }`），无 artifact 门不放行——直接对应"遇阻力解析背后原因，而不是换搜索空间"；
3. **换向次数上限**（默认 3 次/任务，走 JccFeatureFlags 可配），超限即停，转 ask_user。

每次换向记入状态快照，构成审计语料（后续可统计模型的换向倾向）。

### 2.5 形态：API 层 vs Agent 层

- **状态机本体（S0-S5 转移逻辑）放模型服务 API 层**：确定性、可缓存、无 LLM 依赖（S3 除外），可被多 Agent 复用；
- **Agent 层只做两件事**：渲染 EchoChecklist（逐条打勾的 UI）、执行 S3 的 ask_user 交互包装；
- 项目内落地形态：`DToTPreCheckMiddleware`（实现 `IQueryMiddleware`，挂 QueryEngine 管道，ApiKeyCheck 之后）+ `DToTStateStore`。

## 3. 提示词 yml 化全量改造

### 3.1 目标目录树

```
resources/prompts/                     # 全部内嵌到 Abstractions.Primitives.Utils 一个程序集
├── templates/                         # [PromptTemplate] 已全量迁移（P2 完成）
│   ├── memory/  session_memory.yml, compact.yml, extract_memories.yml, magic_docs.yml
│   ├── system/  baseline_survey.yml, prompt_suggestion.yml
│   ├── goal/    continuation.yml
│   ├── dream/   dream_consolidation.yml
│   ├── plan/    plan_execution.yml
│   └── skill/   code_generation.yml, code_analysis.yml
├── sections/                          # [PromptSection] 已全量迁移（P3 完成）
│   ├── system/    # tone.yml, language.yml, environment.yml ...
│   ├── workflow/  # doing_tasks.yml, coding_philosophy.yml ...
│   ├── tools/     # tools.yml, mcp_server.yml ...
│   └── rules/     # verification.yml, glob_rules.yml ...
└── dtot/                              # D-To-T 新增提示词（直接用新体系）
    ├── clarify_intent.yml
    └── history_classifier.yml
```

> 未迁：`mcp_workflow`（`mcp/core/management/PromptTemplates.cs`）。该类正文由本地化 `StringKey`（`L.T`）驱动而非 C# 字面量，迁 yml 会与本地化体系重复，门禁 `STRICT_EXEMPT` 显式豁免。

### 3.2 yml 文件格式 spec

**命名硬约束**：`name` 必须等于文件名（不含扩展名），且全局唯一、只允许小写字母/数字/下划线。
原因：内嵌资源 `LogicalName` 统一扁平化为「前缀 + 文件名」，文件名与 `name` 不一致会让外部覆盖与注册表查找错位；跨目录重名会在构建期直接失败。

```yaml
# resources/prompts/templates/memory/session_memory.yml
name: session_memory            # 唯一标识，必须等于文件名
kind: template                  # 必填：template / section / dtot
category: memory                # 可选：业务分类
description: 会话记忆更新提示词模板
version: 1                      # 内容版本号，改内容必递增
params:                         # 声明参数（无参模板省略本节）
  - notes_path
  - current_notes
content: |
  重要：此消息和这些说明不是实际用户对话的一部分……
  文件 {{notes_path}} 已为你读取。以下是其当前内容：
  <current_notes_content>
  {{current_notes}}
  </current_notes_content>
  ……（正文整体从 C# 迁移）
```

规则：

1. **占位符语法 `{{param}}`**——与 C# 内插解耦；`content` 中未声明的占位符在加载期报错（fail-closed）。
2. **AOT 约束**：**不引入新依赖** —— 仓库已内置 `YamlDotNet 18.1.0`（`Directory.Build.props`），`Abstractions.Primitives.Utils` 已在用其表示模型（`YamlStream`，无 DTO 反射绑定）解析 `orders.yaml`。共用读取器 `SimpleYaml` 沿用同一方式，AOT 安全；禁止做 DTO/特性绑定式反序列化。
3. **复杂动态拼装**（如 `ToneSection` 的 items 循环、`SessionMemoryPromptTemplate.BuildSessionMemoryUpdatePrompt` 的分节提醒拼接）：yml 只存**静态正文骨架与条目列表**，C# 侧保留渲染/编排方法，从 yml 读取后填充——代码负责逻辑，yml 负责内容。
4. **双语渐进**：首版单语（保持现状中文），后续按项目全球化策略加 `content.en` 字段，不在本设计展开。
5. **`blocks` 多文本块**（P2 实现中新增）：一个模板类常同时拥有主正文之外的多段静态文本（如 compact 的「前置/收尾/三套分析指令」、extract_memories 的「类型说明/保存方法/开场白」）。为此 yml 支持 `blocks:` 映射，一个文件承载该类全部静态文本：

```yaml
name: compact
kind: template
params: [file_read_tool, bash_tool, detailed_analysis, ...]
content: |            # 主正文（可省略，但 content 与 blocks 至少要有一个）
  ...
blocks:
  no_tools_preamble: |
    ...
  base_compact: |
    ... {{detailed_analysis}} ...
```

6. **块不参与加载期占位符校验**：块里可能出现示意用的字面量 `{{memory name}}`（`extract_memories` 的 frontmatter 示例）。因此块的占位符校验下沉到渲染时——调用 `RenderBlock` 而缺参即抛 `PROMPT-ARG-MISSING`；只要原文用 `GetBlock` 取出则不校验。
7. **工具名与数值常量由 C# 注入**（如 `{{file_edit_tool}}`、`{{max_section_length}}`）：yml 不复制 `FileToolNameEnumConstants` 等单一真相源，避免改名后提示词悄悄失联。

### 3.3 加载器与注册表改造

**新增 `SimpleYaml` + `PromptResourceLoader`**（落位 `modules/abstractions/abstractions_primitives_utils/src/`，不放新项目）：

- 为什么在 Utils：`Abstractions.Primitives` 聚合 Utils，而 `Abstractions` → `Primitives`，clock / cognition / mcp / services 全部经此可达；Utils 已依赖 YamlDotNet（`orders.yaml`）且 `IsAotCompatible`，无需新增包
- 嵌入前缀：`JoinCode.Prompts.Templates.` / `JoinCode.Prompts.Sections.` / `JoinCode.Prompts.DTot.`（`LogicalName` 扁平化为前缀 + 文件名）
- 启动时扫描 → 解析校验 → `FrozenDictionary<string, PromptResource>`
- **外部覆盖**：`JCC_PROMPT_DIR` 环境变量，同名整体覆盖（调提示词不用重编译，fail-closed 解析失败即抛错）
- **不触盘分层**：`Load(assembly, externalSources)` 接收已读好的内容（纯内存，便于单测）；`LoadFromDirectory` 才做 IO
- 缓存：`Lazy<PromptResourceCatalog>`，首次使用时加载一次

**源码生成器 `PromptTemplateGenerator` 改造**：

- 保留 `[PromptTemplate]` 特性作为**调用点强类型标记**（消费方按名称查找的体验不变）；特性只承载 Name/Category/Description/HasParameters 元数据
- `ContentMember` 已删除（不再自动检测内容成员）——内容一律来自 yml
- 生成的 `GetContent(name)` 不再直接访问模板类成员，而是对已注册名统一委托 `PromptResourceLoader.Default.TryGet`；未注册名或「只有 blocks 没有 content」的模板返回 `null`
- 构建期一致性门禁：`Verify-PromptYamlConsistency.py`（30 秒内）
  - 默认模式：schema / 文件名==name / content 占位符 ⊆ params / 孤儿 yml
  - `--strict`：每个 `[PromptTemplate]` 必须有 yml（P2 已完成，CI 已启用）
  - `--strict-all`：再要求 `[PromptSection]` 覆盖率（P3 已完成，CI 已启用；`output_style`/`team_tools` 因无自有字面量显式豁免）

**csproj 嵌入声明**（统一在 `Abstractions.Primitives.Utils`，不逐项目重复）：

```xml
<!-- 三组前缀各一条 glob，LogicalName 扁平化为「前缀 + 文件名」：跨目录重名在构建期即失败 -->
<EmbeddedResource Include="$(RepoRoot)resources/prompts/templates/**/*.yml" LogicalName="JoinCode.Prompts.Templates.%(Filename)%(Extension)" />
<EmbeddedResource Include="$(RepoRoot)resources/prompts/sections/**/*.yml"  LogicalName="JoinCode.Prompts.Sections.%(Filename)%(Extension)" />
<EmbeddedResource Include="$(RepoRoot)resources/prompts/dtot/**/*.yml"      LogicalName="JoinCode.Prompts.DTot.%(Filename)%(Extension)" />
```

### 3.4 全量迁移阶段（渐进式，每阶段编译+测试+commit）

| 阶段 | 内容 | 验证 |
|------|------|------|
| P1 基建 ✅ | SimpleYamlParser 抽取共用 + PromptResourceLoader + yml 格式门禁 + `JccFeatureFlags.PromptExternalDir` 开关 + JCC_PROMPT_DIR 覆盖 | 单元测试：加载/占位符校验/覆盖/解析失败 fail-closed |
| P2 templates 迁移 ✅ | 10 个 `[PromptTemplate]` 类内容迁 yml（`mcp_workflow` 因本地化驱动豁免）；HasParameters 类保留编排方法、正文换 `{{param}}`；删 C# 字符串与 `ContentMember` | 每迁移一个：现有测试改绿 + 目标项目编译；门禁切 `--strict` |
| P3 sections 迁移 ✅ | 全部 `[PromptSection]` 正文迁 yml（一文一件，docs 目录按 domain/workflow/system/tools/rules/memory/agent 分组）；items 拼接类改「block 条目 + `SectionResources` 渲染」；工具名/数值常量仍由 C# 注入 | 迁移前落系统提示词分段快照基线（易变段落除外），迁移后逐字节等价；门禁切 `--strict-all` |
| P4 D-ToT 接入 ✅ | dtot/ 两个新模板 + DToTPreCheckMiddleware 挂 QueryEngine 管道（priority=150） | 单测：谓词真值表/图校验 5 规则/状态机 7 场景/快照 round-trip；E2E 已实现任务重提 → 回显而非重新规划 |
| P5 L2 换向门 ✅ | `DirectionChange` artifact + 次数上限 + GoalGraphMutator 接线（用户选定判定点） | 单测：无根因拒绝/空根因拒绝/一次 artifact 授权整节点/超限终止/计划展开豁免/策略加载，9 项绿 |

**P2 落地记录**：新增 `blocks` 多文本块（见 §3.2 规则 5-7）；只有 blocks 没有 `content` 的模板在注册表 `GetContent` 中返回 `null`（保持原有「参数化模板无单正文」语义）；模板类改为按名读 `PromptResourceLoader`，工具名/数值常量继续由 C# 注入。

**跨域纪律**：P2/P3 触及 abstractions/generators（共享契约），每阶段收尾跑 `Build-AllDomains.ps1` 全仓编译；改 `PromptTemplateAttribute` 后先 `grep` 数实现方再信接口项目绿（CI #959 教训）。

**不做后向兼容**：迁移完成即删 C# 侧旧字符串与 `ContentMember` 检测逻辑，不留双读。

## 4. D-ToT × yml 化交叉点

D-ToT 节点属性 `PromptTemplate` 直接引用 yml 模板名（`clarify_intent` → `resources/prompts/dtot/clarify_intent.yml`，名字必须等于文件名）。S3 三分支判定提示词：

```yaml
name: clarify_intent
kind: dtot
category: plan
description: D-ToT S3 意图追问三分支判定（有界调用，输出必须是三选一枚举+理由）
version: 1
params:
  - task_description
  - history_evidence
  - completion_verdict
content: |
  用户重新提出了一个已存在实现的任务。基于以下证据判定用户意图，输出必须是以下三项之一：
  - purpose: 用户想了解现状/验证实现
  - defect: 用户发现了缺陷需要修复
  - requirement_change: 技术要求发生变化
  ……
```

## 5. 验收表（四列强制钩子）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| SimpleYaml（`src/yaml/SimpleYaml.cs`） | PromptResourceLoader / 后续 DToT 图加载 | ✅ | ⏳ P1 单测通过 |
| PromptResourceLoader + PromptResourceCatalog（嵌入 + `JCC_PROMPT_DIR` 覆盖 + 占位符/重名/文件名校验） | 所有提示词消费方（P2 起接线） | ✅ | ⏳ P1 13 项单测通过 |
| yml 一致性门禁 `Verify-PromptYamlConsistency.py`（孤儿 + schema + `--strict` 覆盖率） | non_deliverables_tools/scripts 门禁链 | ✅ | ⏳ 正反用例已验证（探针 yml 被正确拦下） |
| `JccEnvVar` 四项（`JCC_PROMPT_DIR`/`JCC_DTOT`/`JCC_DTOT_STATE_DIR`/`JCC_DTOT_DIR`） | PromptResourceLoader、P4 D-ToT | ✅ | ⏳ P1 单测通过 |
| `[PromptTemplate]` 11 个 yml 化 | llm/cognition/mcp/services/storage 各消费点 | ✅ | ✅ P2 完成，门禁 `--strict` 绿 |
| `[PromptSection]` 40+ yml 化 | 系统提示词组装（SystemPromptSection） | ✅ | ✅ P3 完成，快照逐字节等价 + 门禁 `--strict-all` 绿 |
| DToTNodeDefinition 状态机（S0-S5 + 快照） | DToTPreCheckMiddleware（QueryEngine 管道） | ✅ | ✅ P4 单测 7 项 + **真机 exe 4 场景**（S3 追问/新任务放行/跨轮 purpose 短路/开关关闭，见 §11） |
| 谓词求值器（12 个 op）+ DToTGraphValidator（5 条校验） | 状态机 yml 加载期校验、运行期转移 | ✅ | ✅ P4 单测：谓词真值表 + 五条规则各自红测试 |
| `resources/dtot/state_machine.yml` + `policy.yml`（嵌入 + `JCC_DTOT_DIR` 覆盖） | DToTPreCheckMiddleware | ✅ | ✅ P4 单测：内嵌图 7 节点加载 + 外部覆盖语义 |
| DToTStateStore（`{sessionDir}/dtot/{stateId}.json` 原子写） | S3 跨轮恢复、L2 换向审计 | ✅ | ✅ P4 单测：四类事实 round-trip（内存文件系统） |
| JccFeatureFlags 门面分层（ADR 0174：跨层门面下沉 abstractions + TUI 显示开关更名 TuiDisplayFlags） | D-ToT 及后续跨层开关 | ✅ | ✅ `JccFeatureFlagsTests` 18 项 + NativeTui.Tests 3399 项全绿 |
| L2 换向门（DirectionChange + 上限） | GoalGraphMutator（动态改图）/ ClusterExpand 走计划内 API | ✅ | ✅ P5 单测 9 项（含超限终止 + 计划展开豁免） |

> 已验收列统一走 ADR 0080 手动 exe 验收（真实运行非 mock）：P4 用 `jcc -p "实现XX功能"`（该功能已在 docs/implemented 有记录）验证回显而非重新规划。

## 6. 开放问题（待用户逐项决策；推荐决议见 §8.9）

1. **S0 任务语义判定**：纯规则判定（动词+路径词）会有漏判，是否允许 S0 也用一次有界 LLM 调用兜底？（建议：首版纯规则 + 未命中直接放行旧链路，漏判代价只是不走 D-ToT，无破坏性）
2. **P3 系统提示词快照等价测试**：40+ section 迁移的回归基线怎么取——迁移前先落一份快照测试，还是逐 section 比对？（建议：先落快照）
3. **`dtot_{taskId}.state.json` 落盘位置**：会话目录隔离（同 GoalEngine 的 `{baseDir}/{sessionId}/`）还是独立目录？

## 7. 决策记录

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: L0 状态机挂 QueryEngine middleware 管道而非 NonInteractiveModeRunner step -->
<!-- 原因: -p 链路实际走 QueryEngine（2026-11-17 打点考古已证实 LLMInvocationHandler 不是入口），挂管道对交互/非交互两种形态都生效 -->
<!-- 替代方案: NonInteractive Step 链（只覆盖非交互）、独立 CLI 命令（需用户手动触发，违背确定性目标） -->
<!-- 验证: P4 已落地 — 47 项 DToT 单测全绿；中间件经 node factory `query-pipeline:dtot-precheck-mw` 接线，Pipelines.Tests 查询链路 5 项绿 -->

## 8. 详细契约设计（深化）

### 8.1 状态机定义文件 —— 与提示词同为 yml、但不放 prompts 目录

提示词 yml 管"模型看到什么文字"，状态机 yml 管"机器怎么转移"，两者职责不同，目录分离：

```
resources/
├── prompts/          # 模型内容（§3）
└── dtot/
    ├── state_machine.yml   # D-ToT 图定义（节点 + 结构化谓词）
    └── policy.yml          # L2 换向门阈值（次数上限/证据必填/超时）
```

`resources/dtot/state_machine.yml`（完整版）：

```yaml
id: dtot-precheck
version: 1
entry: dtot.receive
budget:
  total_ms: 3000            # 整机确定性预算，超时直接放行 L1
  max_llm_calls: 1          # 只有 S3 允许一次有界调用
  max_turns_at_s3: 2        # S3 追问最多跨 2 轮，超限降级为直接回显

nodes:
  - id: dtot.receive
    kind: deterministic
    outputs: [task_description, task_signal]
    transitions:
      - when: { fact: task_signal, op: eq, value: "task" }
        to: dtot.check.history
      - when: { fact: task_signal, op: eq, value: "non_task" }
        to: __pass__            # 非任务消息（闲聊/追问细节）直接放行旧链路

  - id: dtot.check.history
    kind: deterministic
    tools: [git_log_search, docs_fulltext_search, memory_search]
    tool_mode: parallel
    timeout_ms: 1500
    outputs: [history_hits, history_evidence, history_sources]
    transitions:
      - when: { fact: history_hits, op: gt, value: 0 }
        to: dtot.verify.completion
      - when: { fact: history_hits, op: eq, value: 0 }
        to: dtot.echo            # 标记 is_new_task=true

  - id: dtot.verify.completion
    kind: deterministic
    tools: [symbol_grep, test_file_probe]
    timeout_ms: 1000
    inputs: [task_description, history_evidence]
    outputs: [completion_verdict, completion_evidence]
    transitions:
      - when: { fact: completion_verdict, op: in, value: ["fully", "partial"] }
        to: dtot.clarify.intent
      - when: { fact: completion_verdict, op: eq, value: "absent" }
        to: dtot.echo            # 历史文档提到但代码已不存在：按新任务处理

  - id: dtot.clarify.intent
    kind: llm_bounded
    prompt: dtot.clarify_intent
    max_tokens: 512
    inputs: [task_description, history_evidence, completion_verdict]
    outputs: [intent_kind, intent_reason]
    transitions:
      - when: { fact: intent_kind, op: in, value: ["purpose", "defect", "requirement_change"] }
        to: dtot.echo
      - when: { fact: parse_ok, op: eq, value: false }
        to: dtot.clarify.fallback   # 输出不合枚举：转纯问句

  - id: dtot.clarify.fallback
    kind: user_interaction
    outputs: [intent_kind]
    transitions:
      - when: { fact: intent_kind, op: not_empty }
        to: dtot.echo

  - id: dtot.echo
    kind: deterministic
    inputs: [history_evidence, completion_verdict, intent_kind]
    outputs: [echo_checklist, info_sufficient]
    transitions:
      - when: { fact: info_sufficient, op: eq, value: true }
        to: dtot.dispatch
      - when: { fact: info_sufficient, op: eq, value: false }
        to: dtot.check.history    # 补检索，全局仅允许 1 次回边

  - id: dtot.dispatch
    kind: deterministic
    inputs: [is_new_task, intent_kind, echo_checklist]
    transitions:
      - when: { fact: is_new_task, op: eq, value: true }
        to: __pass__              # 新任务：正常进入 L1 DAG / 旧链路
      - when: { fact: intent_kind, op: eq, value: "purpose" }
        to: __short_circuit_echo__  # 现状回显，不调用 LLM 规划
      - when: { fact: intent_kind, op: in, value: ["defect", "requirement_change"] }
        to: __pass__              # 带确认意见进入 L1
```

保留字：`__pass__`（放行旧链路）、`__short_circuit_echo__`（确定性短路回显）、`__fail_open__`（任何异常超时统一落此）。

### 8.2 谓词 DSL —— 结构化三字段，禁止字符串表达式

**决策**：转移条件用 `{ fact, op, value }` 结构化三元组，**不实现表达式解析器**。理由：AOT 安全（无 `dynamic`/反射/脚本引擎）、可穷举单测、加载期即可校验 `fact` 是否由上游 `outputs` 声明（fail-closed，防"引用了没人产出的变量"）。

```
op 枚举（全量，不扩展）：
eq | ne | gt | gte | lt | lte | in | not_in | is_empty | not_empty | exists | not_exists
```

求值器签名：`bool Evaluate(Predicate p, IReadOnlyDictionary<string, FactValue> facts)`，`FactValue` 为 `string | int | bool | string[]` 的轻量联合（用 struct + Kind 枚举，不用 `object`，AOT 友善）。

加载期校验（`DToTGraphValidator`）：
1. `entry` 节点存在、所有 `to:` 目标存在（或为保留字）；
2. 每条 `when.fact` 必须在该节点或其祖先的 `outputs` 中声明；
3. 同一节点内谓词不得重叠到不可判定（对枚举型 fact 做穷尽性检查：必须覆盖全部取值或有 fallback）；
4. 回边计数 ≤ 1（`dtot.echo → dtot.check.history` 唯一一条）；
5. 图中不存在环（除声明的回边）。

### 8.3 DTO 契约（AOT：JsonContext + RelaxedJsonSerializer，ADR 0133）

```csharp
// 单条证据 —— 每次转移必带，禁止"无证据转移"
internal sealed record EvidenceRecord(
    string NodeId,        // 产证节点
    string Source,        // git | docs | memory | code | test
    string Query,         // 实际执行的检索式/命令（可复现）
    int HitCount,         // 命中条数
    string[] TopRefs);    // 前 N 条 文件:行号 / commit hash

internal enum CompletionVerdict { Absent, Partial, Fully }
internal enum IntentKind { Unknown, Purpose, Defect, RequirementChange }

internal sealed record EchoChecklistItem(
    string CheckName,     // "任务是否已实现过"
    string Verdict,       // 一行结论
    EvidenceRecord[] Evidence,
    bool Passed);

internal sealed record DirectionChange(      // L2 换向 artifact
    string NodeId,
    string Obstacle,                          // 受阻事实
    string RootCause,                         // 必须解析出的原因（空 = 门不放行）
    string WhyNewDirectionAvoidsIt,
    int ChangeIndex);                         // 第几次换向

internal sealed record DToTStateSnapshot(
    string SessionId,
    string StateId,
    string CurrentNodeId,
    Dictionary<string, FactValue> Facts,
    List<EvidenceRecord> Evidence,
    List<DirectionChange> DirectionChanges,
    int S3Turns,
    DateTimeOffset UpdatedAt);
```

落盘：`RelaxedJsonSerializer.Serialize(snapshot, DToTJsonContext.Default.DToTStateSnapshot)`，原子写（temp + move），模式与 [WorkflowStateStore.cs](file:///d:/project/w1/modules/storage/scheduling/storage/WorkflowStateStore.cs#L38-L58) 一致。

### 8.4 中间件集成契约

管道是 profile 数据驱动的，**接线零代码改动**：

`resources/profiles/base.yaml` 的 `query-pipeline.nodes` 插入：

```yaml
      - id: dtot-precheck-mw
        priority: 150        # 在 crash-snapshot(50)/rate-limit(100) 之后，在 usd-budget(200) 之前
```

选 150 的理由：前置检查必须在**任何预算记账与 LLM 调用之前**，否则"已实现过"的短路仍会先扣预算；同时必须在限流之后，避免检索工具被刷。

实现类（放 `modules/cognition/brain_query/query2/dtot/`）：

```csharp
[Register(typeof(IQueryMiddleware), ServiceLifetime.Singleton)]
public sealed partial class DToTPreCheckMiddleware : ServiceEntity, IQueryMiddleware {
    // 失败必须放行：D-ToT 是增强，不是关卡（对应"开心路径"哲学）
    public ErrorBehavior OnError => ErrorBehavior.Continue;

    public async Task InvokeAsync(QueryMiddlewareContext context, MiddlewareDelegate<QueryMiddlewareContext> next, CancellationToken ct) {
        // 1. 开关关闭 → 直接 next
        // 2. 会话快照存在且 CurrentNodeId == dtot.clarify.intent → 恢复 S3 继续
        // 3. 否则从 entry 跑图
        // 4. 结局为 __short_circuit_echo__ → PublishOutput(回显文本) + 不调用 next（真短路）
        // 5. 结局为 __pass__ / __fail_open__ / 任何异常 → await next(context, ct)
    }
}
```

**短路语义**：`short_circuit` 分支通过 `context.PublishOutput(...)` 输出确定性回显并**不调用 `next`**——本轮零 LLM 调用。这是"已实现过的任务不重新规划"的硬保证，不依赖提示词说服模型。

**S3 跨轮恢复**：S3 需要用户回答，而 middleware 内不能弹交互。做法是 **S3 直接短路输出三个问题并结束本轮**，快照停在 `dtot.clarify.intent`；用户下一条消息到达时，快照命中该节点，把新输入作为 `intent_answer` 消费后继续走图。这正好实现"在该插入的时候打断并插入要求"，且打断点由状态机声明、不是模型自由决定。

**预算**：`budget.total_ms=3000` 覆盖 S0-S2 的确定性检索；超时记录 `[DTOT-TIMEOUT]` 并走 `__pass__`。

### 8.5 环境变量与开关

`JccEnvVar`（[JccEnvVar.cs](file:///d:/project/w1/modules/abstractions/abstractions_primitives_configuration/src/app_data/JccEnvVar.cs)）新增三项，均带 `SubCommandInfo`：

| 枚举成员 | 环境变量 | 语义 |
|---|---|---|
| `PromptExternalDir` | `JCC_PROMPT_DIR` | 外部提示词目录，同名覆盖内嵌 yml（对齐 `JCC_PROFILE_DIR`） |
| `DToTEnabled` | `JCC_DTOT` | 三态：未设置=默认启用，`1/true/yes`=启用，`0/false/no`=禁用 |
| `DToTStateDir` | `JCC_DTOT_STATE_DIR` | 状态快照目录覆盖（默认会话目录下 `dtot/`） |
| `DToTMutableStateDir` | `JCC_DTOT_DIR` | 外部状态机/策略 yml 目录，同名覆盖内嵌（调阈值不重编译） |

**门面分层（已决策并落地，见 [ADR 0174](../../implemented/adr/component_strategy/0174-feature-flag-facade-layering.md)）**：跨层开关门面与枚举下沉 `JoinCode.Abstractions.Configuration.FeatureFlags`（`JccFeatureFlags` + `JccFeatureFlag`，当前含 `DToT`/`DebugLog`）；原 `NativeTui.Core.JccFeatureFlags` 更名 `TuiDisplayFlags`，只承载鼠标追踪/hover/点击展开三项渲染局部开关，`NativeTui.Core` 零 ProjectReference 保持不变。

决议：D-ToT 中间件直接消费 `JccFeatureFlags.DToTEnabled`（原内部 `DToTFeatureSwitch` 已归档），跨层开关不再各自解析环境变量。

### 8.6 SimpleYaml 能力边界（实现事实）

落位 `Abstractions.Primitives.Utils/src/yaml/SimpleYaml.cs`，基于 **YamlDotNet 表示模型**（仓库既有依赖），不做 DTO 绑定/反射：

| 提供 | 说明 |
|---|---|
| `ParseRoot(yaml, source)` | 解析并要求根为映射；语法错误带 `来源:行:列` |
| `TryGetScalar` / `RequireScalar` | 按 key 取标量（块字面量 `\|` 的换行保留在标量值里） |
| `TryGetInt` | 取整数，非法值抛错 |
| `GetScalarList` | 取 `- item` 序列，元素非标量即抛错 |
| `Fail` / `FailAt` | 统一错误格式 `[YAML-PARSE] {source}:{line}:{col} {msg}` |

失败一律 fail-closed：空文档、根非映射、必填缺失、类型不符都抛错并带位置；禁止静默降级为空（提示词变空极难察觉）。

### 8.7 测试策略（确定性 / 时序分离，按 AGENTS.md）

| 层 | 内容 | 方式 |
|---|---|---|
| 确定性 | 谓词求值器全部 op 的真值表；图校验器 5 条规则各一红测试；yml 解析器支持/不支持语法矩阵；占位符未声明报错；快照 round-trip | 表驱动单测，无 IO、无时钟 |
| 确定性 | 提示词 yml 迁移等价：对每个模板/分区，渲染结果与迁移前 C# 输出**逐字节比对** | 快照测试，基线在迁移前先落（§8.9-2） |
| 时序 | 短路不调用 `next`（用计数 spy）；S3 跨轮恢复；3000ms 超时放行；回边仅 1 次 | 注入 `IClockService` 假时钟 + 16 次重试抗 flaky |
| E2E | `jcc -p "<已实现功能的描述>"` 走 D-ToT 是否回显而非重新规划 | 真机 exe（ADR 0080） |

### 8.8 观测打点（`Diag.WriteLine`，受 `JCC_DEBUGLOG` 控制）

`[DTOT-ENTER]` `[DTOT-S0]` `[DTOT-S1]`（打出三路检索各自命中数）`[DTOT-S2]` `[DTOT-S3]` `[DTOT-ECHO]` `[DTOT-SHORT-CIRCUIT]` `[DTOT-RESUME]` `[DTOT-TIMEOUT]` `[DTOT-DIRECTION-CHANGE]` `[DTOT-FAIL-OPEN]`

调用链定位纪律：P4 落地时先用 `[DTOT-ENTER]` 验证 middleware 真的被执行（历史教训：猜入口猜错，见 AGENTS.md「调用链定位纪律」）。

### 8.9 三项开放问题的推荐决议

| # | 问题 | 推荐决议 | 理由 |
|---|---|---|---|
| 1 | S0 是否允许 LLM 兜底 | **纯规则，漏判放行** | 漏判只损失增强能力、无破坏性；LLM 兜底会给每条消息加开销并引入非确定性，违背"确定性状态机"初衷 |
| 2 | P3 快照基线取法 | **迁移前先落快照** | 40+ 分区逐个人工比对不可行；先落基线才能证明"只换载体不改内容" |
| 3 | 状态快照落盘位置 | **会话目录隔离** `{sessionDir}/dtot/{stateId}.json` | 与 GoalEngine 的会话隔离一致；跨会话不串味，语料天然按会话归档 |

## 9. 决策记录（补充）

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: 转移条件用结构化三元组 {fact, op, value}，不实现字符串表达式解析 -->
<!-- 原因: 无解析器/无动态求值 → AOT 安全；op 可穷举单测；加载期可校验 fact 来源，引用未声明变量直接 fail-closed -->
<!-- 替代方案: NCalc/Jint 类表达式引擎（AOT 不友好、引入依赖）、手写递归下降解析器（维护成本高、易被滥用成图灵完备） -->
<!-- 验证: 设计阶段，待 P1 表驱动单测 -->
<!-- 验证: P1-P2 已落地 — 谓词真值表 12 op 全覆盖，模板 yml 化 + 门禁 --strict 绿 -->

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: D-ToT 中间件 priority=150，且"已实现"分支真短路（PublishOutput 后不调用 next） -->
<!-- 原因: 前置检查必须在 usd-budget(200) 之前，否则短路仍先扣预算；真短路才是不依赖提示词说服模型的硬保证 -->
<!-- 替代方案: 先走完管道再由提示词约束（模型可能照样重新规划，问题 0.1-1 未解决） -->
<!-- 验证: 设计阶段，待 P4 用 spy 计数验证 next 未被调用 -->
<!-- 验证: P4 已落地 — DToTPreCheckMiddlewareTests 断言 purpose 分支 next 调用次数为 0 -->

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: S3 不弹交互，改为"输出三问 + 本轮结束 + 快照停在 S3 + 下轮恢复" -->
<!-- 原因: middleware 内无法弹 ask_user；把打断点交给状态机声明，才符合"只在确定边界插入" -->
<!-- 替代方案: 在 middleware 里直接调交互服务（阻塞管道、破坏流式语义） -->
<!-- 验证: 设计阶段，待 P4 跨轮测试 -->
<!-- 验证: P4 已落地 — DToTStateMachineTests 覆盖追问/恢复三分支/无法识别两次追问回退 -->

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: 状态机定义（DAG + 谓词）与提示词分目录：resources/dtot/ vs resources/prompts/ -->
<!-- 原因: 前者是机器执行逻辑，后者是模型阅读内容；混放会让"改提示词"被误认为"改行为"，也让外部覆盖语义混乱 -->
<!-- 替代方案: 全部塞进 prompts/（语义混淆）、状态机继续硬编码 C#（违背确定性可审计目标） -->
<!-- 验证: 设计阶段 -->
<!-- 验证: P4 已落地 — resources/dtot/{state_machine,policy}.yml 嵌入 + JCC_DTOT_DIR 覆盖 -->

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: L2 换向门的「换向」判定点定在 GoalGraphMutator 的动态改图（用户三选一确认） -->
<!-- 原因: 改 DAG 是运行期唯一确定性、可审计的「换方向」信号；模板/子图展开走 AddPlanned* 免门控，避免把计划内展开误判为换向 -->
<!-- 替代方案: neg_review/fix_neg 的 route 变化（只有两值，抓不到同一 route 内换思路）、模型输出文本关键词匹配（启发式，易漏判误判） -->
<!-- 验证: P5 已落地 — DirectionChangeGateTests 9 项（无根因拒绝/空根因拒绝/单 artifact 授权整节点/超限终止/计划展开豁免/策略加载）全绿，Clock.Tests 531 项回归绿 -->

## 11. 真机验收记录（ADR 0080，2026-12-01）

构建：`dotnet build modules/apps/cli/JoinCode.csproj -c Debug -m:1` → `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`
环境：`JCC_DEBUGLOG=1`、`JCC_DTOT_STATE_DIR=D:\project\w1\.xxx\dtot-state*`、`SENSENOVA_API_KEY=dummy-not-a-real-key`（假 key 只用于让前置门禁通过，不会真实调用模型）

| 场景 | 命令 | 实测证据 | 结论 |
|------|------|---------|------|
| 已有实现任务 → S3 追问 | `jcc -p "实现 D-ToT 确定性前置检查状态机"` | `[DTOT-ENTER]`→`[DTOT-S1] git=1, docs=7, is_new_task=False`→`[DTOT-S2] 完成度=Fully: git grep ... 23/4`→`[DTOT-S3]`；stdout 输出三问+证据；`Total: 596ms`；exe 退出码 0，模型未被调用 | ✅ |
| 快照落盘 | 同上 | `.xxx\dtot-state\dtot_{sessionId}.json` 存在，含 `facts.task_description/completion_verdict` 与三条 probe evidence，`s3Turns=1` | ✅ |
| 全新任务 → 放行 | `jcc --input-format stream-json` 输入 `实现火星土壤光谱分析模块Qw7Xz9`（仓库中不存在的随机任务名；原记录的「量子纠缠缓存模块Zx9」会被本文档自身命中导致 docs=1 误判） | `[DTOT-S1] 0/0/0, is_new_task=True`→`[DTOT-ECHO] 信息充分=True`→`[DTOT-S5]`→`[DTOT-PASS]`→下游 LLM 401（假 key）；Pass 分支持久化快照（currentNodeId=dtot.dispatch，s3Turns=0） | ✅ |
| 跨轮 resume + purpose 真短路 | 同一进程两行 NDJSON：任务 + `1` | 第二轮 `[DTOT-RESUME] 命中 S3 快照`→`[DTOT-S5] intent=purpose`→`[DTOT-SHORT-CIRCUIT]`；`result.duration_api_ms=5`（未调用模型），stdout 为确定性回显 | ✅ |
| 开关关闭 | `JCC_DTOT=0 jcc -p ...` | 仅 `[DTOT-ENTER] 开关关闭（JCC_DTOT=0）→ 放行`，直接走下游客栈 | ✅ |

真机验收暴露并已修复的 4 类缺陷（均已补红→绿测试）：

1. **S1/S2 超时导致前置检查失效**：真实仓库里 S2 逐文件读 6000 个 .cs 超过预算；冷启动时 S1 的 docs 逐文件扫描也会吃掉 2.5s+。改为 `git grep -l -i -F` 单进程检索（S1 docs 与 S2 代码共用同一助手），docs 仅统计 `docs/implemented`、`docs/proposed` 下的 `.md`；git 不可用才退回扫描。实测 `[DTOT-S1-TIME] git=123ms, docs=105ms, memory=0ms`，S2 命中 22 代码 + 5 测试。预算 3000ms → **6000ms**（典型仍 <600ms，留出冷缓存余量）。
2. **下游异常被 D-ToT 吞掉并重放 next**：原实现把 `await next(...)` 写在 try 内，下游 LLM 401 被 catch 捕获后又调用一次 next → 抽到 try/catch 之外（`passThrough` 标志），新增 `DownstreamException_PropagatesWithoutReplayingNext` 断言 next 恰好调用 1 次。
3. **注入的 `<system-reminder>` 污染关键词**：上游 ReminderInjection 把提醒追加到用户消息，S2 关键词里出现 `system-reminder` 等噪声 → 中间件入口剥离 reminder 块；`VerifyCompletionAsync` 只从任务描述提取关键词（不再拼历史证据，避免 commit hash/`feat`/`docs` 等词把完成度抬高）。
4. **自动拉起的 jcchub.exe 继承调用方 stdout/stderr**：`jcc ... > log`、管道捕获与测试夹具会在 jcc 结束后继续等 EOF（hub 常驻握着句柄），表现为「jcc 跑完却挂住」；改为 `RedirectStandardOutput/Error=true` + 后台泵空丢弃，并显式持有 `Process` 句柄。另：一次性提示词 `-p` 与 `--non-interactive` 一律不读 stdin 确认（信任/引导/Provider 配置统一走 `CanPromptForTrust`），避免无人值守场景阻塞。

回归：DToT 单测 51 项绿；`Brain.Other.Tests` 全量 657 项绿。

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: S2 完成度验证改用 git grep -l 单次进程，文件系统扫描仅在 git 不可用时兜底 -->
<!-- 原因: 真机 3000ms 预算下逐文件读 6000 个 .cs 必然超时（实测超时后前置检查整体失效，等于功能没上线）；git grep 是 C 实现，23+4 命中全程 <600ms -->
<!-- 替代方案: 调大预算（治标，慢机器仍会超）、缩小扫描上限（漏检率上升）、预建代码索引（引入额外状态与失效问题） -->
<!-- 验证: 真机验收 S2 596ms 内完成；DToTProbeExecutorTests 2 项（一次 git grep 调用 + 退出码 128 时退回扫描）绿 -->

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: next 一律在 D-ToT 的 try/catch 之外调用，passThrough 标志决定是否放行 -->
<!-- 原因: 原实现 try 内含 await next，下游异常被 catch 兜住后又调一次 next → 下游逻辑重放（真机 LLM 401 触发）；D-ToT 只该保护自己的前置检查 -->
<!-- 替代方案: catch 里区分异常来源（脆弱）、让异常冒泡但保留日志（丢失 fail-open 语义） -->
<!-- 验证: DownstreamException_PropagatesWithoutReplayingNext 红→绿（断言 next 恰好 1 次且异常原样抛出）；真机日志中 LLM:RETRY 仅出现一次 -->

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: 中间件入口剥离 <system-reminder> 块，且 S2 关键词只取任务描述，不拼历史证据 -->
<!-- 原因: 上游 ReminderInjection 把提醒追加到用户消息，真机关键词出现 system-reminder；历史证据含 commit hash/feat/docs，会把完成度虚抬成 Fully -->
<!-- 替代方案: 关键词黑名单（持续追加噪声词，治标）、跳过 S2（丢失确定性完成度判定） -->
<!-- 验证: InjectedSystemReminder_IsStrippedFromTaskDescription 绿；真机 S2 关键词仅剩任务词 D-ToT|确定性前|...|查状态机 -->

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: 开关门面分层而非迁移单例 —— 跨层 JccFeatureFlags/JccFeatureFlag 下沉 abstractions，TUI 显示开关更名 TuiDisplayFlags 留在 Core -->
<!-- 原因: 链接源文件会在两个程序集产生同名类型（Host 同时引用必然 CS0433）；让 Core 引用 abstractions 会破坏零 ProjectReference 的刻意设定 -->
<!-- 替代方案: 链接 Compile（类型二义）、Core 加 ProjectReference（架构倒挂）、两套门面同名共存（调用方歧义） -->
<!-- 验证: ADR 0174；JccFeatureFlagsTests 18 项 + NativeTui.Tests 3399 项 + DToT 51 项绿；CLI 与 NativeTui.Host 均零警告编译 -->

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: S1 的 docs 检索也走 git grep，预算 3000→6000ms，并补 [DTOT-S1-TIME] 分段打点 -->
<!-- 原因: 冷启动 docs 逐文件读 384 个 .md 会吃掉 2.5s+，叠加 S2 直接撑爆 3s 预算 → 前置检查退化为永远 fail-open（功能等于没上线） -->
<!-- 替代方案: 只调大预算（docs 扫描随仓库增长继续恶化）、缩小 MaxDocFiles（漏检）、预建文档索引（额外状态与失效问题） -->
<!-- 验证: 真机 [DTOT-S1-TIME] git=123ms, docs=105ms；S1/S2 完整跑完并输出 S3，退出码 0；DToT 52 项单测绿 -->

<!-- 🤖 Auto Decision: 2026-12-01 -->
<!-- 决策: 自动拉起的 jcchub.exe 重定向 stdout/stderr 并后台泵空；Process 句柄由静态字段持有 -->
<!-- 原因: 子进程继承调用方 stdout 后，`jcc ... > log` / 管道 / 测试夹具永远等不到 EOF，表现为 jcc 跑完仍「挂住」；同时避免重定向管道写满阻塞 hub -->
<!-- 替代方案: 让 hub 继承输出（就是当前缺陷）、完全不重定向只丢弃（Win32 无对应能力）、hub 输出写日志文件（引入日志轮转职责） -->
<!-- 验证: 杀 hub 后真机运行 jcc -p，jcc 正常退出（ExitCode=0/10），hub 作为独立进程继续服务后续请求 -->

## 12. P1 实现记录

### 12.1 落位与关键决策

| 项 | 落位 | 决策与理由 |
|---|---|---|
| `SimpleYaml` | `modules/abstractions/abstractions_primitives_utils/src/yaml/SimpleYaml.cs` | 复用仓库既有 YamlDotNet 表示模型（`orders.yaml` 已在用），不新建包、不做 DTO 绑定 |
| `PromptResource` / `PromptResourceKind` / `PromptResourceCatalog` / `PromptResourceLoader` | 同项目 `src/prompts/` | 该程序集经 `Abstractions.Primitives` 被全部域传递引用，且 `IsAotCompatible` |
| 嵌入声明 | `Abstractions.Primitives.Utils.csproj` 三组 `EmbeddedResource` | `LogicalName` 扁平化为「前缀 + 文件名」→ 跨目录同名即构建失败 |
| 试点提示词 | `resources/prompts/dtot/clarify_intent.yml` | 按"先单文件验证再推广"纪律，用 D-ToT 真实需要的模板做首个样本 |
| 加载分层 | `Load(assembly, externalSources)` 纯内存 / `LoadFromDirectory` 才触盘 | 单测不需要临时目录，也不受文件系统影响 |
| 门禁 | `non_deliverables_tools/scripts/Verify-PromptYamlConsistency.py` + CI 步骤 | 当前形态：yml 自身校验（schema/文件名/占位符/content-or-blocks）+ 名称全局唯一；特性覆盖率检查已随 ADR 0175 移除 |

### 12.2 验证证据

- 单测：`PromptResourceLoaderTests` 13 项全绿（嵌入加载/渲染/缺参数/未声明参数/外部覆盖/外部新增/占位符未声明/文件名不一致/kind 非法/外部重名/目录不存在/缺失资源/语法错误）
- 单测：`JccEnvVarTest` 新增 4 个环境变量断言，19 项全绿
- 门禁正反用例：正常 1 个 yml → OK；注入探针 yml（未声明占位符 + 孤儿）→ 精准报出 2 条并 exit 1（探针已归档 `.xxx/`）

### 12.3 P1 未覆盖（均已在 §13/§14 处理）

- `[PromptTemplate]` / `[PromptSection]` 内容迁移（P2/P3）——已在 §14 收尾：`[PromptTemplate]` 与生成注册表整体移除，yml 成为唯一来源
- `PromptTemplateGenerator` 的 `ContentMember` 自动检测废弃——已在 §14 随生成器项目一并移除
- `JccFeatureFlags` 门面迁移：已按 ADR 0174 分层落地（跨层门面下沉 abstractions，TUI 显示开关更名 TuiDisplayFlags）

## 13. 设计偏差修复记录（2026-12-01 复核）

| # | 原偏差 | 修复 | 验证 |
|---|--------|------|------|
| 1 | 清单只构造不展示（PASS 分支仅日志） | `DToTPreCheckMiddleware.PublishChecklistIfAny`：PASS 且存在历史命中/意图时，向用户输出「逐条核对」清单，并 `AddSystemMessage` 注入下游模型上下文 | `DefectResume_PublishesChecklistToUserAndPassesThrough` + 真机 4 号场景 |
| 2 | 2b/2c 只追问不检索代码 | 新增节点 `dtot.verify.defect`：用用户对缺陷/变更的原话做 `git grep` 代码检索，产出 `defect_hits/defect_evidence` 并写入清单第 4 条 | `ResumeWithDefect_RunsCodeProbeAndEchoesEvidence` |
| 3 | yml 声明 `llm_bounded` 但运行时确定性解析 | yml 改为 `kind: deterministic`、删除 `prompt/max_tokens`、`max_llm_calls: 0`；`clarify_intent.yml` 删除未消费的 content/params，只保留 `questions` | `EmbeddedGraph_LoadsWithAllNodes`、提示词门禁 78 yml 全通过 |
| 4 | 中途插入要求无状态位（每轮从 S1 重来） | PASS/S3/短路均持久化快照；30 分钟内的非任务输入承接上一轮 `task_description+证据`，以 `\n补充要求: {input}` 合并后重跑 | `SupplementaryInput_CarriesPreviousTaskAndEvidence`、`StaleSnapshot_...` |
| 5 | 换向门只有「根因非空 + 次数」 | 硬门槛：obstacle 非空、why 非空、`evidenceRefs` 非空，且必须存在确定性受阻证据（同一 obstacle 重复 / 本节点已重试 / 图中有失败节点） | `DirectionChangeGateTests` 13 项（含 4 项新拒绝用例） |
| 6 | 回边次数注释与实现不一致 | yml 明确注释「全局只允许 1 次回边，第 2 次进入 S2 强制信息充分」 | `MissingEvidence_RetriesHistoryOnlyOnce` |
| 7 | 第二句才给任务的承接句被判 non_task | 补充要求路径强制 `task_signal=task`，不再因缺动词丢上下文 | `SupplementaryInput_...`（断言 TaskSignal=task） |

## 14. 本体化收尾（2026-12-01，ADR 0175）

§12.3 留下的两条（`[PromptTemplate]` 内容迁移、`PromptTemplateGenerator` 废弃）与「规则在 yml、代码只做解释器」的剩余项一并处理：

| 项 | 改动 | 可检索的文本来源 |
|---|---|---|
| 节点执行 | yml 节点新增必填 `handler`；`DToTNodeHandlers` 注册表按名派发，`DToTStateMachine` 删除 `switch (node.Id)`；加载期新增规则 0（handler 未注册即 fail-closed） | `resources/dtot/state_machine.yml`（8 个节点的 handler 一览） |
| 用户可见文案 | 清单/回显/追问前缀与证据尾注全部移入 blocks，运行时只替换 `{{参数}}`（`DToTTextCatalog`） | `resources/dtot/texts.yml` |
| 确定性词表 | 任务动词/代码标记/通用词/意图序号与关键词/匹配优先级移入 yml（`DToTKeywordCatalog` 注入 detector/parser/extractor） | `resources/dtot/keywords.yml` |
| 提示词元数据 | 删除 `PromptTemplate.Generator`、`PromptTemplateAttribute`/`PromptTemplateCategory`/`PromptTemplateGroupAttribute`、12 处标注、5 个 slnx 与 5 个 csproj 引用；生产调用改 `PromptResourceLoader.Default.GetContent(name)` | `resources/prompts/**/*.yml` 的 front matter 即元数据 |
| 门禁 | `Verify-PromptYamlConsistency.py` 去掉 `--strict/--strict-all` 与特性豁免，改为 yml 自身校验 + 名称全局唯一；CI 同步 | `non_deliverables_tools/scripts/Verify-PromptYamlConsistency.py` |

有意保留：MCP 的 `mcp_workflow` 5 条提示词仍走 `L.T(StringKey)`，因为 `LocalizerInitializer.Core.cs` 里是中英双份内容，迁 yml 会丢英文版本（详见 ADR 0175「替代方案」）。




