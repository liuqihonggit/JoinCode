namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// 上下文交接实验臂枚举（DSG082）。
/// </summary>
public enum ContextHandoffMode {
    /// <summary>现有渐进式压缩（A 对照臂）。</summary>
    Legacy,
    /// <summary>影子模式：只写交接文档与台账，不改历史（C 臂）。</summary>
    Shadow,
    /// <summary>交接文档 + 硬切窗口 + 档案检索（B 实验臂）。</summary>
    Handoff,
    /// <summary>交接文档 + 硬切窗口，不暴露档案检索（D 消融臂）。</summary>
    HandoffNoArchive
}

/// <summary>
/// 上下文交接模式唯一判定 — 渐进式压缩 vs 交接文档硬切窗口 AB 实验（DSG082）。
/// <para>开关是配置事实（<c>resources/config/feature_flags/flags.yaml</c>），本类只决定「总开关 ∩ 子开关」的组合语义：
/// 总开关关闭时子属性恒为 false 且模式恒为 <see cref="ContextHandoffMode.Legacy"/>。
/// 消费点（<c>AutoCompactService</c>、<c>SessionController</c>、启动诊断、工具暴露门禁）只问本类，
/// 不各自组合三个环境变量；需要一臂一进程不变量的消费点在构造期读取本类形成快照。</para>
/// </summary>
public static class JccContextHandoffMode {
    /// <summary>上下文交接总开关是否开启。</summary>
    public static bool Enabled => FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextHandoff);

    /// <summary>影子模式是否生效（受总开关约束）。</summary>
    public static bool Shadow => FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextHandoffShadow);

    /// <summary>档案检索是否启用（受总开关约束）。</summary>
    public static bool HistorySearch => FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextHandoffHistorySearch);

    /// <summary>当前实验臂模式（总开关关闭恒为 <see cref="ContextHandoffMode.Legacy"/>）。</summary>
    public static ContextHandoffMode Mode {
        get {
            if (!Enabled) return ContextHandoffMode.Legacy;
            if (Shadow) return ContextHandoffMode.Shadow;
            return HistorySearch ? ContextHandoffMode.Handoff : ContextHandoffMode.HandoffNoArchive;
        }
    }
}
