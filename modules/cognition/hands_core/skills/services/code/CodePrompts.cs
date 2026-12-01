namespace Core.Skills;

/// <summary>
/// 代码生成系统提示词
/// </summary>
[PromptTemplate(Name = "code_generation", Category = PromptTemplateCategory.Skill, Description = "C#代码生成系统提示词")]
public static class CodeGenerationPrompt {
    /// <summary>
    /// 系统提示词文本 — 正文来自 <c>resources/prompts/templates/skill/code_generation.yml</c>。
    /// </summary>
    public static string SystemPrompt => PromptResourceLoader.Default.GetContent("code_generation");
}

/// <summary>
/// 代码分析系统提示词
/// </summary>
[PromptTemplate(Name = "code_analysis", Category = PromptTemplateCategory.Skill, Description = "C#代码分析系统提示词")]
public static class CodeAnalysisPrompt {
    /// <summary>
    /// 系统提示词文本 — 正文来自 <c>resources/prompts/templates/skill/code_analysis.yml</c>。
    /// </summary>
    public static string SystemPrompt => PromptResourceLoader.Default.GetContent("code_analysis");
}