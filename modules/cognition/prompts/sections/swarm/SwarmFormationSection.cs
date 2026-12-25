namespace Core.Prompts.Sections;

/// <summary>
/// 蜂群编队 Section（DSG080 B6）— 仅在 SwarmFormation 开启且当前为主代理角色时装配；
/// 正文见 resources/prompts/sections/swarm/formation.yml，chat 与 goal 会话共用。
/// </summary>
[PromptSection(Name = "formation")]
public static class SwarmFormationSection {
    /// <summary>获取蜂群编队规则正文；开关关闭或当前为子代理/蜜蜂作用域时返回 null。</summary>
    public static string? GetContent() {
        if (!JccFeatureFlags.SwarmFormationEnabled) {
            return null;
        }
        if (SubAgentContext.Current?.IsSubAgent == true) {
            return null;
        }
        return SectionResources.Content("formation");
    }

    /// <summary>创建缓存 Section 实例（绑定开关与角色条件的动态内容）。</summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("formation", GetContent);
}