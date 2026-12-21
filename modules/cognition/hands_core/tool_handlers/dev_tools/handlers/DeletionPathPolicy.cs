namespace Tools.Handlers;

/// <summary>
/// 删除路径黑名单 — ADR 0213 / ADR 0228：统一委托 <see cref="DeletionProtectedPathEvaluator"/>，
/// 规则数据来自 <c>resources/guard/deletion_guard.yml</c>（与 shell 硬闸共享同一份路径口径）。
/// <para>只作用于结构化删除工具（delete_path / file_delete）；shell 删除仍由危险分级与 DeletionGateChain 兜底。</para>
/// </summary>
internal static class DeletionPathPolicy {
    /// <summary>评估路径是否命中删除黑名单；命中返回原因，放行返回 null。</summary>
    /// <param name="path">已解析的绝对路径。</param>
    /// <param name="projectRoot">项目根（保留参数兼容；编译产物豁免统一由删后硬闸策略链判定）。</param>
    /// <returns>拒绝原因；放行返回 null。</returns>
    internal static string? Evaluate(string path, string? projectRoot = null) {
        var platformFinding = PlatformGuardRouter.EvaluatePath(path);
        if (platformFinding is not null) return platformFinding.Message;
        return DeletionProtectedPathEvaluator.Evaluate(
            path,
            DeletionGuardRules.Default,
            protectSystemPaths: FeatureFlagCatalog.GetBool(JccFeatureFlag.DeletionProtectSystemPaths),
            exemptSystemTemp: true);
    }
}