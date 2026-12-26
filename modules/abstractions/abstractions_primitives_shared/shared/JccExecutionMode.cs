namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// 执行模式唯一判定 — 全前台/全后台实验臂（ADR 0253）。
/// <para>开关是配置事实（<c>resources/config/feature_flags/flags.yaml</c>），本类只决定「总开关 ∩ 子开关」的组合语义：
/// 总开关关闭时两个域属性恒为 false；消费点（QueryEngine / 提示词 / Shell / Agent 工具中间件）只问本类，
/// 不各自组合三个开关。</para>
/// </summary>
public static class JccExecutionMode {
    /// <summary>全前台总开关是否开启（启动诊断与冲突提示用）。</summary>
    public static bool AllForeground => FeatureFlagCatalog.GetBool(JccFeatureFlag.AllForeground);

    /// <summary>工具域是否全前台（业务工具同步等待并直接返回结果，不产生 task_id；受总开关约束）。</summary>
    public static bool ForegroundTools => FeatureFlagCatalog.GetBool(JccFeatureFlag.AllForegroundTools);

    /// <summary>子代理域是否全前台（模型发起的子代理同步等待并直接返回终稿；受总开关约束）。</summary>
    public static bool ForegroundSubagents => FeatureFlagCatalog.GetBool(JccFeatureFlag.AllForegroundSubagents);
}