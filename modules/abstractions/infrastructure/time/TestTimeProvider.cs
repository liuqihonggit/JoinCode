namespace Infrastructure.Time;

/// <summary>
/// 可驱动的测试时钟 — 由 <c>JCC_TEST_CLOCK_*</c> 环境变量激活（TASK164 §5.3 C1-C3）。
/// <para>
/// 只在 exe 级验收时使用：验收脚本设置环境变量 → 进程内所有 <see cref="GetUtcNow"/> 在指定次数后
/// 回拨或前跳，<see cref="GetTimestamp"/> 同步前跳以模拟单调钟跳变。未设置任何变量时
/// <see cref="FromEnvironment"/> 返回 <see langword="null"/>，调用方回落 <see cref="TimeProvider.System"/>。
/// </para>
/// <para>
/// 为什么不用进程内 API 推进：C1-C3 要求证明「真实进程在墙钟被改动时行为正确」，
/// 进程内手动 Advance 只能证明算法，不能证明接缝真的接在 exe 启动路径上。
/// </para>
/// </summary>
public sealed class TestTimeProvider : TimeProvider {
    /// <summary>墙钟固定偏移（毫秒，可负）。用于让进程一开始就处在偏后的时间基准上。</summary>
    public const string OffsetEnvVar = "JCC_TEST_CLOCK_OFFSET_MS";

    /// <summary>墙钟回拨量（毫秒）— 第 <see cref="TriggerEnvVar"/> 次取时起回拨。</summary>
    public const string RollbackEnvVar = "JCC_TEST_CLOCK_ROLLBACK_MS";

    /// <summary>墙钟与单调钟前跳量（毫秒）— 第 <see cref="TriggerEnvVar"/> 次取时之后生效（墙钟比回拨晚一次取时，保证与单调钟同一次推进内跳变）。</summary>
    public const string JumpEnvVar = "JCC_TEST_CLOCK_JUMP_MS";

    /// <summary>跳变触发点（第几次 <see cref="GetUtcNow"/> 起生效，默认 2）。</summary>
    public const string TriggerEnvVar = "JCC_TEST_CLOCK_TRIGGER_AT";

    private readonly TimeSpan _wallOffset;
    private readonly TimeSpan _rollback;
    private readonly TimeSpan _jump;
    private readonly int _triggerAt;
    private readonly long _baseTimestamp;
    private int _calls;

    /// <summary>构造测试时钟。</summary>
    /// <param name="wallOffset">墙钟固定偏移。</param>
    /// <param name="rollback">回拨量（非负）。</param>
    /// <param name="jump">前跳量（非负）。</param>
    /// <param name="triggerAt">第几次取时起生效（≥1）。</param>
    public TestTimeProvider(TimeSpan wallOffset, TimeSpan rollback, TimeSpan jump, int triggerAt = 2) {
        if (triggerAt < 1)
            throw new ArgumentOutOfRangeException(nameof(triggerAt), triggerAt, "触发点必须 ≥1");
        _wallOffset = wallOffset;
        _rollback = rollback < TimeSpan.Zero ? TimeSpan.Zero : rollback;
        _jump = jump < TimeSpan.Zero ? TimeSpan.Zero : jump;
        _triggerAt = triggerAt;
        _baseTimestamp = Stopwatch.GetTimestamp();
    }

    /// <summary>配置的回拨量。</summary>
    public TimeSpan Rollback => _rollback;

    /// <summary>配置的前跳量。</summary>
    public TimeSpan Jump => _jump;

    /// <summary>已发生的取时次数（含构造期的一次）。</summary>
    public int Calls => Volatile.Read(ref _calls);

    /// <summary>跳变是否已经生效。</summary>
    public bool HasFired => Volatile.Read(ref _calls) >= _triggerAt;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() {
        var call = Interlocked.Increment(ref _calls);
        var now = DateTimeOffset.UtcNow + _wallOffset;
        if (call >= _triggerAt && _rollback > TimeSpan.Zero) {
            now -= _rollback;
        }
        // 前跳比回拨晚一次取时生效，才能和单调钟「同一次推进」内一起跳：
        // ActiveRuntimeClock.AdvanceCore 先读单调钟再读墙钟。单调钟在 _calls 达到触发点之后才跳，
        // 墙钟若也在第 triggerAt 次就跳，第一次 Advance 只看到墙钟跳（记一次缺口）、第二次才看到
        // 单调钟跳（再记一次）—— 一次 3h 前跳被报成 6h。
        if (call > _triggerAt && _jump > TimeSpan.Zero) {
            now += _jump;
        }
        return now;
    }

    /// <inheritdoc />
    public override long TimestampFrequency => Stopwatch.Frequency;

    /// <inheritdoc />
    public override long GetTimestamp() {
        var ticks = Stopwatch.GetTimestamp() - _baseTimestamp;
        if (Volatile.Read(ref _calls) >= _triggerAt && _jump > TimeSpan.Zero) {
            var jumpTicks = (long)(_jump.TotalSeconds * Stopwatch.Frequency);
            if (jumpTicks > 0)
                ticks += jumpTicks;
        }
        return ticks;
    }

    /// <summary>
    /// 按环境变量构造测试时钟；三个跳变量全为 0（或都未设置）时返回 <see langword="null"/>。
    /// </summary>
    /// <returns>测试时钟或 <see langword="null"/>。</returns>
    public static TestTimeProvider? FromEnvironment() {
        var offsetMs = ReadLong(OffsetEnvVar);
        var rollbackMs = ReadLong(RollbackEnvVar);
        var jumpMs = ReadLong(JumpEnvVar);
        if (offsetMs == 0 && rollbackMs == 0 && jumpMs == 0)
            return null;

        var triggerAt = (int)ReadLong(TriggerEnvVar, 2);
        return new TestTimeProvider(
            TimeSpan.FromMilliseconds(offsetMs),
            TimeSpan.FromMilliseconds(rollbackMs),
            TimeSpan.FromMilliseconds(jumpMs),
            triggerAt);
    }

    private static long ReadLong(string name, long fallback = 0) {
        var raw = Environment.GetEnvironmentVariable(name);
        return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }
}
