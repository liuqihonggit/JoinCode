namespace Core.Agents.Coordinator;

/// <summary>
/// 蜂群能力参数加载入口 — 宿主侧从开关/参数目录读取后注入 <see cref="ISwarmService"/>，
/// 能力实现只消费 <see cref="SwarmFormationOptions"/>，不直接读 YAML。
/// </summary>
public static class SwarmFormationOptionsCatalog {
    /// <summary>从 FeatureFlagCatalog 读取当前生效参数。</summary>
    public static SwarmFormationOptions Load() => new() {
        MaxActiveSwarms = FeatureFlagCatalog.GetInt("SwarmFormation.MaxActiveSwarms"),
        MaxBeesPerSwarm = FeatureFlagCatalog.GetInt("SwarmFormation.MaxBeesPerSwarm"),
        SnapshotKeepRounds = FeatureFlagCatalog.GetInt("SwarmFormation.SnapshotKeepRounds"),
        MaxDeferredRatio = FeatureFlagCatalog.GetDouble("SwarmFormation.MaxDeferredRatio"),
        CommandChannelCapacity = FeatureFlagCatalog.GetInt("SwarmFormation.CommandChannelCapacity"),
        SpawnEagerWaitMs = FeatureFlagCatalog.GetInt("SwarmFormation.SpawnEagerWaitMs"),
        DeleteGraceMs = FeatureFlagCatalog.GetInt("SwarmFormation.DeleteGraceMs"),
        Shadow = JccFeatureFlags.SwarmFormationShadowEnabled,
        RoleIsolation = JccFeatureFlags.SwarmFormationRoleIsolationEnabled,
        BeeBuildDeny = JccFeatureFlags.SwarmFormationBeeBuildDenyEnabled,
        AllowModelPassthrough = JccFeatureFlags.SwarmFormationModelEnabled,
    };
}