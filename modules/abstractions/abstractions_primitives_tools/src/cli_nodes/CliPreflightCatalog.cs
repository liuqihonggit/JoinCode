namespace JoinCode.Abstractions.Tools;

/// <summary>CLI 分组开机预检的可用性。</summary>
public enum CliGroupAvailability {
    /// <summary>当前平台已找到该组的可执行文件。</summary>
    Available,

    /// <summary>组内全部是 host 工具（无需独立 exe，<c>jcc tool call</c> 在宿主进程内执行）。</summary>
    HostOnly,

    /// <summary>需要独立 exe 但当前机器找不到（打包缺失或未编译）。</summary>
    Missing
}

/// <summary>单个 CLI 组的预检结果。</summary>
/// <param name="GroupId">分组 id。</param>
/// <param name="ExeBase">索引里的可执行文件基名（不含后缀）。</param>
/// <param name="ExecutableName">当前平台的真实可执行名（Windows 带 <c>.exe</c>，macOS/Linux 无后缀）。</param>
/// <param name="Availability">可用性结论。</param>
/// <param name="ResolvedPath">解析到的绝对路径；host-only 或缺失时为 null。</param>
public sealed record CliGroupProbe(
    string GroupId,
    string ExeBase,
    string ExecutableName,
    CliGroupAvailability Availability,
    string? ResolvedPath) {
    /// <summary>是否可在提示词目录里展示（找到 exe 或纯 host 组）。</summary>
    public bool IsUsable => Availability != CliGroupAvailability.Missing;
}

/// <summary>
/// 一次开机预检的快照 — 进程内只算一次、逐轮不变，所以首轮提示词内容在会话内保持稳定（不破坏前缀缓存）。
/// </summary>
/// <param name="Groups">按 <c>cli_groups.yaml</c> 顺序排列的各组预检结果。</param>
public sealed record CliPreflightSnapshot(IReadOnlyList<CliGroupProbe> Groups) {
    /// <summary>
    /// 预检是否有结论。全部组都缺失（例如裸测试宿主没带任何工具产物）视为无结论：
    /// 此时提示词回退旧版静态目录，避免把「环境没带产物」误判成「工具不存在」而清空能力目录。
    /// </summary>
    public bool IsConclusive => Groups.Any(group => group.Availability != CliGroupAvailability.Missing);

    /// <summary>按组 id 取预检结果。</summary>
    /// <param name="groupId">分组 id。</param>
    /// <returns>找到返回预检结果，否则 null。</returns>
    public CliGroupProbe? Find(string groupId) =>
        Groups.FirstOrDefault(group => string.Equals(group.GroupId, groupId, StringComparison.Ordinal));
}

/// <summary>
/// 开机预检目录 — 启动时探测一次「当前机器有哪些 CLI 组 exe、路径在哪」，结果缓存为进程级快照。
/// <para>
/// 消费方：<c>ToolsSection</c> 的首轮提示词目录（按可用性裁剪 + 展示当前平台可执行名）
/// 与 <c>jcc tool call</c> 的分组 exe 定位（<see cref="CliGroupLocator"/>）。快照计算一次，
/// 不随请求重算，提示词与 tools 字段在会话内保持稳定 → 不破坏前缀缓存。
/// </para>
/// </summary>
public static class CliPreflightCatalog {
    private static Lazy<CliPreflightSnapshot> s_current = CreateLazy();

    /// <summary>当前进程的预检快照（首次访问时探测一次）。</summary>
    public static CliPreflightSnapshot Current => s_current.Value;

    /// <summary>预检总开关当前取值。</summary>
    public static bool Enabled => FeatureFlagCatalog.GetBool(JccFeatureFlag.CliPreflight);

    /// <summary>开机预热：总开关打开时提前完成探测（启动日志据此打印摘要）。</summary>
    public static void Warmup() {
        if (!Enabled) return;
        _ = Current;
    }

    /// <summary>重新探测（测试与诊断用；生产启动只探测一次）。</summary>
    internal static void Reload() => Volatile.Write(ref s_current, CreateLazy());

    private static Lazy<CliPreflightSnapshot> CreateLazy() =>
        new(ProbeDefault, LazyThreadSafetyMode.ExecutionAndPublication);

    private static CliPreflightSnapshot ProbeDefault() {
        var index = CliGroupIndex.LoadDefault();
        var probes = new List<CliGroupProbe>(index.GroupCount);
        foreach (var group in index.Groups)
            probes.Add(ProbeEntry(group, entry => CliGroupLocator.Locate(entry.Id, entry.Exe)));
        return new CliPreflightSnapshot(probes);
    }

    /// <summary>探测单个组（测试注入定位函数）。</summary>
    internal static CliGroupProbe ProbeEntry(CliGroupEntry group, Func<CliGroupEntry, string?> locate) {
        var exeName = CliGroupLocator.ExecutableName(group.Exe);
        if (group.IsolatedCount == 0)
            return new CliGroupProbe(group.Id, group.Exe, exeName, CliGroupAvailability.HostOnly, null);
        var resolved = locate(group);
        return resolved is null
            ? new CliGroupProbe(group.Id, group.Exe, exeName, CliGroupAvailability.Missing, null)
            : new CliGroupProbe(group.Id, group.Exe, exeName, CliGroupAvailability.Available, resolved);
    }
}