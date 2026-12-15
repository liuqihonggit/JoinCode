namespace Infrastructure.Time;

/// <summary>
/// 时钟测试接缝 — 组合根解析 <see cref="TimeProvider"/> 的唯一入口（TASK164 §5.3 C1-C3）。
/// <para>
/// 未设置 <c>JCC_TEST_CLOCK_*</c> 时 <see cref="Current"/> 就是 <see cref="TimeProvider.System"/>，
/// <see cref="SelfCheckAsync"/> 直接返回，不创建任何对象。
/// </para>
/// <para>
/// 启用后自检**真实使用** <see cref="ActiveRuntimeClock"/>（生产同一份判定代码）走两次推进：
/// 第一次建立锚点，第二次命中回拨/前跳。这样 [CLOCK] 打点证明的是「判定逻辑在真实进程里被驱动」，
/// 而不是脚本自己算出来的结论。
/// </para>
/// </summary>
public static class ClockSeam {
    private static readonly TestTimeProvider? TestClock = TestTimeProvider.FromEnvironment();
    private static int _selfChecked;

    /// <summary>是否由 <c>JCC_TEST_CLOCK_*</c> 激活了测试时钟。</summary>
    public static bool IsTestClockEnabled => TestClock is not null;

    /// <summary>组合根使用的时钟：测试时钟优先，否则系统时钟。</summary>
    public static TimeProvider Current => TestClock is null ? TimeProvider.System : TestClock;

    /// <summary>
    /// 启用测试时钟时执行一次回拨/前跳自检并打 <c>[CLOCK]</c> 点；未启用时零开销直接返回。
    /// <para>进程内只执行一次（多次子命令共享同一进程状态）。</para>
    /// </summary>
    /// <returns>自检完成的任务；未启用时立即完成。</returns>
    /// <exception cref="InvalidOperationException">活跃时长出现倒退时抛出（纵深防御断言）。</exception>
    public static async Task SelfCheckAsync() {
        var provider = TestClock;
        if (provider is null)
            return;
        if (Interlocked.Exchange(ref _selfChecked, 1) == 1)
            return;

        // 阈值 1s：验收只驱动毫秒级跳变，不需要等 60s 的生产阈值。
        var clock = new ActiveRuntimeClock(provider, FeatureFlagCatalog.GetTimeSpan("ClockSeam.DurationMs"));

        // 先让真实时间走一小段，活跃量才是一个可观测的非零值（否则两次推进间隔微秒级，active 恒为 0，
        // 「不倒退」就退化成 0>=0，证明力不够）。仅在测试时钟启用时付这 40ms。
        await Task.Delay(FeatureFlagCatalog.GetTimeSpan("ClockSeam.DelayMs")).ConfigureAwait(false);

        // 第一次推进：建立锚点（构造期已取过一次时间，这里触发第 2 次 → 跳变生效）。
        clock.Advance(FeatureFlagCatalog.GetTimeSpan("ClockSeam.Duration1Ms"));
        var activeBefore = clock.Active;

        await Task.Delay(FeatureFlagCatalog.GetTimeSpan("ClockSeam.Delay1Ms")).ConfigureAwait(false);

        // 第二次推进：单调钟若被前跳，本次 delta 会远超阈值。
        var gap = clock.Advance(FeatureFlagCatalog.GetTimeSpan("ClockSeam.Duration2Ms"));
        var activeAfter = clock.Active;
        var rollbacks = clock.WallRollbacks;
        var suspended = clock.Suspended;

        if (rollbacks > 0) {
            Diag.WriteLine(
                $"[CLOCK] wall-rollback count={rollbacks} rollbackMs={(long)provider.Rollback.TotalMilliseconds} " +
                $"activeMs={(long)activeAfter.TotalMilliseconds}");
        }

        if (suspended > TimeSpan.Zero) {
            Diag.WriteLine(
                $"[CLOCK] suspended gapMs={(long)gap.TotalMilliseconds} totalMs={(long)suspended.TotalMilliseconds} " +
                $"jumpMs={(long)provider.Jump.TotalMilliseconds}");
        }

        // 回拨只计数，绝不能把已累计的活跃时长拉回去（ADR 0177）。
        if (activeAfter < activeBefore) {
            Diag.WriteLine(
                $"[CLOCK] active-regressed beforeMs={(long)activeBefore.TotalMilliseconds} " +
                $"afterMs={(long)activeAfter.TotalMilliseconds}");
            throw new InvalidOperationException(
                $"[CLOCK] 活跃时长倒退: before={(long)activeBefore.TotalMilliseconds}ms, " +
                $"after={(long)activeAfter.TotalMilliseconds}ms — 时间回拨不得影响已累计时长（ADR 0177）。");
        }

        Diag.WriteLine(
            $"[CLOCK] self-check rollbacks={rollbacks} suspendedMs={(long)suspended.TotalMilliseconds} " +
            $"activeMs={(long)activeAfter.TotalMilliseconds} fired={provider.HasFired}");
    }
}
