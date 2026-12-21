namespace Core.Security.Platform;

/// <summary>
/// 平台护栏路由表 — <c>map[PlatformOs, IPlatformGuard]</c> 单一装配点（ADR 0237）。
/// <para>
/// 构造期校验枚举每个值都有对应实现（少一项即抛错，绝不静默漏掉一个平台）；
/// 所有消费方只通过 <see cref="For(PlatformOs)"/> / <see cref="Current"/> 取护栏，不各自 new。
/// </para>
/// </summary>
public static class PlatformGuardRouter {
    private static readonly FrozenDictionary<PlatformOs, IPlatformGuard> Map = BuildMap();

    /// <summary>完整路由表（只读）— <c>map[sys, 护栏]</c>。</summary>
    public static IReadOnlyDictionary<PlatformOs, IPlatformGuard> Guards => Map;

    /// <summary>当前运行平台的护栏（按 <see cref="PlatformOsInfo.Current"/> 路由）。</summary>
    public static IPlatformGuard Current => For(PlatformOsInfo.Current);

    /// <summary>按平台取护栏实现；未登记平台抛错（fail-closed）。</summary>
    /// <param name="os">平台枚举。</param>
    /// <returns>对应平台护栏。</returns>
    public static IPlatformGuard For(PlatformOs os) =>
        Map.TryGetValue(os, out var guard)
            ? guard
            : throw new InvalidOperationException($"[PLATFORM-GUARD] 平台路由表缺少 {os} 的护栏实现");

    /// <summary>按平台评估命令。</summary>
    /// <param name="context">评估上下文。</param>
    /// <param name="os">目标平台；null 用当前平台。</param>
    /// <returns>命中结果；放行返回 null。</returns>
    public static PlatformGuardFinding? Evaluate(PlatformGuardContext context, PlatformOs? os = null) =>
        For(os ?? PlatformOsInfo.Current).Evaluate(context);

    /// <summary>按平台评估单个文件路径。</summary>
    /// <param name="path">路径。</param>
    /// <param name="os">目标平台；null 用当前平台。</param>
    /// <returns>命中结果；放行返回 null。</returns>
    public static PlatformGuardFinding? EvaluatePath(string path, PlatformOs? os = null) =>
        For(os ?? PlatformOsInfo.Current).EvaluatePath(path);

    private static FrozenDictionary<PlatformOs, IPlatformGuard> BuildMap() {
        var rules = PlatformGuardRules.Default;
        var map = new Dictionary<PlatformOs, IPlatformGuard> {
            [PlatformOs.Windows] = new WindowsPlatformGuard(rules),
            [PlatformOs.MacOS] = new MacOsPlatformGuard(rules),
            [PlatformOs.Linux] = new LinuxPlatformGuard(rules),
        }.ToFrozenDictionary();

        foreach (var os in Enum.GetValues<PlatformOs>()) {
            if (!map.ContainsKey(os)) {
                throw new InvalidOperationException($"[PLATFORM-GUARD] 平台路由表缺少 {os} 的护栏实现");
            }
        }
        return map;
    }
}
