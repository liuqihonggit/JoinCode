namespace JoinCode.Abstractions.Clock;

/// <summary>
/// 活跃运行时时钟 — 只累计进程真正被调度执行的时长（ADR 0175）
/// <para>睡眠/休眠/挂起与墙钟跳变不计入预算：判定不再被"机器睡着了多久"影响。</para>
/// <para>
/// 挂起判据采用双判据，不依赖 QueryPerformanceCounter 在睡眠期间是否走字：
/// ① 单调钟增量远超预期推进间隔；② 墙钟比单调钟多走一截。命中任一即判为时间缺口。
/// </para>
/// </summary>
public interface IActiveRuntimeClock {
    /// <summary>累计活跃时长（不含挂起/睡眠）</summary>
    TimeSpan Active { get; }

    /// <summary>累计挂起时长（睡眠/休眠/墙钟前跳等时间缺口）</summary>
    TimeSpan Suspended { get; }

    /// <summary>墙钟回拨次数 — 只记录，不影响活跃累计</summary>
    int WallRollbacks { get; }

    /// <summary>最近一次检测到的时间缺口；没有缺口时为零</summary>
    TimeSpan LastGap { get; }

    /// <summary>
    /// 检测到睡眠/挂起时间缺口时触发 — 参数为本次缺口时长（ADR 0175 唤醒告知用户）
    /// <para>由宿主订阅并上屏"已感知睡眠、任务不会被判超时"，避免用户误以为后台任务已经跑了几个小时。</para>
    /// </summary>
    event Action<TimeSpan>? SuspendedDetected;

    /// <summary>推进一次活跃时钟</summary>
    /// <param name="expectedInterval">预期推进间隔（监控循环的 tick 周期）</param>
    /// <returns>本次检测到的时间缺口；没有缺口返回 <see cref="TimeSpan.Zero"/></returns>
    TimeSpan Advance(TimeSpan expectedInterval);
}

/// <summary>
/// 活跃运行时时钟实现 — 以单调钟为活跃增量，以墙钟相对单调钟的额外增量识别挂起（ADR 0175）
/// <para>线程安全：推进与读取共用一把锁；推进按 5s 级别调用，锁开销可忽略。</para>
/// </summary>
public sealed class ActiveRuntimeClock : IActiveRuntimeClock {
    private readonly TimeProvider _time;
    private readonly TimeSpan _suspendThreshold;
    private readonly object _gate = new();

    private long _lastTimestamp;
    private DateTimeOffset _lastWall;
    private long _activeMs;
    private long _suspendedMs;
    private int _wallRollbacks;
    private long _lastGapMs;

    /// <summary>构造活跃时钟</summary>
    /// <param name="timeProvider">时间提供者（测试可注入假时钟；null=系统时钟）</param>
    /// <param name="suspendThreshold">挂起判定阈值（默认 60s）— 超过该缺口才判为睡眠/时钟跳变</param>
    public ActiveRuntimeClock(TimeProvider? timeProvider = null, TimeSpan? suspendThreshold = null) {
        _time = timeProvider ?? TimeProvider.System;
        _suspendThreshold = suspendThreshold ?? TimeSpan.FromSeconds(60);
        _lastTimestamp = _time.GetTimestamp();
        _lastWall = _time.GetUtcNow();
    }

    /// <inheritdoc />
    public TimeSpan Active {
        get {
            lock (_gate) return TimeSpan.FromMilliseconds(_activeMs);
        }
    }

    /// <inheritdoc />
    public TimeSpan Suspended {
        get {
            lock (_gate) return TimeSpan.FromMilliseconds(_suspendedMs);
        }
    }

    /// <inheritdoc />
    public int WallRollbacks {
        get {
            lock (_gate) return _wallRollbacks;
        }
    }

    /// <inheritdoc />
    public TimeSpan LastGap {
        get {
            lock (_gate) return TimeSpan.FromMilliseconds(_lastGapMs);
        }
    }

    /// <inheritdoc />
    public event Action<TimeSpan>? SuspendedDetected;

    /// <inheritdoc />
    public TimeSpan Advance(TimeSpan expectedInterval) {
        TimeSpan gap;
        lock (_gate) {
            gap = AdvanceLocked(expectedInterval);
        }

        // 事件在锁外触发 — 订阅方可能上屏/唤醒，不能把外部调用塞进时钟锁
        if (gap > TimeSpan.Zero)
            SuspendedDetected?.Invoke(gap);
        return gap;
    }

    /// <summary>
    /// 推进实现（持锁）— 识别时间缺口并把本次增量归入挂起而非活跃
    /// </summary>
    /// <param name="expectedInterval">预期推进间隔</param>
    /// <returns>本次缺口；正常返回零</returns>
    private TimeSpan AdvanceLocked(TimeSpan expectedInterval) {
        var nowTimestamp = _time.GetTimestamp();
        var nowWall = _time.GetUtcNow();

        var monoDelta = _time.GetElapsedTime(_lastTimestamp, nowTimestamp);
        var wallDelta = nowWall - _lastWall;
        _lastTimestamp = nowTimestamp;
        _lastWall = nowWall;

        if (monoDelta < TimeSpan.Zero)
            monoDelta = TimeSpan.Zero;

        // 墙钟回拨（手动改表/NTP 校时）：只计数，不让它缩短或延长预算
        if (wallDelta < TimeSpan.Zero) {
            _wallRollbacks++;
            wallDelta = TimeSpan.Zero;
        }

        var gap = TimeSpan.Zero;
        if (monoDelta - expectedInterval > _suspendThreshold)
            gap = monoDelta;
        else if (wallDelta - monoDelta > _suspendThreshold)
            gap = wallDelta;

        if (gap > TimeSpan.Zero) {
            _suspendedMs += (long)gap.TotalMilliseconds;
            _lastGapMs = (long)gap.TotalMilliseconds;
            return gap;
        }

        _activeMs += (long)monoDelta.TotalMilliseconds;
        _lastGapMs = 0;
        return TimeSpan.Zero;
    }
}
