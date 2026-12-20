# TASK325 — 说明与记忆纪律提示词落点

- 状态：completed（2026-12-21）
- 用户输入：「为了避免项目腐烂,任何说明和记忆可以推导的就不要写,不冗余,不冗长,只做重大和简单提示. 踩坑了要说明当前条件. 不要无条件信任记忆,尤其是性能优化上面,可能有一些方法被忽略. 当主代理遇到子代理犯错两次才记录问题,同样的,当前条件要写好. 你去落实到AGENTS.md以及项目中,看看哪些地方可以做这些提示词.」

## 1. 纪律与落点

| 纪律 | 落点 |
|---|---|
| 可推导的不写，不冗余不冗长，只留重大结论与简单提示 | `AGENTS.md` §2 记录纪律；`coding_philosophy.yml` 记录与记忆；`memory.yml` 写记忆；`extract_memories.yml` what_not_to_save；`session_memory.yml`；`dream_consolidation.yml`；`magic_docs.yml`；`MemorySection.cs` 接入 recording 块；`RememberSkill.cs`；`docs/README.md` 记录原则 |
| 踩坑写清当前条件 | `AGENTS.md` §2 / §3.2-6；`coding_philosophy.yml`；`memory.yml`；`extract_memories.yml` body_structure + what_not_to_save；`session_memory.yml` 错误与修正/学习心得；`dream_consolidation.yml`；`magic_docs.yml`；`0079-anti-pattern-examples.md` 收录门槛；`docs/README.md`；`RememberSkill.cs` |
| 不无条件信任记忆，尤其性能优化可能漏方法 | `AGENTS.md` §2；`coding_philosophy.yml`；`memory.yml` trusting_recall；`performance_audit.yml`；`coding_config.yml` 效率；`doing_tasks.yml` 问题解决优先级链；`extract_memories.yml`；`dream_consolidation.yml` |
| 主代理遇子代理同类错误两次才记录并写清条件 | `AGENTS.md` §2；`coding_philosophy.yml`；`agent_tool.yml` subagent_usage_guidance；`coordinator.yml` 工作者失误处理；`extract_memories.yml`；`0079-anti-pattern-examples.md`；`docs/README.md` |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 常驻/关键词提示词段落 6 个 | `resources/prompts/sections/**` 嵌入资源 → 系统提示词注入 | ✅ `coding_philosophy` / `performance_audit` / `coding_config` / `doing_tasks` / `agent_tool` / `coordinator` 正文更新 | ✅ 快照刷新仅含预期差异；`jcc prompt --section` 真机输出命中（§3）；`Brain.Prompts.Tests` 238/238 |
| 记忆提示词 5 个 + 动态 memory 段 | `MemorySection` / `ExtractMemoriesSection` / `SessionMemoryPromptTemplate` / `ConsolidationPrompt` / `MagicDocsPromptTemplate` | ✅ `recording` 新块、`what_not_to_save`、`body_structure`、session skeleton 更新 | ✅ 真机 `jcc prompt --section memory` 1826 bytes 命中；MockServer 真运行 dump 命中（§3）；新增回归测试通过 |
| C# 装配、快照作用域修复与内置 remember 技能 | `DefaultSystemPromptProvider.BindSnapshot`、`MemorySection.GetContentAsync`、`RememberSkill.CreateDefinition` | ✅ 修复 GetSections 迭代器释放快照作用域导致 memory / environment 等依赖 `PromptConfigSnapshot.Current` 的段返回 null 的问题；追加 `recording` 块；提取提示补条件 | ✅ 全仓 239 项目编译 0 警告 0 错误；`dotnet build JoinCode` 成功；真机 dump 含完整记忆段 |
| ReAct 入口与回归守护 | `preprocess-prepare-pipeline` → `SystemPromptMiddleware` → `QueryLoopMiddleware` → `QueryEngine`；`QueryProfileConsumptionTests` | ✅ 每回合在 preprocess 重建静态+动态系统消息；新增 profile 节点与顺序断言防止 `system-prompt-mw` 被静默移除 | ✅ 真机 ReAct 两轮（工具调用→结果回传→最终答复，MockServer `Request #0/#1`）第 2 次调用前客户端 dump 仍命中全部新规则；`Pipelines.Tests` 5/5 |
| 项目规则与文档治理 | `AGENTS.md` §2 记录纪律、`docs/README.md` 记录原则、`0079` 收录门槛 | ✅ 三条均为短提示，不增新文档层级 | ✅ `Verify-PromptYamlConsistency.py`、`Sync-CatalogDocs.py --check`、`Verify-TaskNumbering.py` 通过 |

## 3. 验收记录（2026-12-21）

- `pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed`：改动命中资源生成输入 11 个文件，自动升级全仓编译 → `[build] 通过：239 个项目，用时 03:32.49`。
- `dotnet build modules\apps\cli\JoinCode.csproj` → `0 个警告 0 个错误`。
- `dotnet test modules\cognition\brain_prompts_tests\Brain.Prompts.Tests.csproj` → `已通过! - 失败: 0，通过: 238，已跳过: 0，总计: 238`（含新增 3 条：memory 段渲染、提取提示词、Provider 段落枚举后保留快照作用域回归）。
- `dotnet test modules\services\dream_tests\Dream.Tests.csproj --filter DreamPromptTemplatesTests` → `通过: 1`。
- `dotnet test modules\cognition\brain_context_tests\Brain.Context.Tests.csproj --filter ExtractMemoriesCallbackTests` → `通过: 6`。
- `python non_deliverables_tools/scripts/Verify-PromptYamlConsistency.py` → `[PROMPT-GATE] OK 99 个 yml 全部通过（yml 为唯一来源）`。
- `python non_deliverables_tools/scripts/Sync-CatalogDocs.py --check` → `[CATALOG] OK 清单与 yml 一致`。
- `python non_deliverables_tools/scripts/Verify-TaskNumbering.py` → `[OK] 任务编号门禁通过：318 份任务文档`。
- 真机 `artifacts\bin\JoinCode\Debug\net10.0\jcc.exe prompt --section <段>`（均 exit=0）：`coding_philosophy` 3045 bytes 输出「## 记录与记忆」4 条；`performance_audit` 2050 bytes 输出候选检查项与实测前置；`coding_config` 1723 bytes 输出效率实测提示；`agent_tool` 644 bytes 输出「子代理同一类错误…」；`doing_tasks` 5385 bytes 输出「先查MCP工具记忆（只是线索，按当前代码/实测复验）」；`memory` 1826 bytes 输出 `## 写记忆` / `只记不可从代码、git 或现状推导…` / `不要无条件信任记忆，尤其性能优化…`；`JCC_COORDINATOR_MODE=1` 下 `coordinator` 7961 bytes 输出 `**工作者失误处理**…`。
- 真机端到端（本地 MockServer + `JCC_DUMP_MESSAGES=1`，`jcc.exe --trust --await 30 -p "回复 OK"`，均 exit=0）：修复前 dump 缺失 memory/environment 等段 → 复现根因：`DefaultSystemPromptProvider.GetSections()` 迭代器内的 `PromptConfigSnapshot.EnterScope(_options)` 在枚举结束时释放，调用方随后计算段落时 `Current.FileSystem` 为 null；修复为 `BindSnapshot` 在每段计算委托内进入作用域。修复后 `work_normal2` dump（`chat_20261220-2141-work_normal2-w2-parent-1_turn0_iter0.txt`）命中：line 67「## 记录与记忆」、line 904「## 写记忆」、line 906「只记不可从代码、git 或现状推导…」、line 919「不要无条件信任记忆，尤其性能优化…」、line 1006「**工作者失误处理**…」；`JCC_COORDINATOR_MODE=1` 的 `work_coord2` dump 命中 line 943/945/958 记忆段与 line 1045/1239「**工作者失误处理**…」，证明新提示词真实进入发给模型的完整消息列表。
- 真机 ReAct 多轮（MockServer `scripted_turns`：第 1 次返回 `bash` 工具调用 `echo react-iter-1`，第 2 次返回最终答复；`jcc.exe --trust --await 30 -p "请先调用一次bash工具，然后回答最终结果"` exit=0）：日志依次出现 `[Tool] bash({"command":"echo react-iter-1"})` 与 `[AI助手] ReAct 最终答复。`，MockServer 记录 `Request #0` / `Request #1` 两次 LLM 调用。客户端 `MessageDumpMiddleware` 每轮覆写 `turn0_iter0.txt`，最终 dump（`chat_20261220-2145-work_react-w2-parent-1_turn0_iter0.txt`）是第 2 次调用前消息列表：`[System]` line 1/715、`[User]` 1116/1123、`[Assistant]` 1128、`[Tool]` 1132，规则命中 line 720「子代理同一类错误…」、line 906「只记不可从代码…」、line 919「不要无条件信任记忆…」、line 1006「**工作者失误处理**…」 — 证明进入下一轮 ReAct 迭代后仍保留。
- `dotnet test modules\composition\pipelines_tests\Pipelines.Tests.csproj --filter "FullyQualifiedName~QueryProfileConsumptionTests"` → `已通过! - 失败: 0，通过: 5，已跳过: 0，总计: 5`（含新增 `BaseProfile_PreprocessPrepareKeepsSystemPromptBeforeDynamicInjectors`）。

## 4. 提交记录

- 提示词与规则：`feat: 说明与记忆纪律提示词落点 | 决策: 四条纪律收口到常驻与记忆提示词及项目规则，不新增文档层级`
- 真机暴露问题修复：`fix: 提示词段落计算保留配置快照作用域 | 决策: 提供者按段落绑定 EnterScope 修复迭代器释放作用域导致记忆段未注入`
- ReAct 入口守护：`test: ReAct 入口提示词注入回归守护 | 决策: 用 profile 节点与顺序断言防止系统提示装配节点被静默移除`

<!-- 🤖 Auto Decision: 不新建 ADR，只在 AGENTS.md §2 加记录纪律并同步 docs/README.md 与 0079 收录门槛，原因为用户直接指令且属提示词/文档纪律，避免冗余文档；落点覆盖常驻 coding_philosophy、动态 memory recording 块、记忆提取/会话/巩固模板、子代理 agent_tool 与 coordinator；验证：Build-AllDomains 239 项目 0 警告，Brain.Prompts.Tests 238 passed，Dream.Tests 1 passed，Brain.Context.Tests 6 passed，PromptYaml/目录/任务编号/参考页/行尾门禁全过，jcc prompt --section 与 MockServer dump 真机输出命中。 -->
<!-- 🤖 Auto Decision: DefaultSystemPromptProvider.GetSections 不能在迭代器里 EnterScope（枚举结束即释放，调用方随后计算段落时 PromptConfigSnapshot.Current 退回 Default，memory/environment 等依赖 FileSystem 的段全部为 null）；改为 BindSnapshot 在每个段落计算委托内 EnterScope(_options)，保留段落名称/缓存语义与原始委托；验证：新增 ProviderSections_KeepSnapshotScope_OutsideGetSectionsEnumeration 回归通过，修复前 MockServer dump 缺 memory 段、修复后 dump 命中 memory 与 coordinator 新规则。 -->
<!-- 🤖 Auto Decision: ReAct 路径每回合由 preprocess-prepare-pipeline 的 system-prompt-mw 重建提示词，QueryLoopMiddleware 取 ChatContextManager 组装后的静态+动态系统消息交给 QueryEngine，迭代追加工具消息不丢 System；补 profile 节点/顺序断言防止节点被移除，并用 MockServer 两轮 ReAct 真机（tool_call→tool result→final）确认第 2 次请求仍带全部新规则。 -->