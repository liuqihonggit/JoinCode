
namespace Core.Prompts.Sections;

/// <summary>
/// 会话指导部分 - 会话特定的指导
/// </summary>
[PromptSection(Name = "session_guidance", IsDynamic = true)]
public static class SessionGuidanceSection {
    /// <summary>
    /// 获取 session_guidance 部分内容；根据已启用工具动态拼接的会话指导，无内容时返回 null。
    /// </summary>
    public static string? GetContent() {
        var tools = PromptConfigSnapshot.Current.EnabledTools.ToHashSet();
        var items = new List<string>();

        if (tools.Contains(UserInteractionToolNameEnumConstants.AskUserQuestion)) {
            items.Add(SectionResources.RenderBlock("session_guidance", "ask_user",
                ("ask_user", UserInteractionToolNameEnumConstants.AskUserQuestion)));
        }

        items.Add(SectionResources.Block("session_guidance", "bang_command"));

        items.Add(SectionResources.Block("session_guidance", "no_flattery"));

        if (tools.Contains(AgentToolNameEnumConstants.Agent)) {
            items.Add(SectionResources.RenderBlock("session_guidance", "agent",
                ("agent", AgentToolNameEnumConstants.Agent),
                ("subagent_usage_guidance", AgentToolSection.SubagentUsageGuidance)));
        }

        if (tools.Contains(SkillToolNameEnumConstants.Skill)) {
            items.Add(SectionResources.RenderBlock("session_guidance", "skill",
                ("skill", SkillToolNameEnumConstants.Skill)));
        }

        if (items.Count == 0) {
            return null;
        }

        var result = new System.Text.StringBuilder();
        result.AppendLine(SectionResources.Block("session_guidance", "title"));
        foreach (var item in items) {
            result.AppendLine($" - {item}");
        }

        return result.ToString().TrimEnd();
    }

    /// <summary>
    /// 创建 session_guidance 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("session_guidance", GetContent);
}