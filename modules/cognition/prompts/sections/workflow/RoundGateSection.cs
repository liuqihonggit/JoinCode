namespace Core.Prompts.Sections;

/// <summary>
/// 轮次闸门 Section — 只注入协议骨架与硬约束；逐选项提示词由 round_gate 工具结果按需注入。
/// <para>闸门关闭（JCC_ROUND_GATE=off 或 auto 下的无人值守会话）时返回 null，不注入任何内容。</para>
/// </summary>
[PromptSection(Name = "round_gate", InjectOn = PromptSectionInject.AgentMode)]
public static class RoundGateSection {
    /// <summary>
    /// 获取轮次闸门协议说明；闸门未启用时返回 null。
    /// </summary>
    /// <returns>协议说明文本；未启用时返回 null。</returns>
    public static string? GetContent() {
        if (!RoundGatePolicy.IsEnabledForMainAgent())
            return null;

        var effective = EffectiveTools.Resolve(ToolExposureManifest.LoadDefault(),
            PromptToolGroupScope.ProfileName ?? ToolExposureContext.ProfileName,
            PromptToolGroupScope.Enabled, null);
        return SectionResources.Render("round_gate", ("invocation", effective.InvocationHint(RoundGatePolicy.ToolName)));
    }

    /// <summary>
    /// 创建轮次闸门 Section（内容缓存，进程内开关状态固定）。
    /// </summary>
    /// <returns>轮次闸门 Section 实例。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("round_gate", GetContent);
}
