namespace Core.Skills.BuiltIn;

/// <summary>
/// 记忆技能 — 保存重要信息到元记忆（固定字符预算，唯一写入口 memory_meta_write）
/// </summary>
public sealed class RememberSkill {
    /// <summary>
    /// 创建技能定义
    /// </summary>
    /// <returns>记忆技能的技能定义</returns>
    public static SkillDefinition CreateDefinition() {
        if (JccFeatureFlags.MemoryWiringEnabled && JccFeatureFlags.MemoryWiringRememberSkillEnabled) {
            return JccFeatureFlags.MetaMemoryTopicLayersEnabled
                ? CreateTopicMemoryDefinition()
                : CreateMetaMemoryDefinition();
        }
        return CreateLegacyDefinition();
    }

    private static SkillDefinition CreateTopicMemoryDefinition() {
        return new SkillDefinition {
            Name = "remember",
            Description = "写入一个项目记忆主题文件（.jcc/memory/<slug>.md）并自动重建 MEMORY.md 索引（索引默认上限 40,000 字符，超限拒绝不落盘）",
            Version = "3.0",
            Parameters = new Dictionary<string, SkillParameter> {
                ["slug"] = new() { Type = "string", Description = "主题 slug：小写字母、数字、-、_（1~64 字符，如 feedback_testing）", Required = true },
                ["title"] = new() { Type = "string", Description = "主题标题（索引展示，最多 80 字符）", Required = true },
                ["summary"] = new() { Type = "string", Description = "一行摘要钩子（索引展示，最多 140 字符）", Required = true },
                ["content"] = new() { Type = "string", Description = "主题完整正文：只写不可推导重大结论与简单提示；不记用户语气、情绪、态度或说话方式；踩坑写清当前条件", Required = true }
            },
            Steps = new List<SkillStep>
            {
                new() {
                    Id = "persist",
                    Type = SkillStepType.Tool,
                    Tool = MemoryToolNameEnumConstants.MemoryTopicWrite,
                    Description = "写入主题并重建索引",
                    Prompt = "调用 memory_topic_write 写入 .jcc/memory/<slug>.md 并重建 .jcc/memory/MEMORY.md 索引。\n先查看上下文中已注入的索引，更新已有主题时复用其 slug，避免重复；summary 必须是一行短钩子。\n只写不可推导的重大结论与简单提示，不记用户语气、情绪、态度或说话方式，踩坑写清当前条件；索引超限时工具会拒绝且不落盘，不得改用 file_write/file_edit，应缩短摘要或归档旧主题后重试。",
                    ToolArguments = new Dictionary<string, string> {
                        ["slug"] = "{{slug}}",
                        ["title"] = "{{title}}",
                        ["summary"] = "{{summary}}",
                        ["content"] = "{{content}}"
                    }
                }
            },
            RequiresConfirmation = false,
            TimeoutSeconds = 60,
            Tags = new List<string> { "memory", "remember", "persist", "meta-memory", "topic-memory" }.AsReadOnly(),
            Permissions = new List<string> { "memory.write" }.AsReadOnly()
        };
    }

    private static SkillDefinition CreateMetaMemoryDefinition() {
        return new SkillDefinition {
            Name = "remember",
            Description = "把合并后的完整元记忆正文整篇写入 .jcc/MEMORY.md（项目常驻字符预算，默认 40,000 字符；超限拒绝不落盘）",
            Version = "2.0",
            Parameters = new Dictionary<string, SkillParameter> {
                ["content"] = new() { Type = "string", Description = "完整元记忆正文（整篇覆盖；先合并注入的现有元记忆，Unicode 字符数不得超过当前预算；不记用户语气、情绪、态度或说话方式）", Required = true }
            },
            Steps = new List<SkillStep>
            {
                new() {
                    Id = "persist",
                    Type = SkillStepType.Tool,
                    Tool = MemoryToolNameEnumConstants.MemoryMetaWrite,
                    Description = "整篇写入固定预算元记忆",
                    Prompt = "把合并后的完整元记忆正文通过 memory_meta_write 整篇写入 .jcc/MEMORY.md（Unicode 字符数不得超过当前预算，默认 40,000 字符）。\n先基于上下文中已注入的现有元记忆合并本次要记住的信息：只保留不可推导的重大结论与简单提示，不记用户语气、情绪、态度或说话方式，删除重复、临时和可推导内容；超限时先精简再写。\n调用参数 content 必须是合并后的完整正文；工具返回超限失败时不得改用 file_write/file_edit，应精简后重试 memory_meta_write。",
                    ToolArguments = new Dictionary<string, string> {
                        ["content"] = "{{content}}"
                    }
                }
            },
            RequiresConfirmation = false,
            TimeoutSeconds = 60,
            Tags = new List<string> { "memory", "remember", "persist", "meta-memory" }.AsReadOnly(),
            Permissions = new List<string> { "memory.write" }.AsReadOnly()
        };
    }

    private static SkillDefinition CreateLegacyDefinition() {
        return new SkillDefinition {
            Name = "remember",
            Description = "保存重要信息到记忆",
            Version = "1.0",
            Parameters = new Dictionary<string, SkillParameter> {
                ["content"] = new() { Type = "string", Description = "要记住的内容", Required = true },
                ["category"] = new() { Type = "string", Description = "分类标签（如：避坑指南、成功经验、架构决策）", Required = false, Validation = new ParameterValidation { EnumValues = new List<string> { "避坑指南", "成功经验", "架构决策", "性能优化", "安全规范", "其他" }.AsReadOnly() } },
                ["importance"] = new() { Type = "string", Description = "重要程度", Required = false, DefaultValue = "medium", Validation = new ParameterValidation { EnumValues = new List<string> { "low", "medium", "high", "critical" }.AsReadOnly() } }
            },
            Steps = new List<SkillStep>
            {
                new() { Id = "extract_info", Type = SkillStepType.Prompt, Description = "提取关键信息", Prompt = "从以下内容中提取关键信息（只保留不可推导的重大结论与简单提示；不记用户语气、情绪、态度或说话方式；踩坑写清当前条件：版本/环境/前提/数据规模）：\n\n{{content}}\n\n请提取：\n1. 核心知识点\n2. 适用的技术栈/场景\n3. 关键约束或前提条件\n4. 可能的例外情况", Next = "categorize" },
                new() { Id = "categorize", Type = SkillStepType.Prompt, Description = "分类标记", Prompt = "对提取的信息进行分类标记：\n\n分类：{{category}}\n重要程度：{{importance}}\n\n请确定：\n1. 主要分类（如果未指定）\n2. 子分类\n3. 关联的已有记忆\n4. 搜索关键词", Next = "persist" },
                new() { Id = "persist", Type = SkillStepType.Tool, Tool = "memory_save", Description = "持久化存储", Prompt = "保存记忆：\n内容：{{content}}\n分类：{{category}}\n重要程度：{{importance}}", Next = "confirm" },
                new() { Id = "confirm", Type = SkillStepType.Prompt, Description = "确认保存", Prompt = "确认记忆已保存：\n\n1. 保存的内容摘要\n2. 分类和标签\n3. 重要程度\n4. 保存时间\n5. 关联记忆数量\n\n如保存失败，请说明原因并建议替代方案。" }
            },
            RequiresConfirmation = false,
            TimeoutSeconds = 60,
            Tags = new List<string> { "memory", "remember", "persist" }.AsReadOnly(),
            Permissions = new List<string> { "memory.write" }.AsReadOnly()
        };
    }
}