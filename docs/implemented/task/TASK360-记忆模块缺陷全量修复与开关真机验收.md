# TASK360 记忆模块缺陷全量修复与开关真机验收

- 状态：已完成（含环境受限项说明与同日字符预算调整）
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

## 同日补充：按 WorkBuddy 字数限制调整记忆预算并核对分层

### 目标

用户反馈 2K 字节元记忆过少，要求按 WorkBuddy 的字数限制控制，并核对本仓是否已有 WorkBuddy 式记忆分层、如何做得更细腻。本日把已闭环的项目常驻元记忆从 2048 UTF-8 字节改为 40,000 Unicode 字符，并把查询期相关记忆召回层的总字符预算从默认 1500 调整为 2500；同时明确未实现的全局记忆与 Dream 主题目录分层。

### WorkBuddy 预算与本仓映射

| WorkBuddy 记忆层 | WorkBuddy 预算 | 本仓现状 | 本轮处理 |
|---|---|---|---|
| 项目记忆索引与标题 | ≤ 约 40,000 字符；正文按需读 | `.jcc/MEMORY.md` 项目常驻元记忆每回合全文注入；无独立主题正文文件 | 默认上限改为 40,000 Unicode 字符（按项目记忆索引+标题预算），仍要求内容精炼 |
| 全局记忆条目 | 与 Dreaming 主题目录共享约 20,000 字符；较新启用条目优先，放不下的旧条目跳过但最新条目始终保留 | 未实现：`~/.jcc/memdir` 有条目存储与类型，但没有“全局启用条目”整层注入与共享预算 | 列为缺口，不再用 2K 冒充该层 |
| Dreaming 主题目录 | 约 2,500 字符；详细条目按需读取 | 未实现独立 topics/entries/indexes；`Dream` 直接整篇合并进 `.jcc/MEMORY.md` | 查询期相关记忆召回 `MemoryRecallMiddleware.MaxTotalChars` 默认 1500→2500 字符作为目录/摘要层过渡 |
| 项目主题正文按需读取 | 按索引命中后读取对应主题文件 | 未实现；memdir 仅有 `memory_scan` 摘要预览（240 字符） | 列为后续分层设计第一批 |

### 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `MetaMemoryContract`：`MaxCharsParameterKey="MetaMemory.MaxChars"`、`GetMaxChars`、`CountChars`（Unicode 标量，emoji 记 1）、`TruncateToCharBudget` | 注入段 / 写工具 / 防御链 / Dream / 提取提示 | 字符口径唯一实现，移除 MaxBytes/CountBytes/TruncateToByteBudget | `MetaMemoryServiceTests` 3/3（含 emoji 字符数 5≠UTF-16 6≠UTF-8 16）；全仓编译 240 项目通过 |
| `MetaMemory.MaxChars` 默认 40000、`JCC_PARAM_META_MEMORY_MAX_CHARS`、`params-storage.yaml`、`env_catalog.yaml`、`params.md`、`env-vars.md` | 所有预算消费点与启动诊断 | 默认 40000 字符；读侧超限截断+告警，写侧超限拒绝不落盘 | 真机启动 `[META-MEMORY] master=True inject=True writeTool=True guard=True maxChars=40000`；`docs/reference` 重新生成 |
| `MemorySection` + `memory.yml`：`used_chars/max_chars/over_budget` 与 `meta_recording` 提示 | 每回合系统提示词动态段 `memory` | 注入标签与录制引导改为字符口径；仍位于 AGENTS.md 之后 | 真机 `jcc prompt --section memory`：夹具 `元记忆规则A🙂` → `used_chars="7" max_chars="40000" over_budget="false"`；`JCC_META_MEMORY=0` 回退旧 `<memory source="MEMORY.md">` 无预算头 |
| `MetaMemoryService`（`MaxChars/CharCount/PreviousCharCount`）、`MetaMemoryToolHandlers`、`WriteDefenseService`、`MemoryCommand` | `memory_meta_write`、`guard-meta-memory`、`/memory` | 写/拒/防绕过/命令文案统一字符口径 | 真机 `mcp_call memory_meta_write` 默认 6/40000 字符成功；参数覆盖 `JCC_PARAM_META_MEMORY_MAX_CHARS=6` 下 7 字符拒写 `EXIT=1`、文件未创建；`/memory` 显示 `元记忆（项目常驻，上限 40000 字符）` |
| 提取/Dream 提示词：`extract_memories.yml`、`ExtractMemoriesPromptTemplate`、`dream_consolidation.yml`、`ConsolidationPrompt`、`DreamMetaMemoryStore`、`RememberSkill` | `ExtractMemoriesCallback`、`/dream`、`remember` 技能 | 子代理/Dream 提示的占用与上限参数改为字符，超限消息为字符 | 真机 `mcp_call skill_execute remember` → `元记忆已写入：6/40000 字符（写入前 0 字符）`，下一回合注入 `used_chars="6" max_chars="40000"`；`ExtractMemoriesCallbackTests` 8/8、`DreamMetaMemoryStoreTests` + `DreamPluginTests` 13/13、`RememberSkillTests` 2/2 |
| 相关记忆召回层 `MemoryRecallMiddleware.MaxTotalChars` 默认 2500 | 查询期自动召回动态系统消息 | 总字符预算与 WorkBuddy Dreaming 主题目录 2,500 字符对齐；仍 top 5、单条 240 字符摘要 | `MemoryRecallMiddlewareTests` 12/12（新增默认值断言 2500） |
| 文档：ADR 0247/0248 同步字符口径与分层缺口 | 规范与后续开发 | 现行规则不再保留 2K 字节描述；历史 TASK359 保持当时记录 | 文档门禁与引用检查通过 |

### 真机二值验收表（字符预算）

原始输出保存在 `.xxx/memory-char-accept/logs/`；夹具在 `.xxx/memory-char-accept/`；二进制 `D:\project\w1\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe`。

| 行为 | 关闭/小预算侧 | 开启/默认侧 | 差异判据 |
|---|---|---|---|
| 元记忆开关（`JCC_META_MEMORY=0/1`，夹具 10 个汉字） | `EXIT=0`：`<memory source="MEMORY.md">一二三四五六七八九十</memory>`，`## 写记忆`，无预算属性 | `EXIT=0`：`<memory path=".jcc/MEMORY.md" used_chars="10" max_chars="40000" over_budget="false">`，`## 写元记忆`，`40000 字符` 指引 | 开关控制新/旧语义 |
| 默认字符口径（默认参数，夹具 `元记忆规则A🙂`） | —（旧实现按 UTF-8 为 20 字节） | `EXIT=0`：`used_chars="7" max_chars="40000" over_budget="false"` | Unicode 字符数 7，不是 20 字节/8 UTF-16 码元 |
| 读侧超限（`JCC_PARAM_META_MEMORY_MAX_CHARS=6`，夹具 10 汉字） | 默认 40000 不超限 | `EXIT=0`：`used_chars="10" max_chars="6" over_budget="true"`，正文截断为 `一二三四五六`，附 `实际 10 字符 > 上限 6 字符` 告警 | 读侧截断并显式告警 |
| 写侧预算内（`memory_meta_write {"content":"元记忆规则B"}`） | — | `EXIT=0`：`元记忆已写入：6/40000 字符（写入前 0 字符）`；文件内容 `元记忆规则B` | 默认 40,000 字符预算真机可写 |
| 写侧超限（`JCC_PARAM_META_MEMORY_MAX_CHARS=6`，提交 7 字符） | 默认 40000 下 7 字符可写（单测覆盖） | `EXIT=1`：`提交内容 7 字符，超过固定预算 6 字符（超出 1 字符）；未写入任何内容`；`.jcc/MEMORY.md` 不存在 | 写侧硬拒绝且不落盘 |
| `remember` 技能与下一回合注入 | — | `EXIT=0`：`元记忆已写入：6/40000 字符`；随后 `jcc prompt --section memory` 出现 `used_chars="6" max_chars="40000"` 与 `元记忆规则R` | 技能→写入→下一回合注入同路径闭环 |
| 启动诊断（`JCC_DEBUGLOG=1`，`jcc` + `/exit`） | — | `[META-MEMORY] ... maxChars=40000`；`[MEMORY-WIRING] ... postSamplingCallbacks=4` | 生产读取默认参数 |

### 验证记录（字符预算补充）

- 全仓编译：`pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目`（日志 `.xxx/logs/build/20261224-mem-chars-full.log`）。
- 单元测试：`MetaMemoryServiceTests` 3/3；`MemoryPromptGuidanceTests` 5/5；`ExtractMemoriesCallbackTests` 8/8；`MemoryRecallMiddlewareTests` 12/12；`DreamMetaMemoryStoreTests` + `DreamPluginTests` 13/13；`RememberSkillTests` 2/2；`MemoryCommandTest` 54/54。
- 参数参考：`Sync-OrgReferenceDocs.py` 与 `Gen-UserReferenceDocs.py` 重新生成，`MetaMemory.MaxChars=40000`、`JCC_PARAM_META_MEMORY_MAX_CHARS` 已落 `docs/reference/params.md` / `env-vars.md`。
- 门禁（均 exit 0）：`Verify-DocMetadata.py`、`Verify-AdrNumbering.py`、`Verify-TaskNumbering.py`、`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-PromptYamlConsistency.py`、`Verify-PartCatalog.py`、`Verify-ToolSurface.py`、`Verify-ToolExecutionPolicy.py`、`Verify-ToolParamNames.py`、`Verify-ServiceClassification.py`、`Verify-NodeFactoryCoverage.py`、`Verify-NodeConsistency.py`、`Verify-JccaRegulation.py`、`Sync-OrgReferenceDocs.py --check`。
- 关闭→开启证据：`.xxx/memory-char-accept/logs/switch-off.txt`、`switch-on.txt`、`default-inject.txt`、`override-truncate.txt`、`write-ok.txt`、`write-over.txt`、`remember.txt`、`after-remember-inject.txt`、`memory-cmd.txt`、`startup-diag.txt`。
- 已知限制：40,000 字符预算的默认超限写拒绝只在单元测试用 40,001 字符验证；Windows 命令行参数上限约 32,767 字符，真机通过参数覆盖到 6 字符验证同一拒绝分支，默认 40,000 通过启动诊断与注入头真机验证。

### 后续更细腻分层（未实现，另行讨论）

1. **项目记忆索引 + 主题正文文件**：`.jcc/MEMORY.md` 只保留索引与一行摘要（≤ 40,000 字符），正文拆到 `.jcc/memory/topics/<topic>.md`；增加专用 `memory_topic_read` 按需读取，`ExtractMemories`/`Dream` 先更新主题文件再重建索引，写防御链同时保护主题目录。
2. **全局记忆层（20,000 字符）**：为 memdir 条目标记 `scope=global|project`、`enabled`、`updated_at`；每回合注入启用全局条目，按更新时间倒序填充，预算与 Dream 主题目录共享 20,000 字符，放不下的旧条目跳过，当轮最新条目始终保留（即使超长）。
3. **Dream 主题目录（2,500 字符）+ 按需条目读取**：独立于 `.jcc/MEMORY.md` 的 `topics/entries/indexes`，Dream 将候选先抽取到主题条目，再生成主题目录注入；查询期先看目录，命中后用 `memory_topic_read` 读详情，而不是把全文直接合并进项目元记忆。
4. **稳定的记忆快照**：同一会话内只有内容哈希变化、恢复会话或上下文压缩后才刷新动态记忆段，进一步降低重复注入成本；需要先完成前 1–3 项再评估。

## 同日补充：项目记忆索引 + 主题分层（ADR 0249）

### 目标与设计落点

按用户已批准方案，以 Claude Code 式 `.jcc/memory/MEMORY.md` 索引 + `.jcc/memory/<slug>.md` 主题正文为主线，叠加 WorkBuddy 预算优化层：索引硬上限 40,000 字符（超限写侧拒绝且主题/索引都不落盘）、软提醒 200 行 / 25,600 字节（只告警不阻断）；每回合只注入索引，主题正文按需读取；全局 20k 与 Dream 2.5k 层不在本轮范围。设计固定于 [ADR 0249](../adr/architecture/0249-project-memory-index-topic-layers.md)，全部行为挂在 `MetaMemory` 下新增子开关 `MetaMemoryTopicLayers`（`JCC_META_MEMORY_TOPIC_LAYERS`，默认 true）。

### 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `MetaMemoryContract`：索引/主题/归档路径、slug/title/summary 规范化、索引行渲染解析与增删、行数/字节统计、frontmatter、路径守卫（`IsMetaMemoryPath`/`IsIndexPath`/`IsTopicPath`/`IsMemoryDirectoryMarkdownPath`/`IsGuardedMetaMemoryPath`） | 注入/写工具/防御/Dream/提取/命令 | 唯一路径契约与 40,000 字符/软阈值口径 | `MetaMemoryServiceTests` + `MemoryTopicServiceTests` 13/13；真机注入与写入全链 |
| `MemoryTopicFiles`（Abstractions.Memory）+ `IMemoryTopicService`/`MemoryTopicService`（Core.Memdir，`resources/composition/services/memdir.yaml` 注册） | `MemoryTopicToolHandlers`、`RememberSkill`、`DreamMetaMemoryStore` | 写主题→重建索引→校验硬上限，超限整体失败；旧扁平存在且无索引时自动迁入 `legacy-core.md` 保留旧文件；归档移动到 `.jcc/memory/archive/<slug>.<UTC>.md` 并从索引移除 | 真机写/更新/归档/超限拒写/旧扁平迁移均通过；单测 13/13 |
| 新工具 `memory_topic_write(slug,title,summary,content,type?)` / `memory_topic_archive(slug)` + `MemoryTopicToolHandlers`，同步 `tool_catalog.yaml`/`cli_groups.yaml`/`tool_permissions.yaml`/`policies/system.yaml`/`system/node.yaml`/`help.txt` | LLM 工具调用与技能执行 | 两工具在 system 组可搜索、schema 正确、switch 关闭拒绝 | 真机 `mcp_search` 返回两工具；`mcp_schema` 必填四参数；关闭 EXIT=1 无文件、开启 EXIT=0 落盘 |
| `memory_meta_write` 主题模式拒绝并引导 `memory_topic_write`；关闭保留旧行为 | LLM 旧扁平写入口 | 防止写到不被注入的 `.jcc/MEMORY.md` | 真机主题默认 EXIT=1 且无文件；`JCC_META_MEMORY_TOPIC_LAYERS=0` EXIT=0 写 `.jcc/MEMORY.md` |
| `MetaMemoryContract` 软阈值参数 `MetaMemory.SoftMaxLines=200`、`MetaMemory.SoftMaxBytes=25600` + `params-storage.yaml`/`env_catalog.yaml` | `MemorySection` 注入告警 | 超软阈值只附加提醒，不阻断写入 | 真机 `JCC_PARAM_META_MEMORY_SOFT_MAX_LINES=2`：`soft_exceeded="true"` 且输出软提醒（3 行/137 字节 > 2 行/25600 字节） |
| `MemorySection` + `memory.yml`：`topic_extracted`/`topic_empty`/`topic_soft_notice`/`topic_truncated_notice`/`topic_legacy_notice`/`topic_recording`/`topic_recording_readonly` | 每回合系统提示词 `memory` 动态段（位于 AGENTS.md 之后） | 主题开启只注入 `.jcc/memory/MEMORY.md` 索引并标明 `topic_dir`，超 40,000 字符截断告警；索引缺失时读旧扁平并提示迁移；关闭回退扁平全文 | 真机同输入关→开：关显示 `FLAT-LEGACY-MARKER` 无 `memory_index`；开显示 `memory_index path=".jcc/memory/MEMORY.md" used_chars="81" max_chars="40000" lines="3" bytes="137"` 且不含主题正文；硬截断 `max_chars=40` 时 `over_budget="true"` 并截断告警；旧扁平单独存在时显示迁移提示 |
| `ExtractMemoriesPromptTemplate` + `extract_memories.yml` 增加 `topic_memory_update`；`ExtractMemoriesCallback` 主题模式读取索引与主题清单，`AllowedTools=[memory_topic_write,memory_topic_archive]`、`MaxIterations=5`，关闭回退旧模式 | post-sampling 自动提取回调 | 提示词与工具白名单对齐主题写入口 | `ExtractMemoriesCallbackTests` 9/9（含主题提示/工具白名单/旧扁平回退）；真实 LLM fork 受上游 401 限制未端到端 |
| Dream：`ConsolidationPrompt` + `dream_consolidation.yml` 增加 `meta_topic_system`/`meta_topic_user` 与 `BuildTopicMemoryPrompts`，`DreamMetaMemoryStore` 主题模式读取索引+全部主题正文，输出 `dream-digest.md` 后重建索引，超限拒绝不触碰索引 | `/dream` 整合 | 不再整篇覆盖索引，改为独立主题+重建索引 | `DreamMetaMemoryStoreTests` 8/8（主题提示读取、落盘 `dream-digest`、超限/空拒绝、开关回退）；真实 LLM 整合受上游 401 限制未端到端 |
| `RememberSkill` 3.0：主题模式四参数 `slug/title/summary/content` 调 `memory_topic_write`，关闭回退扁平 `memory_meta_write` 2.0，再关回退 legacy 1.0 | LLM `skill_execute remember` | 技能定义与开关联动 | 真机关→开：关写 `.jcc/MEMORY.md`；开写 `.jcc/memory/remember-test.md` 并生成索引；`RememberSkillTests` 3/3 |
| 写防御 `WriteDefenseService.GuardMetaMemory`：主题开启保护旧扁平、索引、主题、归档全部 `.md`；关闭仅保护旧扁平（验收中发现关闭态仍误拦 `.jcc/memory/*.md` 且提示旧文案，已修复） | `write`/`edit`/写入防御链 | 防绕过且开关回退语义准确 | 真机：开时 `write` 对 topic/index/archive/flat 全部 EXIT=1（`MetaMemoryWriteGuard`）且内容不变、`edit` 被拒、`other.txt` EXIT=0；关时写 topic EXIT=0 放行、写 `.jcc/MEMORY.md` 仍被拒；`WriteDefense` 单测 23/23 |
| `MemoryCommand`：主题模式展示“元记忆索引（项目常驻，上限 40000 字符）”与“项目记忆主题目录（按需读取，含索引与主题）”，关闭展示旧扁平条目 | `/memory` 列表 | 展示与存储目录一致 | 真机 `/memory` 关→开：关仅旧条目 `.jcc/MEMORY.md`；开显示索引 `.jcc/memory/MEMORY.md` 与主题目录 `./.jcc/memory/`；`MemoryCommandTest` 54/54；`MemoryWiringFlagsTests` 1/1（新增开关断言） |
| 资源/文档：`flags.yaml`、`params-storage.yaml`、`env_catalog.yaml`、`doc_metadata.yaml`、`docs/README.md` 计数、`docs/reference` 生成物 | 配置加载、文档导航、CI 门禁 | 51 开关/1183 参数/168 环境变量；ADR 索引 223 | 全部门禁 exit 0；`Gen-UserReferenceDocs.py --check` 与 `Sync-OrgReferenceDocs.py --check` 通过 |

### 真机二值验收表（`JCC_META_MEMORY_TOPIC_LAYERS` 关 → 开）

原始输出保存在 `.xxx/memory-topic-accept/logs/`；夹具在 `.xxx/memory-topic-accept/`；二进制 `D:\project\w1\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe`。同一夹具/同一输入，除开关或预算参数外环境一致。

| 行为 | 关闭（或对比侧） | 开启（默认侧） | 差异判据 |
|---|---|---|---|
| 每回合注入（`jcc prompt --section memory`，夹具含旧扁平 `FLAT-LEGACY-MARKER`、索引 2 行 81 字符、主题正文 `TOPIC-BODY-SECRET-123`） | `EXIT=0`：注入旧扁平 `FLAT-LEGACY-MARKER`，无 `memory_index` | `EXIT=0`：`<memory_index path=".jcc/memory/MEMORY.md" topic_dir=".jcc/memory" used_chars="81" max_chars="40000" lines="3" bytes="137" soft_exceeded="false" over_budget="false">`，仅索引行、不含 `TOPIC-BODY-SECRET-123`，写记忆指引改为 `memory_topic_write`/`memory_topic_archive` | 开关控制索引注入与旧扁平全文 |
| 旧扁平只读兜底（仅 `.jcc/MEMORY.md=LEGACY-ONLY-FLAT-MEMORY`，主题开） | — | `EXIT=0`：`memory_index path=".jcc/MEMORY.md"` 显示旧正文，并附“当前读取的是旧版扁平…下次 memory_topic_write 自动迁入 legacy-core.md” | 旧数据可读且有迁移引导 |
| 软提醒（`JCC_PARAM_META_MEMORY_SOFT_MAX_LINES=2`） | 默认 200 行时 `soft_exceeded="false"` | `EXIT=0`：`soft_exceeded="true"`，附“当前 3 行 / 137 字节，超过建议上限 2 行 / 25600 字节”提醒，仍完整注入 | 软阈值只告警不阻断 |
| 读侧硬截断（`JCC_PARAM_META_MEMORY_MAX_CHARS=40`） | 默认 40000 时 `over_budget="false"` | `EXIT=0`：`used_chars="81" max_chars="40" over_budget="true"`，正文截断并附“实际 81 字符 > 上限 40 字符”告警 | 读侧截断在预算内并显式告警 |
| 工具发现/schema（`mcp_search memory_topic`、`mcp_schema memory_topic_write`） | — | `mcp_search` 返回 `memory_topic_write`、`memory_topic_archive`（共 668 工具）；schema `required=["slug","title","summary","content"]`，可选 `type` | LLM 可发现且参数契约正确 |
| 写主题（`mcp_call memory_topic_write` 同一 payload） | `EXIT=1`：“主题记忆工具未启用…未写入任何内容”，夹具无任何文件 | `EXIT=0`：“主题记忆已写入：.jcc/memory/build-rules.md（正文 16/40000 字符）；索引 1 行 / 62 字节 / 36/40000 字符”；生成 `build-rules.md` 与 `MEMORY.md`；随后注入含索引标题但不含正文 | 关闭拒绝零落盘；开启写主题并重建索引 |
| 更新主题与归档（同一夹具先写 `deploy-rules`，再 `memory_topic_archive {"slug":"build-rules"}`） | `EXIT=1`：“主题记忆工具未启用…未做任何修改”，索引仍 2 行 | 更新成功索引 2 行 70 字符；归档 `EXIT=0`：“主题已归档：.jcc/memory/build-rules.md → .jcc/memory/archive/build-rules.20261223T235653Z.md；索引 1 行”，索引只剩 `deploy-rules`，归档文件存在 | 归档移动不删除、索引同步移除 |
| 写侧索引硬超限（`JCC_PARAM_META_MEMORY_MAX_CHARS=80`，标题+100 字摘要重建索引 127 字符） | 同一 payload 默认 40000：`EXIT=0` 写入 127/40000 字符，生成主题与索引 | `EXIT=1`：“索引写入失败：重建后索引 127 字符，超过固定预算 80 字符（超出 47 字符）；未写入主题与索引”；夹具无任何文件 | 超限主题与索引都不落盘，提示 AI 精简 |
| 旧扁平迁移（仅 `.jcc/MEMORY.md=OLD-FLAT-CONTENT`，写 `rules` 主题） | — | `EXIT=0`：生成 `.jcc/memory/legacy-core.md`、`rules.md`、`MEMORY.md`（2 行：旧版项目元记忆 + 项目规则），旧 `.jcc/MEMORY.md` 保留原文 | 首次写入自动迁移且不删旧文件 |
| 旧写工具 `memory_meta_write`（`{"content":"旧版扁平元记忆写入"}`） | `EXIT=0`：写入 `.jcc/MEMORY.md`（9/40000 字符） | `EXIT=1`：“主题分层模式已启用…请改用 memory_topic_write…未写入任何内容”，无文件 | 防止主题模式下写入不被注入的旧文件 |
| 通用写入防绕过（`mcp_call write`/`edit` 指向 `.jcc/memory/topic.md`、`MEMORY.md`、`archive/old.20261224.md`、旧 `.jcc/MEMORY.md`） | `write` 写 topic：`EXIT=0` 放行；写旧 `.jcc/MEMORY.md`：`EXIT=1` 仍被 `MetaMemoryWriteGuard` 拒绝 | topic/index/archive/flat 全部 `EXIT=1`、`reason=MetaMemoryWriteGuard`、文件保持 `ORIGINAL-*`；`edit` topic 被拒；`other.txt` `EXIT=0` 写入 `OTHER-OK` | 主题模式扩大保护范围且关闭时严格回退旧行为 |
| `/memory`（`jcc slash_call /memory`） | `EXIT=0`：显示“元记忆（项目常驻，上限 40000 字符）”`./.jcc/MEMORY.md`，无主题目录条目 | `EXIT=0`：显示“元记忆索引（项目常驻，上限 40000 字符）”`./.jcc/memory/MEMORY.md` 与“项目记忆主题目录（按需读取，含索引与主题）”`./.jcc/memory/` | 展示与主题存储一致 |
| `remember` 技能（`mcp_call skill_execute`） | `EXIT=0`：只传 `content` 时写 `.jcc/MEMORY.md`（“元记忆已写入：7/40000 字符”） | `EXIT=0`：传 `slug/title/summary/content` 时写 `.jcc/memory/remember-test.md` 并生成索引（“主题记忆已写入…索引 1 行 / 77 字节 / 49/40000 字符”） | 技能参数与写入口随开关切换 |
| ExtractMemories / Dream 主题链路 | 扁平回退由单测覆盖 | 提示词构建、读取索引+主题、落盘 `dream-digest.md`、超限/空拒绝由单测覆盖；真实 LLM 调用受上游 401 限制未端到端 | 真机不可用，不冒称 LLM 全链通过 |

### 验证记录（索引 + 主题分层）

- 全仓编译：`pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -IncludeUntracked` → `[build] 通过：240 个项目`（最终日志 `.xxx/logs/build/20261224-080433-full.log`）。
- 单元测试（`--no-build --filter`，全部 exit 0）：`MetaMemoryServiceTests|MemoryTopicServiceTests` 13/13、`MemoryPromptGuidanceTests` 8/8、`ExtractMemoriesCallbackTests` 9/9、`RememberSkillTests|MemoryWiringFlagsTests` 4/4、`DreamMetaMemoryStoreTests` 8/8、`MemoryCommandTest` 54/54、`WriteDefense` 23/23。
- 静态门禁（全部 exit 0）：`Verify-ToolSurface.py`、`Verify-ToolExecutionPolicy.py`、`Verify-ToolParamNames.py`、`Verify-PromptYamlConsistency.py`、`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Verify-PartCatalog.py`、`Verify-ServiceClassification.py`、`Verify-NodeFactoryCoverage.py`、`Verify-NodeConsistency.py`、`Verify-DocMetadata.py`、`Verify-AdrNumbering.py`、`Verify-TaskNumbering.py`、`Verify-JccaRegulation.py`、`Verify-ToolGroupNodes.py`、`Verify-CliNodeInheritance.py`、`Verify-SlashCommandPolicies.py`、`Verify-ExecutionToolRegistry.py`、`Sync-OrgReferenceDocs.py --check`、`Gen-UserReferenceDocs.py --check`。
- 验收中修复的真实缺陷：`GuardMetaMemory` 原先把 `.jcc/memory/*.md` 写死进守卫，导致 `MetaMemoryTopicLayers=0` 时仍拒绝通用写入且错误提示旧扁平路径；修复为先判断开关，关闭时仅保护 `.jcc/MEMORY.md`。修复后重跑真机：关→`EXIT=0` 放行 topic、旧扁平仍被拒；开→topic/index/archive/flat 全被拒。
- 文档/生成物：`docs/README.md` 计数更新为 implemented/adr 223、architecture 59；`docs/reference` 的 `params.md`/`modules.md`/`env-vars.md` 等重新生成；`env_catalog.yaml` 移除遗留“2K”旧文案并更新 remember 技能说明。