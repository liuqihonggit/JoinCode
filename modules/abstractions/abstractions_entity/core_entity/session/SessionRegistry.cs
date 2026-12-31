namespace JoinCode.Abstractions.Entity;

/// <summary>
/// Session 注册器 — 基于统一身份映射的查询视图，不重复保存对象字典。
/// </summary>
public sealed class SessionRegistry : EntityRegistryView<Session> {
    /// <summary>获取活跃会话（最近有活动的）。</summary>
    public IEnumerable<Session> GetActive(TimeSpan inactivityThreshold)
        => Where(s => DateTime.UtcNow - s.LastActivityAt < inactivityThreshold);
}
