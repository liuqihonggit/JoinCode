namespace Core.Prompts.Sections;

/// <summary>
/// 团队成员提示词附加部分
/// </summary>
[PromptSection(Name = "teammate_communication", InjectOn = PromptSectionInject.CoordinatorMode)]
public static class TeammateSection {
    /// <summary>
    /// 团队成员系统提示词附加内容
    /// （正文见 resources/prompts/sections/agent/teammate_communication.yml，消息工具名由 C# 注入）。
    /// </summary>
    public static string TeammateSystemPromptAddendum =>
        SectionResources.Render("teammate_communication",
            ("agent_send_message", AgentToolNameEnumConstants.AgentSendMessage));

    /// <summary>
    /// 获取内容
    /// </summary>
    public static string? GetContent() => TeammateSystemPromptAddendum;

    /// <summary>
    /// 创建团队成员提示词部分
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("teammate_communication", () => TeammateSystemPromptAddendum);
    }
}
