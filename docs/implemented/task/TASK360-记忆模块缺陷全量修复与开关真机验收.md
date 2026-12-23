# TASK360 记忆模块缺陷全量修复与开关真机验收

- 状态：已完成（含环境受限项说明）
- 日期：2026-12-24
- 范围：`modules/abstractions`、`modules/cognition`、`modules/guard`、`modules/storage/vault`、`modules/composition`、`modules/services/dream`、`modules/plugins`、`modules/apps/cli`、`modules/generators`、`modules/llm/agents_services_support`、`resources/*`、`docs/*`
- 设计依据：[ADR 0248](../adr/architecture/0248-memory-wiring-unified-entry-and-switches.md)（配套 [ADR 0247](../adr/architecture/0247-meta-memory-fixed-budget-write-contract.md)）

## 目标

把复核表仍标缺陷的记忆模块接线项全部修复并通过开关做关→开真机二值验收：ExtractMemories 路径/提示对齐、post-sampling 自动注册、remember 技能单写入口、Dream 元记忆落盘、`/memory` 目录与元记忆展示统一、`AgentMemoryService` 边界裁决；验收中额外发现并修复 Dream 命令注册到插件私有容器导致 `/dream` 不可达、MCP `skill_execute` 参数对象被 schema 误判为字符串清空两个真实接线缺陷。

## 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `JccFeatureFlag`/`JccFeatureFlags` + `flags.yaml`（50 项）+ `env_catalog.yaml`（+6）：`MemoryWiring` 总开关及 5 子开关，默认/fail_safe 均 true；`MetaMemory` 默认改 true | 各记忆入口与启动诊断 | 开关分级、默认值、回退语义清晰 | 真机启动 `[MEMORY-WIRING] master=True ... dreamPersist=True postSamplingCallbacks=4`；各子开关关→开见下表 |
| ExtractMemories 元记忆化：`extract_memories.yml` 新增 params 与 `meta_memory_update`；`ExtractMemoriesSection.BuildMetaMemoryUpdatePrompt`；`ExtractMemoriesCallback` 读取 `.jcc/MEMORY.md`、提示传入 `ForkOptions.TaskDescription`、`AllowedTools=[memory_meta_write]`、`MaxIterations=3`，关闭回退旧 `.jcc/memory` 模式 | 每轮 post-sampling 记忆提取 | 单一 `.jcc/MEMORY.md` 写入口，修复原 userPrompt 未传给 fork 的可用性缺陷 | `ExtractMemoriesCallbackTests` 8/8：新断言 `TaskDescription` 含 `memory_meta_write`、`AllowedTools` 精确单工具、元记忆模式读取规范路径；启动注册数 0→4 含该回调（静态注册表 context.yaml 4 个 `IPostSamplingCallback`） |
| `PostSamplingCallbackManager`：可选 `IServiceProvider`、`RegisteredCount`、幂等 `EnsureAutoRegistered()`（防重入+按实例去重）；`MagicDocsManager` 移除 manager 依赖防 DI 循环；`SessionInitStep` 启动调用并输出 `postSamplingCallbacks=N` | CLI/TUI 会话启动与每次 `FireAsync` | DI 容器内全部回调自动注册 | 真机 TUI 启动（`"/exit" | jcc`，`JCC_DEBUGLOG=1`）：`JCC_MEMORY_WIRING_POST_SAMPLING=0` → `postSamplingCallbacks=0`；`=1` → `postSamplingCallbacks=4`；`PostSamplingCallbackManagerTests` 2/2 |
| remember 技能：`SkillStep.ToolArguments`（结构化参数）+ `SkillExecutionMiddleware`/`SkillExecutor` 解析；`RememberSkill` 开关开启返回单 Tool 步骤 `memory_meta_write` + `content={{content}}`，关闭回退旧 `memory_save` 定义 | LLM `skill_execute` / 技能执行中间件 | 消除 `memory_save` 悬空引用，参数为合并后的完整元记忆正文 | 真机 `jcc mcp_call skill_execute`（cwd 夹具）：关 → `EXIT=1 工具不存在: memory_save`，无文件；开 → `EXIT=0 ... .jcc/MEMORY.md 16 字节`，文件内容 `元记忆规则A`；`RememberSkillTests` 2/2（定义 + 中间件参数传递） |
| MCP schema 生成器 + CLI：`Dictionary<string, JsonElement>` 映射为 `object`（原 string 导致参数被强制转换清空）；`RequiresWholeRegistry("skill_execute")` 保留全量工具注册表 | `jcc mcp_call skill_execute` 与所有字典参数工具 | 技能参数可传入且技能内工具可解析 | 真机修前 `缺少必需参数: content`/`工具 memory_meta_write 不存在`；修后 `skill_execute` 全链成功写入 `.jcc/MEMORY.md` |
| `/memory` 与 `MemoryPaths`：`GetDefaultBaseDirectory()` 开关开启返回 `~/.jcc/memdir`；`MemoryCommand.ResolveAutoMemoryDirectory` 统一解析；列表追加“元记忆（固定 2K）”与规范路径，`/memory open` 同步 | `/memory`、`/memory open`、CLI slash | 展示目录=存储目录，元记忆可见 | 真机 `jcc slash_call /memory`：关 → 自动记忆目录 `memories`，无元记忆条目；开 → `元记忆（固定 2K） D:\project\w1\.xxx\memory-wiring-accept\memory-cmd-on\.jcc\MEMORY.md` + 自动记忆目录 `memdir`、`[2] 元记忆 `；`/memory open` 关→`memories` / 开→`memdir`；`MemoryCommandTest` 54/54 |
| Dream 落盘：`DreamMetaMemoryStore`（读元记忆+transcript 摘录、构建提示、去围栏、空/超限拒绝、整篇写入）；`DreamPromptBuildMiddleware`/`DreamRecordTurnMiddleware`/`DreamFeature` 接线；prompt yml 新 block | `/dream`、自动 Dream 管线 | 输出经预算校验后落盘 `.jcc/MEMORY.md`，失败标记任务失败 | `DreamMetaMemoryStoreTests` + `DreamPluginTests` 13/13；开关关闭仍走旧单次补全不落盘 |
| Dream 命令可达性：`ICommandRegistry -> ChatCommandRegistry` 组合根别名；`WorkflowPluginHost.InitializeAsync` 优先写入宿主共享命令表并传入插件容器供解析 `IDreamFeature` | TUI/CLI 斜杠命令分发 | `/dream`、`/dream-tasks` 进入共享命令表 | 真机修前 `Command NOT FOUND: 'dream'` → 修后 `Command resolved: name=dream, type=LegacyCommandAdapter` + 输出 `=== 开始记忆整合（做梦） ===`（LLM 上游 401 见未验证项） |
| `AgentMemoryService` 作用域注释 + ADR 0248 裁决 | spawn 子代理记忆 | 明确仅服务子代理隔离记忆，不接入主代理 | 文档裁决 + 全仓编译；无行为变更 |
| 元记忆注入默认开启与顺序：`jcc prompt --section memory` 与 `jcc prompt` 段列表 | 每回合系统提示词 | 默认 `MetaMemory=true` 注入预算头；`memory` 在 `project_rules`/`external_rules` 之后 | 真机 `JCC_META_MEMORY=0` → 旧 `<memory source="MEMORY.md">` 无预算头；默认（=1）→ `<memory path=".jcc/MEMORY.md" used_bytes="30" max_bytes="2048" over_budget="false">` 与 `memory_meta_write` 指引；`jcc prompt` 段序 `project_rules` → `external_rules` → `memory` |

## 真机二值验收表（关 → 开）

原始输出保存在 `.xxx/memory-wiring-accept/logs/`；二进制 `D:\project\w1\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe`，夹具在 `.xxx/memory-wiring-accept/`。

| 行为 | 关闭（同一输入） | 开启（同一输入） | 差异判据 |
|---|---|---|---|
| remember 技能（`JCC_MEMORY_WIRING=1` + `JCC_MEMORY_WIRING_REMEMBER_SKILL=0/1`，`mcp_call skill_execute {"skill_name":"remember","parameters":{"content":"元记忆规则A"}}`） | `EXIT=1`：`工具不存在: memory_save`；夹具无 `.jcc/MEMORY.md` | `EXIT=0`：写入成功；`.jcc/MEMORY.md` 存在，16 字节，内容 `元记忆规则A` | 关=旧悬空工具失败不落盘；开=经 `memory_meta_write` 落盘 |
| post-sampling 自动注册（启动 `jcc` + `/exit`，`JCC_MEMORY_WIRING_POST_SAMPLING=0/1`） | `[MEMORY-WIRING] ... postSampling=True ...` 行 `postSamplingCallbacks=0`（子开关 False） | 同输入 `postSamplingCallbacks=4` | 注册数 0→4 |
| `/memory`（`JCC_MEMORY_WIRING_MEMORY_COMMAND=0/1`） | 默认列表无“元记忆（固定 2K）”条目，自动记忆目录末尾 `memories`；open → `...\.jcc\memories` | 列表含 `[1] 元记忆（固定 2K）`（cwd `.jcc/MEMORY.md`）、`[2] 元记忆 ` 与 `自动记忆目录 ...\.jcc\memdir`；open → `...\.jcc\memdir` | 目录统一为 memdir，元记忆可见 |
| 元记忆注入（`JCC_META_MEMORY=0` vs 未设置=默认 true，夹具 `.jcc/MEMORY.md` 30 字节） | `<memory source="MEMORY.md">` 旧格式、`## 写记忆`、无预算属性 | `<memory path=".jcc/MEMORY.md" used_bytes="30" max_bytes="2048" over_budget="false">` + `## 写元记忆` + `memory_meta_write` 指引 | 默认开启且路径/预算正确 |
| 注入段顺序（默认，`jcc prompt` 段列表） | — | `project_rules` → `external_rules` → `memory` | 元记忆位于 AGENTS.md 之后 |
| Dream `/dream` 命令（TUI stdin 单条 `/dream`） | 修前（命令未注册）`未知命令: /dream`、`Command NOT FOUND: 'dream'` | 修后 `Command resolved: name=dream` → `=== 开始记忆整合（做梦） ===` → 进入 `_dreamFeature.ExecuteAsync` 并到达 LLM 调用 | 命令可达且已接线到 DreamFeature |
| Dream 落盘开关（`JCC_MEMORY_WIRING_DREAM_PERSIST=0/1`） | 旧单次补全不落盘（单测覆盖回退分支） | 元记忆提示 + `DreamMetaMemoryStore.TryPersistAsync` 校验落盘（单测覆盖成功/超限/空/失败分支） | 因 LLM 上游 401，未取得真机落盘输出，见未验证项 |

## 验证记录

- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → 240 项目全部通过（最终日志 `.xxx/logs/build/20261224-065644-full.log`；过程中多轮修复生成器/分析器/测试后重建）。
- 单元测试（`--no-build --filter`，全部 exit 0）：
  - `RememberSkillTests` 2/2；`PostSamplingCallbackManagerTests` 2/2；`ExtractMemoriesCallbackTests` 8/8；`DreamMetaMemoryStoreTests|DreamPluginTests` 13/13；`MemoryCommandTest` 54/54。
- 复现的接线缺陷与修复：修前首次真机 `skill_execute` 报“缺少必需参数: content”（MCP schema 把字典映射为 string 并强制转换）→ 生成器映射 object；修后仍报“工具 memory_meta_write 不存在”（CLI 只加载单工具注册表）→ `RequiresWholeRegistry` 纳入 `skill_execute`；修后报“未收到参数 content”（实际执行走 `SkillExecutionMiddleware` 而非 `SkillExecutor`）→ 中间件共用结构化参数解析；修后真机落盘成功。
- 静态门禁（均 exit 0）：`Verify-DocMetadata.py`（224 份/222 ADR 索引对账通过）、`Verify-AdrNumbering.py`（243 ADR）、`Verify-TaskNumbering.py`（353 份）、`Verify-FeatureFlagCatalog.py`（50 开关/多级 29/1181 参数）、`Verify-EnvCatalog.py`（165 项）、`Verify-PromptYamlConsistency.py`（102 yml）、`Verify-PartCatalog.py`（nodes=276/services=940）、`Verify-ToolSurface.py`、`Verify-ToolExecutionPolicy.py`、`Verify-ToolParamNames.py`（36 项）、`Verify-ServiceClassification.py`（baseline=1091）、`Verify-NodeFactoryCoverage.py`、`Verify-NodeConsistency.py`、`Verify-JccaRegulation.py`、`Sync-OrgReferenceDocs.py --check`（5 份参考页最新）。
- 未验证路径及原因：
  - 真实 LLM 端到端：本机环境变量 `DEEPSEEK_API_KEY` 被上游 HTTP 401 拒绝，TUI `/dream` 能到达 LLM 调用但无法获得补全；因此 Dream 的“LLM 输出 → 落盘”与 ExtractMemories 的真实 fork 执行只由单元测试覆盖，未取得真机端到端成功输出。
  - `MetaMemory` 的旧验收证据（2K 截断/超限拒写/防绕过）沿用 TASK359，本轮改动仅把默认值从 false 改为 true 并重验注入关→开与顺序。
  - **注意**：`AgentMemoryService` 为纯设计边界收口，无代码行为改动。