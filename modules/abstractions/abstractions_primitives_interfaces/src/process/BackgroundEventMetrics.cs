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
/// 后台事件计数 — 进程内无锁累加（Interlocked），供诊断输出引用
/// <para>
/// 没有这几个数就无法判断"到期不杀 + 交权"是否真的生效：只有 <c>hard_killed</c> 长期为 0
/// 且 <c>waited/stopped</c> 有增长，才说明决策确实回到了主代理手里。
/// </para>
/// </summary>
public static class BackgroundEventMetrics {
    private static long _expiredPrompted;
    private static long _decidedContinue;
    private static long _decidedStop;
    private static long _userCancelled;
    private static long _hardKilled;
    private static long _subAgentExpired;
    private static long _toolTaskOffloaded;
    private static long _toolTaskCompleted;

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

    /// <summary>记录一次"工具调用被托管到后台"（backend 直返或 bounded 超预算）</summary>
    public static void RecordToolTaskOffloaded() => Interlocked.Increment(ref _toolTaskOffloaded);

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

    /// <summary>格式化单行诊断 — 供后台任务列表直接展示</summary>
    /// <returns>如 <c>expired=3 waited=2 stopped=1 cancelled=0 hard_killed=0 subagent_expired=0 tool_offloaded=4 tool_completed=3</c></returns>
    public static string FormatLine() => Snapshot().ToString();
}
