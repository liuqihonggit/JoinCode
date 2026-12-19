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
/// <param name="SuspendGaps">检测到睡眠/挂起/时钟跳变缺口的次数（ADR 0177）</param>
/// <param name="ExpiredSuppressedBySuspend">按旧墙钟口径本会误报到期、但因睡眠被正确压住的次数（ADR 0177）</param>
/// <param name="HardKilledUndelivered">硬上限提醒在本窗口内始终送不出去、最终按资源兜底终止的次数（ADR 0177）
/// <para>它必须与 <paramref name="HardKilled"/> 分开读：后者是"决策后到期"，前者是"通道坏了"，
/// 两者都该为 0，但为 0 的原因和修法完全不同。</para></param>
/// <param name="TransientRetry">托管层因瞬态失败（EF005/EF006）排定的自动重试次数（DSG066）</param>
/// <param name="TransientRetrySucceeded">自动重试后最终成功的任务数（DSG066）</param>
/// <param name="TransientRetryExhausted">重试次数/总时限耗尽仍未成功的任务数（DSG066）</param>
public readonly record struct BackgroundEventSnapshot(
    long ExpiredPrompted,
    long DecidedContinue,
    long DecidedStop,
    long UserCancelled,
    long HardKilled,
    long SubAgentExpired,
    long ToolTaskOffloaded,
    long ToolTaskCompleted,
    long SuspendGaps,
    long ExpiredSuppressedBySuspend,
    long HardKilledUndelivered,
    long TransientRetry = 0,
    long TransientRetrySucceeded = 0,
    long TransientRetryExhausted = 0) {
    /// <inheritdoc />
    public override string ToString() =>
        $"expired={ExpiredPrompted} waited={DecidedContinue} stopped={DecidedStop} cancelled={UserCancelled} hard_killed={HardKilled} hard_killed_undelivered={HardKilledUndelivered} subagent_expired={SubAgentExpired} tool_offloaded={ToolTaskOffloaded} tool_completed={ToolTaskCompleted} suspend_gaps={SuspendGaps} expired_suppressed_by_suspend={ExpiredSuppressedBySuspend} transient_retry={TransientRetry} transient_retry_ok={TransientRetrySucceeded} transient_retry_exhausted={TransientRetryExhausted}";
}

/// <summary>
/// 单个工具组的「超预算率」用量 — 分子分母必须回答同一个问题：**这组的预算定得对不对**。
/// <para>分母只数<b>真正进过预算等待</b>的调用（<see cref="ToolExecutionClass.Bounded"/>）。control 不等、
/// sync 无预算、backend 不等预算 —— 把它们算进分母，比率会被无关调用稀释成"预算很宽松"，
/// 于是调参把预算改到反方向，比没有数据更糟。</para>
/// </summary>
/// <param name="GroupId">工具组 id（<c>cli_groups.yaml</c> 的组名；未登记的工具归 <c>ungrouped</c>）</param>
/// <param name="BudgetedCalls">该组 bounded 工具等出了结果的次数（分母）—— 被取消的调用不计：没等完就没有预算信息</param>
/// <param name="OverBudget">其中预算用尽、转托管到后台的次数（分子）</param>
/// <param name="WaitedMs">该组在前台预算等待里累计花掉的毫秒数 —— 与 <paramref name="BudgetedCalls"/> 相除即平均等待。
/// 没有这个数，"0/200" 既可能是"预算很宽松"，也可能是"每次都贴着预算线等了 59 秒"，而两者该做的事完全相反。</param>
public readonly record struct ToolGroupUsage(string GroupId, long BudgetedCalls, long OverBudget, long WaitedMs = 0);

/// <summary>
/// 后台事件计数 — 进程内无锁累加（Interlocked），供诊断输出引用
/// <para>
/// 没有这几个数就无法判断"到期不杀 + 交权"是否真的生效：只有 <c>hard_killed</c> 长期为 0
/// 且 <c>waited/stopped</c> 有增长，才说明决策确实回到了主代理手里。
/// </para>
/// <para>
/// 分组计数只回答一个问题：**哪个组的预算定错了**。全局 <c>tool_offloaded</c> 涨了也不知道该改哪一行，
/// 按组算出「超预算率」才能从"感觉有点多"变成"shell 组 57 次预算内调用里 3 次超预算，预算是够的"。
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
    private static long _suspendGaps;
    private static long _expiredSuppressedBySuspend;
    private static long _hardKilledUndelivered;
    private static long _transientRetry;
    private static long _transientRetrySucceeded;
    private static long _transientRetryExhausted;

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

    /// <summary>
    /// 记录一次"提醒始终送不出去、按资源兜底终止"（ADR 0177）
    /// <para>与 <see cref="RecordHardKilled"/> 分开计：两者都该为 0，但它非 0 说明通道坏了
    /// （会话已关、无唤醒目标、通知器缺失），而不是主代理看过提醒后仍选择继续等。</para>
    /// </summary>
    public static void RecordHardKilledUndelivered() => Interlocked.Increment(ref _hardKilledUndelivered);

    /// <summary>记录一次"子代理越过提示阈值仍无人决策"</summary>
    public static void RecordSubAgentExpired() => Interlocked.Increment(ref _subAgentExpired);

    /// <summary>
    /// 记录一次<b>已了结的预算内调用</b> —— 只统计真正进过前台预算等待、且等出了结果的 <see cref="ToolExecutionClass.Bounded"/> 调用。
    /// <para>control/sync/backend 不算：它们不花预算，算进来只会稀释比率。分母错了，调参方向就会反。</para>
    /// <para>被用户取消的调用也不算：它没等完，既没有"预算是紧是松"的信息，也没有等待时长 ——
    /// 记进分母只会把平均等待拉低，让"贴着预算线白等"的组看起来像是预算充裕。</para>
    /// </summary>
    /// <param name="groupId">工具所属组；null/空归 <see cref="UngroupedGroupId"/></param>
    public static void RecordBudgetedCall(string? groupId) => CounterFor(groupId).IncrementBudgetedCalls();

    /// <summary>
    /// 记录一次<b>预算等待实际花的时长</b> —— 与 <see cref="RecordBudgetedCall"/> 一一配对，读侧相除得平均等待。
    /// <para>为什么光有超预算率不够：比率只回答"有没有跨过线"，回答不了"离这条线有多远"。
    /// 每次都在预算线前 1 秒返回的组，比率是 0/200，看起来预算充足，实际每次都在白等，
    /// 而上调它的预算才是对的 —— 只有平均等待能把这个区别读出来。</para>
    /// </summary>
    /// <param name="groupId">工具所属组；null/空归 <see cref="UngroupedGroupId"/></param>
    /// <param name="waited">这次前台等待的时长（超预算的调用按满预算计）。</param>
    public static void RecordBudgetWait(string? groupId, TimeSpan waited) {
        if (waited <= TimeSpan.Zero)
            return;
        CounterFor(groupId).AddWaitedMilliseconds((long)waited.TotalMilliseconds);
    }

    /// <summary>记录一次"工具调用被托管到后台"（backend 直返或 bounded 超预算）— 全局计数，不区分组</summary>
    public static void RecordToolTaskOffloaded() => Interlocked.Increment(ref _toolTaskOffloaded);

    /// <summary>
    /// 记录一次<b>预算用尽</b>（bounded 前台等满预算 → 转托管）—— 同时进全局与按组分子。
    /// <para>只有 bounded 超预算才进按组分子：backend 是"起即后台"、与预算无关，把它算进分子会让
    /// <c>超预算/预算内调用</c> 出现分母为 0 的组，或把 backend 的固定 100% 伪装成"预算偏紧"。</para>
    /// </summary>
    /// <param name="groupId">工具所属组；null/空归 <see cref="UngroupedGroupId"/></param>
    public static void RecordBudgetExceeded(string? groupId) {
        Interlocked.Increment(ref _toolTaskOffloaded);
        CounterFor(groupId).IncrementOverBudget();
    }

    /// <summary>记录一次"托管工具完成后成功回灌主代理"</summary>
    public static void RecordToolTaskCompleted() => Interlocked.Increment(ref _toolTaskCompleted);

    /// <summary>记录一次托管层因瞬态失败（EF005/EF006）排定的自动重试（DSG066）</summary>
    public static void RecordTransientRetry() => Interlocked.Increment(ref _transientRetry);

    /// <summary>记录一个任务自动重试后最终成功（DSG066）</summary>
    public static void RecordTransientRetrySucceeded() => Interlocked.Increment(ref _transientRetrySucceeded);

    /// <summary>记录一个任务重试次数或总时限耗尽仍未成功（DSG066）</summary>
    public static void RecordTransientRetryExhausted() => Interlocked.Increment(ref _transientRetryExhausted);

    /// <summary>记录一次检测到的睡眠/挂起/时钟跳变缺口（ADR 0177）</summary>
    public static void RecordSuspendGap() => Interlocked.Increment(ref _suspendGaps);

    /// <summary>
    /// 记录"按旧墙钟口径本会误报到期、但被活跃口径压住"的任务数（ADR 0177）
    /// <para>这是"运行时长的保护"确实生效的唯一客观证据：<c>hard_killed</c> 为 0 还不够，
    /// 必须能看到多少次到期是被睡眠挡下来的。</para>
    /// </summary>
    /// <param name="count">本次缺口覆盖的任务数</param>
    public static void RecordExpiredSuppressedBySuspend(int count = 1) {
        if (count > 0)
            Interlocked.Add(ref _expiredSuppressedBySuspend, count);
    }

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
        Interlocked.Read(ref _toolTaskCompleted),
        Interlocked.Read(ref _suspendGaps),
        Interlocked.Read(ref _expiredSuppressedBySuspend),
        Interlocked.Read(ref _hardKilledUndelivered),
        Interlocked.Read(ref _transientRetry),
        Interlocked.Read(ref _transientRetrySucceeded),
        Interlocked.Read(ref _transientRetryExhausted));

    /// <summary>取按组用量 — 只含进过预算等待的组，按组名排序（输出稳定，便于前后对比）</summary>
    /// <returns>组用量列表；没有任何 bounded 调用时为空</returns>
    public static IReadOnlyList<ToolGroupUsage> GroupsSnapshot() =>
        _byGroup
            .Where(pair => pair.Value.BudgetedCalls > 0)
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new ToolGroupUsage(pair.Key, pair.Value.BudgetedCalls, pair.Value.OverBudget, pair.Value.WaitedMs))
            .ToArray();

    /// <summary>格式化单行诊断 — 供后台任务列表直接展示</summary>
    /// <returns>如 <c>expired=3 waited=2 stopped=1 cancelled=0 hard_killed=0 subagent_expired=0 tool_offloaded=4 tool_completed=3</c></returns>
    public static string FormatLine() => Snapshot().ToString();

    /// <summary>格式化按组诊断 — 形式为 <c>组=超预算数/预算内调用数</c>，比值就是该组的超预算率</summary>
    /// <returns>如 <c>shell=3/57 github=12/40</c>；没有 bounded 调用时为 <c>none</c></returns>
    public static string FormatGroupsLine() => FormatGroups(GroupsSnapshot());

    /// <summary>
    /// 格式化给定的组用量 —— 与全局计数解耦的纯函数，调用方（诊断输出/测试）不必依赖进程内状态。
    /// </summary>
    /// <param name="groups">组用量列表。</param>
    /// <returns>如 <c>shell=3/57 avg=7.2s github=12/40 avg=28.5s</c>；空列表为 <c>none</c></returns>
    public static string FormatGroups(IReadOnlyList<ToolGroupUsage> groups) {
        if (groups is null || groups.Count == 0)
            return "none";
        return string.Join(" ", groups.Select(group => {
            var head = $"{group.GroupId}={group.OverBudget}/{group.BudgetedCalls}";
            var average = FormatAverageWait(group);
            return average.Length == 0 ? head : $"{head} avg={average}";
        }));
    }

    /// <summary>平均前台等待 — 让"贴着预算线"与"预算很宽松"在数据上分得开</summary>
    private static string FormatAverageWait(ToolGroupUsage group) {
        if (group.WaitedMs <= 0 || group.BudgetedCalls <= 0)
            return string.Empty;
        var average = TimeSpan.FromMilliseconds((double)group.WaitedMs / group.BudgetedCalls);
        return average.TotalSeconds < 1
            ? $"{average.TotalMilliseconds:F0}ms"
            : average.TotalSeconds < 60
                ? $"{average.TotalSeconds:F1}s"
                : $"{(int)average.TotalMinutes}m{average.Seconds}s";
    }

    private static ToolGroupCounter CounterFor(string? groupId) {
        var key = string.IsNullOrWhiteSpace(groupId) ? UngroupedGroupId : groupId;
        return _byGroup.TryGetValue(key, out var counter) ? counter : _byGroup.GetOrAdd(key, static _ => new ToolGroupCounter());
    }

    /// <summary>单组计数器 — 三个 long 分开累加，读侧允许与写侧竞争</summary>
    private sealed class ToolGroupCounter {
        private long _budgetedCalls;
        private long _overBudget;
        private long _waitedMs;

        /// <summary>进过前台预算等待的调用次数</summary>
        public long BudgetedCalls => Interlocked.Read(ref _budgetedCalls);

        /// <summary>预算用尽、转托管的次数</summary>
        public long OverBudget => Interlocked.Read(ref _overBudget);

        /// <summary>累计前台等待毫秒数</summary>
        public long WaitedMs => Interlocked.Read(ref _waitedMs);

        /// <summary>累加一次预算内调用</summary>
        public void IncrementBudgetedCalls() => Interlocked.Increment(ref _budgetedCalls);

        /// <summary>累加一次预算用尽</summary>
        public void IncrementOverBudget() => Interlocked.Increment(ref _overBudget);

        /// <summary>累加一次等待时长</summary>
        /// <param name="milliseconds">等待毫秒数</param>
        public void AddWaitedMilliseconds(long milliseconds) => Interlocked.Add(ref _waitedMs, milliseconds);
    }
}
