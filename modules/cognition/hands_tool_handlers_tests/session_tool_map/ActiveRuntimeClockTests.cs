namespace Hands.ToolHandlers.Tests;

/// <summary>
/// 活跃运行时时钟 — 睡眠/唤醒口径的确定性验证（ADR 0175）
/// <para>四个场景覆盖两种 QPC 语义（睡眠停走 / 睡眠仍走）与墙钟回拨。</para>
/// </summary>
public sealed class ActiveRuntimeClockTests {
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Threshold = TimeSpan.FromSeconds(60);

    [Fact]
    public void Normal_Tick_Adds_Monotonic_Delta() {
        var fake = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var clock = new ActiveRuntimeClock(fake, Threshold);

        fake.AdvanceBoth(Tick);
        clock.Advance(Tick).Should().Be(TimeSpan.Zero);

        clock.Active.Should().Be(Tick);
        clock.Suspended.Should().Be(TimeSpan.Zero);
        clock.LastGap.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void Monotonic_Frozen_While_Wall_Jumps_Is_Suspend() {
        // QPC 在睡眠期间停走：单调钟没动，墙钟走了 3h
        var fake = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var clock = new ActiveRuntimeClock(fake, Threshold);

        fake.AdvanceWallOnly(TimeSpan.FromHours(3));
        clock.Advance(Tick).Should().Be(TimeSpan.FromHours(3));

        clock.Active.Should().Be(TimeSpan.Zero, "睡眠不能被当成运行");
        clock.Suspended.Should().Be(TimeSpan.FromHours(3));
        clock.LastGap.Should().Be(TimeSpan.FromHours(3));
    }

    [Fact]
    public void Both_Clocks_Jump_Is_Suspend() {
        // QPC 在睡眠期间仍走：两个钟一起跳 3h，靠"推进间隔远超预期"识别
        var fake = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var clock = new ActiveRuntimeClock(fake, Threshold);

        fake.AdvanceBoth(TimeSpan.FromHours(3));
        clock.Advance(Tick).Should().Be(TimeSpan.FromHours(3));

        clock.Active.Should().Be(TimeSpan.Zero);
        clock.Suspended.Should().Be(TimeSpan.FromHours(3));
    }

    [Fact]
    public void Wall_Rollback_Does_Not_Extend_Or_Shorten_Budget() {
        var fake = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var clock = new ActiveRuntimeClock(fake, Threshold);

        fake.AdvanceWallOnly(TimeSpan.FromHours(-1));
        fake.AdvanceMonotonicOnly(Tick);
        clock.Advance(Tick).Should().Be(TimeSpan.Zero);

        clock.WallRollbacks.Should().Be(1, "回拨只计数");
        clock.Active.Should().Be(Tick, "回拨不能让预算倒着走，也不能凭空延长");
        clock.Suspended.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void Tick_After_Resume_Adds_Only_New_Active_Time() {
        var fake = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var clock = new ActiveRuntimeClock(fake, Threshold);

        fake.AdvanceWallOnly(TimeSpan.FromHours(3));
        clock.Advance(Tick);

        fake.AdvanceBoth(Tick);
        clock.Advance(Tick);

        clock.Active.Should().Be(Tick, "唤醒后的新 tick 才计入活跃");
        clock.Suspended.Should().Be(TimeSpan.FromHours(3), "历史缺口保持可观测");
    }

    /// <summary>假时间源 — 墙钟与单调钟可分别推进，用于构造两种睡眠语义</summary>
    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider {
        private DateTimeOffset _utcNow = start;
        private long _timestamp;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public override long GetTimestamp() => _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        /// <summary>两个钟同时推进</summary>
        /// <param name="delta">推进量</param>
        public void AdvanceBoth(TimeSpan delta) {
            _utcNow += delta;
            _timestamp += delta.Ticks;
        }

        /// <summary>只推进墙钟（模拟 QPC 睡眠停走）</summary>
        /// <param name="delta">推进量</param>
        public void AdvanceWallOnly(TimeSpan delta) => _utcNow += delta;

        /// <summary>只推进单调钟（模拟墙钟回拨/跳变）</summary>
        /// <param name="delta">推进量</param>
        public void AdvanceMonotonicOnly(TimeSpan delta) => _timestamp += delta.Ticks;
    }
}
