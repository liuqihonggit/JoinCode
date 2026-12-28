namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// 提示词工作流倒置实验臂唯一判定（ADR 0257）。
/// <para>总开关关闭时两个子能力恒为 false（默认臂逐字节保持默认顺序与原文案）；
/// 消费点（<c>PromptAssemblyPlanner</c> / <c>AcceptanceFirstSection</c>）只问本类，不各自组合开关。</para>
/// </summary>
public static class JccPromptWorkflowMode {
    /// <summary>工作流倒置总开关是否开启（启动诊断与冲突提示用）。</summary>
    public static bool Inverted => FeatureFlagCatalog.GetBool(JccFeatureFlag.PromptWorkflowInverted);

    /// <summary>是否按装配清单重排静态段（顺序臂；受总开关约束，动态段永不出静态前缀）。</summary>
    public static bool InvertedOrder => FeatureFlagCatalog.GetBool(JccFeatureFlag.PromptWorkflowInvertedOrder);

    /// <summary>是否注入 <c>acceptance_first</c> 新段（文案臂；受总开关约束）。</summary>
    public static bool InvertedContent => FeatureFlagCatalog.GetBool(JccFeatureFlag.PromptWorkflowInvertedContent);
}