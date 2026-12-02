namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 后台事件快照 — 计数构成"决策权是否真的交回主代理"的唯一客观证据（ADR 0172 / 0173）
/// </summary>
/// <param name="ExpiredPrompted">向主代理发出"到期待决"的次数</param>
/// <param name="DecidedContinue">到期后进程自然跑完（= 选择继续等）的次数</param>
/// <param name="DecidedStop">到期后主代理显式停止的次数</param>
/// <param name="UserCancelled">用户在前台手动关闭后台任务的次数</param>
/// <param name="HardKilled">越过硬上限仍无人决策而被兜底终止的次数</param>
/// <param name="SubAgentExpired">子代理越过提示阈值、向主代理发出"仍在运行"的次数</param>
/// <param name="ToolTaskOffloaded">工具调用被托管到后台的次数（backend 直返 + bounded 超预算）</param>
/// <param name="ToolTaskCompleted">托管工具完成后成功回灌主代理的次数</param>
public readonly record struct BackgroundEventSnapshot(
    long ExpiredPrompted,
    long DecidedContinue,
    long DecidedStop,
    long UserCancelled,
    long HardKilled,
    long SubAgentExpired,
    long ToolTaskOffloaded,
    long ToolTaskCompleted) {
    /// <inheritdoc />
    public override string ToString() =>
        $"expired={ExpiredPrompted} waited={DecidedContinue} stopped={DecidedStop} cancelled={UserCancelled} hard_killed={HardKilled} subagent_expired={SubAgentExpired} tool_offloaded={ToolTaskOffloaded} tool_completed={ToolTaskCompleted}";
}

/// <summary>
/// 单个工具组的用量 — 「转后台率」需要分子分母同时在场：只有 <see cref="Offloaded"/> 时
/// 无法区分"这组从不托管"与"这组根本没被调用过"（ADR 0173 P5c 遗留：每组的超预算率/转后台率）。
/// </summary>
/// <param name="GroupId">工具组 id（<c>cli_groups.yaml</c> 的组名；未登记的工具归 <c>ungrouped</c>）</param>
/// <param name="Invocations">该组工具被调用的次数（分母）</param>
/// <param name="Offloaded">其中被托管到后台的次数（分子）</param>
public readonly record struct ToolGroupUsage(string GroupId, long Invocations, long Offloaded);

/// <summary>
/// 后台事件计数 — 进程内无锁累加（Interlocked），供诊断输出引用
/// <para>
/// 没有这几个数就无法判断"到期不杀 + 交权"是否真的生效：只有 <c>hard_killed</c> 长期为 0
/// 且 <c>waited/stopped</c> 有增长，才说明决策确实回到了主代理手里。
/// </para>
/// <para>
/// 分组计数只回答一个问题：**哪个组的预算定错了**。全局 <c>tool_offloaded</c> 涨了也不知道该改哪一行，
/// 按组算出「转后台率」才能从"感觉有点多"变成"shell 组 57 次调用里 3 次超预算，预算是够的"。
/// </para>
/// </summary>
public static class BackgroundEventMetrics {
    /// <summary>未登记工具（MCP 外部工具等）的归并组名 — 不丢样本，也不假造组</summary>
    public const string UngroupedGroupId = "ungrouped";

    private static long _expiredPrompted;
    private static long _decidedContinue;
    private static long _decidedStop;
    private static long _userCancelled;
    private static long _hardKilled;
    private static long _subAgentExpired;
    private static long _toolTaskOffloaded;
    private static long _toolTaskCompleted;

    private static readonly ConcurrentDictionary<string, ToolGroupCounter> _byGroup = new(StringComparer.Ordinal);

    /// <summary>记录一次"到期待决"事件投递</summary>
    public static void RecordExpiredPrompted() => Interlocked.Increment(ref _expiredPrompted);

    /// <summary>记录一次"主代理选择继续等"（以进程自然结束为证）</summary>
    public static void RecordDecidedContinue() => Interlocked.Increment(ref _decidedContinue);

    /// <summary>记录一次"主代理显式停止"</summary>
    public static void RecordDecidedStop() => Interlocked.Increment(ref _decidedStop);

    /// <summary>记录一次"用户在前台手动关闭"</summary>
    public static void RecordUserCancelled() => Interlocked.Increment(ref _userCancelled);

    /// <summary>记录一次"越过硬上限兜底终止"</summary>
    public static void RecordHardKilled() => Interlocked.Increment(ref _hardKilled);

    /// <summary>记录一次"子代理越过提示阈值仍无人决策"</summary>
    public static void RecordSubAgentExpired() => Interlocked.Increment(ref _subAgentExpired);

    /// <summary>
    /// 记录一次工具调用 —— 分组转后台率的分母，必须与 <see cref="RecordToolTaskOffloaded"/> 成对记录，
    /// 否则比率会算成 &gt;100%。
    /// </summary>
    /// <param name="groupId">工具所属组；null/空归 <see cref="UngroupedGroupId"/></param>
    public static void RecordToolInvocation(string? groupId) => CounterFor(groupId).IncrementInvocations();

    /// <summary>记录一次"工具调用被托管到后台"（backend 直返或 bounded 超预算）</summary>
    /// <param name="groupId">工具所属组；null/空归 <see cref="UngroupedGroupId"/></param>
    public static void RecordToolTaskOffloaded(string? groupId) {
        Interlocked.Increment(ref _toolTaskOffloaded);
        CounterFor(groupId).IncrementOffloaded();
    }

    /// <summary>记录一次"托管工具完成后成功回灌主代理"</summary>
    public static void RecordToolTaskCompleted() => Interlocked.Increment(ref _toolTaskCompleted);

    /// <summary>取当前快照 — 读侧不加锁，允许与写入竞争（诊断用途）</summary>
    /// <returns>八项计数的瞬时值</returns>
    public static BackgroundEventSnapshot Snapshot() => new(
        Interlocked.Read(ref _expiredPrompted),
        Interlocked.Read(ref _decidedContinue),
        Interlocked.Read(ref _decidedStop),
        Interlocked.Read(ref _userCancelled),
        Interlocked.Read(ref _hardKilled),
        Interlocked.Read(ref _subAgentExpired),
        Interlocked.Read(ref _toolTaskOffloaded),
        Interlocked.Read(ref _toolTaskCompleted));

    /// <summary>取按组用量 — 只含被调用过的组，按组名排序（输出稳定，便于前后对比）</summary>
    /// <returns>组用量列表；无任何工具调用时为空</returns>
    public static IReadOnlyList<ToolGroupUsage> GroupsSnapshot() =>
        _byGroup
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new ToolGroupUsage(pair.Key, pair.Value.Invocations, pair.Value.Offloaded))
            .ToArray();

    /// <summary>格式化单行诊断 — 供后台任务列表直接展示</summary>
    /// <returns>如 <c>expired=3 waited=2 stopped=1 cancelled=0 hard_killed=0 subagent_expired=0 tool_offloaded=4 tool_completed=3</c></returns>
    public static string FormatLine() => Snapshot().ToString();

    /// <summary>格式化按组诊断 — 形式为 <c>组=托管数/调用数</c>，可直接算转后台率</summary>
    /// <returns>如 <c>shell=3/57 github=12/40</c>；无数据时为 <c>none</c></returns>
    public static string FormatGroupsLine() => FormatGroups(GroupsSnapshot());

    /// <summary>
    /// 格式化给定的组用量 —— 与全局计数解耦的纯函数，调用方（诊断输出/测试）不必依赖进程内状态。
    /// </summary>
    /// <param name="groups">组用量列表。</param>
    /// <returns>如 <c>shell=3/57 github=12/40</c>；空列表为 <c>none</c></returns>
    public static string FormatGroups(IReadOnlyList<ToolGroupUsage> groups) =>
        groups is null || groups.Count == 0
            ? "none"
            : string.Join(" ", groups.Select(group => $"{group.GroupId}={group.Offloaded}/{group.Invocations}"));

    private static ToolGroupCounter CounterFor(string? groupId) {
        var key = string.IsNullOrWhiteSpace(groupId) ? UngroupedGroupId : groupId;
        return _byGroup.TryGetValue(key, out var counter) ? counter : _byGroup.GetOrAdd(key, static _ => new ToolGroupCounter());
    }

    /// <summary>单组计数器 — 两个 long 分开累加，读侧允许与写侧竞争</summary>
    private sealed class ToolGroupCounter {
        private long _invocations;
        private long _offloaded;

        /// <summary>调用次数</summary>
        public long Invocations => Interlocked.Read(ref _invocations);

        /// <summary>托管次数</summary>
        public long Offloaded => Interlocked.Read(ref _offloaded);

        /// <summary>累加一次调用</summary>
        public void IncrementInvocations() => Interlocked.Increment(ref _invocations);

        /// <summary>累加一次托管</summary>
        public void IncrementOffloaded() => Interlocked.Increment(ref _offloaded);
    }
}
