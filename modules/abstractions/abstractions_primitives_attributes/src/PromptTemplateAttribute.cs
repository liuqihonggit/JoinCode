namespace JoinCode.Abstractions.Attributes;

/// <summary>
/// 提示词模板分类
/// </summary>
public enum PromptTemplateCategory {
    [EnumValue("memory")]
    [PromptTemplateGroup(GroupName = "BrainPromptTemplates")]
    Memory,
    [EnumValue("agent")]
    [PromptTemplateGroup(GroupName = "BrainPromptTemplates")]
    Agent,
    [EnumValue("system")]
    [PromptTemplateGroup(GroupName = "SystemPromptTemplates")]
    System,
    [EnumValue("dream")]
    [PromptTemplateGroup(GroupName = "DreamPromptTemplates")]
    Dream,
    [EnumValue("mcp")]
    [PromptTemplateGroup(GroupName = "McpPromptTemplates")]
    Mcp,
    [EnumValue("skill")]
    [PromptTemplateGroup(GroupName = "HandsPromptTemplates")]
    Skill,
    [EnumValue("plan")]
    [PromptTemplateGroup(GroupName = "BrainPromptTemplates")]
    Plan,
    [EnumValue("goal")]
    [PromptTemplateGroup(GroupName = "ClockPromptTemplates")]
    Goal,
}

/// <summary>
/// 提示词模板特性 — 标记在 static class 上，声明该类提供独立 LLM 调用的 system prompt 模板
/// 正文来自 <c>resources/prompts/templates/**/*.yml</c>（DSG055），本特性只负责名称与元数据注册
/// 源码生成器扫描此特性，自动生成 PromptTemplateRegistration 注册代码
/// 与 [PromptSection] 的区别：PromptSection 是系统提示词的分区组件，PromptTemplate 是独立 LLM 调用的完整提示词
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class PromptTemplateAttribute : Attribute {
    /// <summary>
    /// 模板名称（唯一标识）
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// 模板分类
    /// </summary>
    public PromptTemplateCategory Category { get; init; }

    /// <summary>
    /// 模板描述
    /// </summary>
    public string Description { get; init; } = "";

    /// <summary>
    /// 是否需要运行时参数 — 仅作为注册元数据供 <c>GetAllTemplates()</c> 消费；
    /// 正文一律来自 yml 提示词资源（DSG055），参数化模板的内容由调用方自行渲染。
    /// </summary>
    public bool HasParameters { get; init; }
}