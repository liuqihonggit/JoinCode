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
    /// <summary>环境变量上下文交接实验开关（DSG082 探针使用；不读用户配置）。</summary>
    public static bool EnvEnabled => FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextHandoff);

    /// <summary>上下文交接总开关是否开启（环境实验开关或用户 /compaction mode handoff）。</summary>
    public static bool Enabled => EnvEnabled || JccCompactionRuntime.Strategy == CompactionStrategy.Handoff;

    /// <summary>影子模式是否生效（仅环境实验臂；用户选择 handoff 时正式切窗）。</summary>
    public static bool Shadow => EnvEnabled && FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextHandoffShadow);

    /// <summary>档案检索是否启用（环境实验臂按子开关；用户 handoff 模式默认启用）。</summary>
    public static bool HistorySearch => EnvEnabled
        ? FeatureFlagCatalog.GetBool(JccFeatureFlag.ContextHandoffHistorySearch)
        : JccCompactionRuntime.Strategy == CompactionStrategy.Handoff;

    /// <summary>当前有效模式（环境实验臂优先；用户 handoff 为正式 Handoff；否则 Legacy）。</summary>
    public static ContextHandoffMode Mode {
        get {
            if (EnvEnabled) {
                if (Shadow) return ContextHandoffMode.Shadow;
                return HistorySearch ? ContextHandoffMode.Handoff : ContextHandoffMode.HandoffNoArchive;
            }
            return JccCompactionRuntime.Strategy == CompactionStrategy.Handoff
                ? ContextHandoffMode.Handoff
                : ContextHandoffMode.Legacy;
        }
    }
}
