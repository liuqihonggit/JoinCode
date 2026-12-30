namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 门控执行入口复核（ADR 0267）— 公告只负责让模型知道工具存在，执行前必须再次核对门控是否仍然打开。
/// <para>纯读：从默认登记表定位静态/动态工具，用当前运行期信号与开关求值；不修改任何状态。</para>
/// </summary>
public static class ToolExposureAccess {
    /// <summary>按 id 查找工具暴露说明（静态工具 + 动态工具）。</summary>
    /// <param name="manifest">暴露登记表。</param>
    /// <param name="toolId">工具 id。</param>
    /// <returns>命中返回说明；否则 null。</returns>
    public static ToolExposureSpec? Find(ToolExposureManifest manifest, string toolId) {
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.Tools.TryGetValue(toolId, out var spec)) return spec;
        return manifest.DynamicTools.FirstOrDefault(item => string.Equals(item.Id, toolId, StringComparison.Ordinal));
    }

    /// <summary>门控当前是否允许执行该工具（常驻工具恒为 true；门控工具按实时信号求值）。</summary>
    /// <param name="manifest">暴露登记表。</param>
    /// <param name="toolId">工具 id。</param>
    /// <param name="signal">运行期信号快照。</param>
    /// <param name="gateEnabled">门控总开关。</param>
    /// <param name="gateOnError">报错条件子开关。</param>
    /// <param name="gateTimeWindow">时间窗口子开关。</param>
    /// <param name="defaultWindowSeconds">默认窗口秒数；null 时读参数。</param>
    /// <returns>允许执行返回 true。</returns>
    public static bool IsAvailable(
        ToolExposureManifest manifest,
        string toolId,
        ToolExposureSignal signal,
        bool gateEnabled = true,
        bool gateOnError = true,
        bool gateTimeWindow = true,
        int? defaultWindowSeconds = null) {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(signal);
        var spec = Find(manifest, toolId);
        if (spec is null) return true;
        if (spec.Gate == ToolExposureGate.Always) return true;
        if (!gateEnabled) return false;
        var seconds = defaultWindowSeconds ?? FeatureFlagCatalog.GetInt("ToolExposure.GateWindowSeconds");
        return ToolExposureGateEvaluator.Evaluate(spec, signal, gateOnError, gateTimeWindow, seconds);
    }

    /// <summary>按进程开关与实时信号求值（默认入口）。</summary>
    /// <param name="toolId">工具 id。</param>
    /// <returns>门控打开返回 true；未知 id 视为不归门控管，返回 true。</returns>
    public static bool IsAvailableNow(string toolId) =>
        IsAvailable(
            ToolExposureManifest.LoadDefault(),
            toolId,
            ToolExposureRuntime.Capture(),
            gateEnabled: FeatureFlagCatalog.GetBool(JccFeatureFlag.ToolExposureGate),
            gateOnError: FeatureFlagCatalog.GetBool(JccFeatureFlag.ToolExposureGateOnError),
            gateTimeWindow: FeatureFlagCatalog.GetBool(JccFeatureFlag.ToolExposureGateTimeWindow));
}