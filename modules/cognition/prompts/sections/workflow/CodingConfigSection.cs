namespace Core.Prompts.Sections;

/// <summary>
/// 编码推荐配置部分 - 架构选型/效率/编译详细配置（按关键词触发注入，不进首次提示词）
/// </summary>
[PromptSection(Name = "coding_config",
    InjectOn = PromptSectionInject.Keyword)]
public static class CodingConfigSection {
    /// <summary>
    /// 获取编码推荐配置部分的提示词内容
    /// （正文见 resources/prompts/sections/workflow/coding_config.yml）。
    /// </summary>
    /// <returns>编码推荐配置文本（架构选型/效率/编译）。</returns>
    public static string GetContent() => SectionResources.Content("coding_config");
}
