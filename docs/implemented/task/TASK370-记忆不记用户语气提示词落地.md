# TASK370 记忆不记用户语气提示词落地

- 状态：已完成
- 日期：2026-12-26
- 范围：`resources/prompts/templates/memory/extract_memories.yml`、`resources/prompts/templates/memory/session_memory.yml`、`resources/prompts/templates/dream/dream_consolidation.yml`、`resources/prompts/sections/memory/memory.yml`、`modules/cognition/hands_core/skills/built_in/RememberSkill.cs`、`modules/llm/agents_services_support/AgentMemoryService.cs`、`modules/cognition/brain_prompts_tests/*`、`modules/cognition/hands_skills_tests/RememberSkillTests.cs`、`modules/services/dream_tests/core/DreamPromptTemplatesTests.cs`

## 目标

记忆写入、整合、注入引导的全部提示词统一排除「用户语气」类内容：不保存用户说话的语气、情绪、态度或表达方式——这些是当时对话状态，不是可复用的项目结论。

## 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 提取提示词：`meta_memory_update` / `topic_memory_update` 的「只保存什么」排除项补「用户的语气/情绪/态度/说话方式」，`what_not_to_save` 新增独立条目，`types_individual` / `types_combined` 的 user 类型描述补「不记录用户的语气、情绪、态度或说话方式」 | `ExtractMemoriesSection.BuildMetaMemoryUpdatePrompt` / `BuildTopicMemoryUpdatePrompt` / `BuildExtractAutoOnlyPrompt` | ✅ | ✅ `Brain.Prompts.Tests` 254/254；`Brain.Context.Tests --filter ExtractMemoriesCallbackTests` 9/9 |
| 动态 memory 段 5 个 recording 块（topic/meta × 读写 + legacy）统一补「不记用户语气、情绪、态度或说话方式」 | `MemorySection` 每回合注入 | ✅ | ✅ 真机 `jcc prompt --section memory` 三形态各 1 处命中（`.xxx/memory-tone-accept/logs/`） |
| Dream 整合提示词：正文 Phase 3 加英文排除项；`meta_memory_system` / `meta_topic_system` 保存规则补「用户的语气/情绪/态度/说话方式」 | `ConsolidationPrompt` / `DreamMetaMemoryStore` | ✅ | ✅ `Dream.Tests --filter DreamPromptTemplatesTests` 2/2 |
| 会话记忆更新提示词编辑规则补「不记录用户的语气、情绪、态度或说话方式」 | `SessionMemoryPromptTemplate.GetDefaultUpdatePrompt` | ✅ | ✅ `SessionMemoryPromptTemplateTests` 全过 |
| `remember` 技能（主题/扁平/旧版）content 参数描述与步骤提示补排除项 | `RememberSkill.CreateDefinition` | ✅ | ✅ `Hands.Skills.Tests --filter RememberSkillTests` 3/3 |
| 子代理私有记忆提示词「如何保存记忆」补同一排除项 | `AgentMemoryService.BuildMemoryPrompt` | ✅ | ✅ 全仓编译 |

## 验证记录

- `python non_deliverables_tools/scripts/Verify-PromptYamlConsistency.py` → `[PROMPT-GATE] OK 103 个 yml 全部通过（yml 为唯一来源）`。
- `dotnet build build/sln/JoinCode.slnx --nologo -v:m` → `已成功生成。0 个警告 0 个错误`（约 2m58s）。
- 单测：`Brain.Prompts.Tests` 254/254；`Dream.Tests --filter DreamPromptTemplatesTests` 2/2；`Brain.Context.Tests --filter ExtractMemoriesCallbackTests` 9/9；`Hands.Skills.Tests --filter RememberSkillTests` 3/3。
- 真机 `jcc.exe prompt --section memory`（均 exit=0）：默认 topic 模式 1511 字符、`JCC_META_MEMORY_TOPIC_LAYERS=0` 1147 字符、`JCC_META_MEMORY=0` 旧版 837 字符，三种形态均输出「不记用户语气、情绪、态度或说话方式」1 处；原样输出在 `.xxx/memory-tone-accept/logs/memory-topic-on.txt` / `memory-topic-off.txt` / `memory-legacy.txt`。
- 编译产物内嵌资源：`artifacts/bin/Abstractions.Primitives.Utils/Debug/net10.0/Abstractions.Primitives.Utils.dll` 内 UTF-8 命中「用户的语气」8 次（extract_memories 5 + dream 2 + session 1）。
- 未验证路径：真实 LLM 端到端会话未执行；提取/整合提示词正文由单元测试直接调用生产模板渲染断言，memory 段引导由真机 `jcc prompt --section memory` 验证。

<!-- 🤖 Auto Decision: 用户语气不进记忆改为在全部记忆写入提示词层统一排除（extract_memories 的 meta/topic/what_not_to_save/types、memory 段 5 个 recording 块、dream 整合、session memory、remember 技能、子代理记忆提示），不新增开关、不做内容正则硬拦；原因: 记忆质量纪律一贯由提示词承载（TASK325 先例），关键词硬拦易误伤且属过度防御；替代方案: 写入工具侧内容校验（否决，脆弱且误伤正常记忆）；验证: 全仓编译 0 警告 0 错误，Brain.Prompts 254、Brain.Context 9、Dream 2、Hands.Skills 3 全过，真机 prompt --section memory 三形态命中，资源 dll UTF-8 命中 8 处。 -->