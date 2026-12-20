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
| 常驻/关键词提示词段落 6 个 | `resources/prompts/sections/**` 嵌入资源 → 系统提示词注入 | ✅ `coding_philosophy` / `performance_audit` / `coding_config` / `doing_tasks` / `agent_tool` / `coordinator` 正文更新 | ✅ 快照刷新仅含预期差异；`jcc prompt --section` 真机输出命中（§3）；`Brain.Prompts.Tests` 237/237 |
| 记忆提示词 5 个 + 动态 memory 段 | `MemorySection` / `ExtractMemoriesSection` / `SessionMemoryPromptTemplate` / `ConsolidationPrompt` / `MagicDocsPromptTemplate` | ✅ `recording` 新块、`what_not_to_save`、`body_structure`、session skeleton 更新 | ✅ `Brain.Prompts.Tests` 新增 2 条断言通过；`Brain.Context.Tests` 6 通过；`Dream.Tests` 1 通过 |
| C# 装配与内置 remember 技能 | `MemorySection.GetContentAsync`、`RememberSkill.CreateDefinition` | ✅ 追加 `recording` 块；提取提示补「只保留不可推导…踩坑写清当前条件」 | ✅ 全仓 239 项目编译 0 警告 0 错误；`dotnet build JoinCode` 成功 |
| 项目规则与文档治理 | `AGENTS.md` §2 记录纪律、`docs/README.md` 记录原则、`0079` 收录门槛 | ✅ 三条均为短提示，不增新文档层级 | ✅ `Verify-PromptYamlConsistency.py`、`Sync-CatalogDocs.py --check`、`Verify-TaskNumbering.py` 通过 |

## 3. 验收记录（2026-12-21）

- `pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed`：改动命中资源生成输入 11 个文件，自动升级全仓编译 → `[build] 通过：239 个项目，用时 03:32.49`。
- `dotnet build modules\apps\cli\JoinCode.csproj` → `0 个警告 0 个错误`。
- `dotnet test modules\cognition\brain_prompts_tests\Brain.Prompts.Tests.csproj` → `已通过! - 失败: 0，通过: 237，已跳过: 0，总计: 237`。
- `dotnet test modules\services\dream_tests\Dream.Tests.csproj --filter DreamPromptTemplatesTests` → `通过: 1`。
- `dotnet test modules\cognition\brain_context_tests\Brain.Context.Tests.csproj --filter ExtractMemoriesCallbackTests` → `通过: 6`。
- `python non_deliverables_tools/scripts/Verify-PromptYamlConsistency.py` → `[PROMPT-GATE] OK 99 个 yml 全部通过（yml 为唯一来源）`。
- `python non_deliverables_tools/scripts/Sync-CatalogDocs.py --check` → `[CATALOG] OK 清单与 yml 一致`。
- `python non_deliverables_tools/scripts/Verify-TaskNumbering.py` → `[OK] 任务编号门禁通过：317 份任务文档`。
- 真机 `artifacts\bin\JoinCode\Debug\net10.0\jcc.exe prompt --section <段>`（均 exit=0）：`coding_philosophy` 3045 bytes 输出「## 记录与记忆」4 条；`performance_audit` 2050 bytes 输出候选检查项与实测前置；`coding_config` 1723 bytes 输出效率实测提示；`agent_tool` 644 bytes 输出「子代理同一类错误…」；`doing_tasks` 5385 bytes 输出「先查MCP工具记忆（只是线索，按当前代码/实测复验）」。
- 未直出路径：`jcc prompt --section coordinator` 返回「未找到提示词段落 'coordinator'」（该段仅 CoordinatorMode 注入，不在 prompt 命令默认列表）→ 由 `system_prompt_sections.txt` 快照守护（含「**工作者失误处理**」）；`jcc prompt --section memory` 输出 `(空)`（动态段需 `PromptConfigSnapshot.FileSystem`，prompt 打印层未注入）→ 由 `MemoryPromptGuidanceTests` 直接渲染断言 `## 写记忆` / `不要无条件信任记忆`。

## 4. 提交记录

- 单提交：`feat: 说明与记忆纪律提示词落点 | 决策: 四条纪律收口到常驻与记忆提示词及项目规则，不新增文档层级`

<!-- 🤖 Auto Decision: 不新建 ADR，只在 AGENTS.md §2 加记录纪律并同步 docs/README.md 与 0079 收录门槛，原因为用户直接指令且属提示词/文档纪律，避免冗余文档；落点覆盖常驻 coding_philosophy、动态 memory recording 块、记忆提取/会话/巩固模板、子代理 agent_tool 与 coordinator；验证：Build-AllDomains 239 项目 0 警告，Brain.Prompts.Tests 237 passed，Dream.Tests 1 passed，Brain.Context.Tests 6 passed，PromptYaml/目录/任务编号/参考页/行尾门禁全过，jcc prompt --section 真机输出命中。 -->