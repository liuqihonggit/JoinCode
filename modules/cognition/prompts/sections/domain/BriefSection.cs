namespace Core.Prompts.Sections;

/// <summary>
/// 简洁回复模式指导的提示词部分。
/// </summary>
[PromptSection(Name = "brief")]
public static class BriefSection {
    /// <summary>
    /// 获取 brief 部分内容；简洁回复模式指导，未启用时返回 null
    /// （正文见 resources/prompts/sections/domain/brief.yml，工具名由 C# 注入）。
    /// </summary>
    public static string? GetContent() {
        var briefModeService = PromptConfigSnapshot.Current.BriefModeService;
        if (briefModeService is null || !briefModeService.IsEnabled) {
            return null;
        }

        return SectionResources.Render("brief", ("send_user_message", SystemToolNameEnumConstants.SendUserMessage));
    }

    /// <summary>
    /// 创建 brief 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("brief", GetContent);
}