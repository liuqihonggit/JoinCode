namespace Core.Context.Compact;

/// <summary>
/// 上下文交接配置值 — 构造期从参数目录快照（DSG082）。
/// </summary>
public sealed record ContextHandoffOptions {
    /// <summary>触发阈值（占上下文窗口百分比）。</summary>
    public int TriggerPercent { get; init; }

    /// <summary>新窗口保留的最近完整消息条数（按 tool-call 组对齐）。</summary>
    public int RecentMessagesToKeep { get; init; }

    /// <summary>交接文档 token 上限。</summary>
    public int CheckpointMaxTokens { get; init; }

    /// <summary>写交接文档/存档超时（毫秒）。</summary>
    public int WriteTimeoutMs { get; init; }

    /// <summary>从参数目录读取当前值；消费方在构造期调用以形成快照。</summary>
    /// <returns>配置快照。</returns>
    public static ContextHandoffOptions FromCatalog() => new() {
        TriggerPercent = FeatureFlagCatalog.GetInt("ContextHandoff.TriggerPercent"),
        RecentMessagesToKeep = FeatureFlagCatalog.GetInt("ContextHandoff.RecentMessagesToKeep"),
        CheckpointMaxTokens = FeatureFlagCatalog.GetInt("ContextHandoff.CheckpointMaxTokens"),
        WriteTimeoutMs = FeatureFlagCatalog.GetInt("ContextHandoff.WriteTimeoutMs"),
    };
}
