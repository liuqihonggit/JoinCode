# 0248. 记忆布线统一：分层真相、单写入口与开关族

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：ADR 0247 落地了固定 2K 元记忆本体，但周边记忆入口仍是悬空/割裂接线——`remember` 技能引用不存在的 `memory_save`；`ExtractMemoriesCallback`/`SessionMemoryExtractionCallback` 未注册进 `PostSamplingCallbackManager`；`ExtractMemories` 写 `.jcc/memory/` 与注入读取 `.jcc/MEMORY.md` 错位；`/memory` 展示 `~/.jcc/memories` 与实际 memdir `~/.jcc/memdir` 不一致；Dream 整合只做单次补全无落盘；插件命令注册钩子写入插件私有容器导致 `/dream` 在 TUI 不可达；`skill_execute` 的 `parameters` 字典被 MCP schema 误标为 `string` 并被类型强制转换清空，导致技能参数不可用。
> 触发条件：实现或修改元记忆/会话记忆/长期记忆入口（`remember` 技能、`ExtractMemoriesCallback`、`PostSamplingCallbackManager`、`/memory`、Dream 整合、`AgentMemoryService`、`skill_execute` 参数分发、插件命令注册）时适用。
> 有效期：2027-12-24（到期按 0241 第四十一条复审，条件变化即重估）
>
> 上位规范：[JCC-A 条例 0241](0241-jcca-project-style-regulation.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md) · [ADR 0247](0247-meta-memory-fixed-budget-write-contract.md)

- 状态：accepted（2026-12-24）
- 日期：2026-12-24
- 决策者：项目负责人

## 1. 决策

### D1 记忆分层与唯一真相

- **项目常驻元记忆**：`.jcc/MEMORY.md` 是唯一每回合自动注入的正文（复用 `memory` 动态段，位于 `project_rules`/AGENTS.md 之后）；`MetaMemory` 总开关默认改为 `true`，预算按 `MetaMemory.MaxChars` 字符口径（默认 40000，对齐 WorkBuddy 项目记忆索引+标题上限，见 ADR 0247）。
- **长期可检索存储**：`~/.jcc/memdir`（`AppDataConstants.Paths.MemdirDirectory`）作为 `memory_*` 工具、`/memory` 与 memdir 服务的统一目录；`/memory` 列表同时展示“元记忆（项目常驻，上限 40000 字符）”与规范 memdir 目录，`/memory open` 打开同一目录。
- **会话工作态**：`.jcc/session-memory.md` 仍由 `SessionMemoryExtractionCallback` 维护，不并入元记忆。
- **子代理专属记忆**：`AgentMemoryService` 仅服务 spawn 子代理按 `agentType + scope` 隔离的私有记忆，不接入主代理每回合注入链；主代理记忆统一走本 ADR 的元记忆/ memdir 两层。

### D2 写入汇流：所有入口汇入元记忆

- `remember` 技能（`MemoryWiringRememberSkill` 开启）：单步骤 Tool 定义 `memory_meta_write`，结构化参数 `ToolArguments["content"]="{{content}}"`；技能执行中间件 `SkillExecutionMiddleware` 与 `SkillExecutor` 共用同一结构化参数语义，不再拼接 `input` 兜底。
- `ExtractMemoriesCallback`（`MemoryWiringExtractMeta` 开启）：读取 `MetaMemoryContract.ResolvePath(cwd)` 当前正文，用 `ExtractMemoriesSection.BuildMetaMemoryUpdatePrompt` 生成提示，**完整传入 `ForkOptions.TaskDescription`**（子代理实际指令），`AllowedTools=[memory_meta_write]`、`UseExactTools=true`、`MaxIterations=3`；关闭回退旧 `.jcc/memory/*.md` 主题文件模式。
- Dream 整合（`MemoryWiringDreamPersist` 开启）：`DreamMetaMemoryStore` 读取当前元记忆与会话 transcript 尾部摘录生成合并提示，校验输出去围栏/非空/`<= MaxChars`，超限或失败不落盘并把任务标记失败；成功整篇写入 `.jcc/MEMORY.md` 并记入 `touchedPaths`。
- 所有写入仍由 `memory_meta_write` / `MetaMemoryService` 的固定预算契约把关；`guard-meta-memory` 继续拦截通用文件工具改写该路径。

### D3 回调自动注册与命令/技能可达性

- `PostSamplingCallbackManager` 构造注入可选 `IServiceProvider`，`EnsureAutoRegistered()` 在启动与 `FireAsync` 前幂等注册容器内全部 `IPostSamplingCallback`；`SessionInitStep` 启动输出 `[MEMORY-WIRING] ... postSamplingCallbacks=N`。`MagicDocsManager` 不再依赖 manager 避免 DI 循环。
- 插件命令注册钩子优先写入宿主共享 `ICommandRegistry`（组合根提供 `ICommandRegistry -> ChatCommandRegistry` 别名），插件容器提供命令实现依赖；`/dream`、`/dream-tasks` 因此在 TUI/CLI 可见并可执行。
- MCP schema 生成器把 `Dictionary<string, JsonElement>` 映射为 `object`（原误判为 `string` 被类型强制转换清空）；CLI `mcp_call skill_execute` 保留全量工具注册表，使技能内工具步骤（如 `memory_meta_write`）可解析。

### D4 开关族与默认值

总开关 `MemoryWiring`（`JCC_MEMORY_WIRING`，默认 `true`，fail_safe `true`），子开关均默认 `true`、fail_safe `true`、父级 `MemoryWiring`：

| 开关 | 环境变量 | 关闭时回退语义 |
|---|---|---|
| `MemoryWiringRememberSkill` | `JCC_MEMORY_WIRING_REMEMBER_SKILL` | `remember` 回到旧多步骤 Prompt + `memory_save` 定义 |
| `MemoryWiringPostSampling` | `JCC_MEMORY_WIRING_POST_SAMPLING` | 不自动注册 `IPostSamplingCallback` |
| `MemoryWiringExtractMeta` | `JCC_MEMORY_WIRING_EXTRACT_META` | ExtractMemories 回到旧 `.jcc/memory` 主题文件模式 |
| `MemoryWiringMemoryCommand` | `JCC_MEMORY_WIRING_MEMORY_COMMAND` | `/memory` 回到旧 `~/.jcc/memories` 公式且不展示元记忆条目 |
| `MemoryWiringDreamPersist` | `JCC_MEMORY_WIRING_DREAM_PERSIST` | Dream 回到单次补全不落盘 |

### D5 验收与限制

- 关→开二值真机验收：`remember`（`skill_execute` 写 `.jcc/MEMORY.md`）、启动注册数（`postSamplingCallbacks=0→4`）、`/memory` 与 `/memory open`、元记忆注入及其在 `project_rules` 之后的位置、`/dream` 命令可达性；证据见 TASK360 与 `.xxx/memory-wiring-accept/logs/`。
- 已知受环境限制未完成端到端：真实 LLM 请求因本机 `DEEPSEEK_API_KEY` 被上游 401 拒绝，`ExtractMemoriesCallback` 的完整 fork 行为与 Dream 的“LLM 补全 → 落盘”链路由单元测试覆盖，未取得真机端到端成功输出；该两项不得声称已真机全链验收。

## 2. 替代方案与否决理由

- 新增多套记忆写入工具：会让 LLM 面对多个相近入口并绕开字符预算；统一复用 `memory_meta_write` 单写入口，其他入口只负责生成“合并后的完整正文”。
- 将 `AgentMemoryService` 并入主代理注入：其按 agentType+scope 的隔离语义与主代理全局元记忆冲突，且会引入第二份每回合注入；保留为子代理专属并明确边界。
- 在 `PostSamplingCallbackManager` 构造注入回调集合：与 `MagicDocsManager` 形成 DI 循环；改为可选容器惰性幂等注册。