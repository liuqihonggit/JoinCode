namespace JoinCode.Gui.Tests.Hosting;

/// <summary>
/// 会话门面到活跃时钟的接线（ADR 0177 需求⑤）：
/// <c>JccChatSession</c> 只是把时钟事件转给宿主，但这条转发断了的话 GUI 侧收不到任何提示，
/// 而 <c>DshHostServices</c> 的测试会照样全绿（它测的是自己的订阅）。所以接线要单独钉住。
/// </summary>
public sealed class JccChatSessionSuspendedTests {
    /// <summary>时钟报缺口 → 门面必须转发出去（用户看到"已感知睡眠"的唯一入口）</summary>
    [Fact]
    public async Task ClockSuspended_IsForwardedToHost() {
        var clock = new StubActiveClock();
        await using var session = NewSession(clock);

        var gaps = new List<TimeSpan>();
        session.SuspendedDetected += gaps.Add;

        clock.Raise(TimeSpan.FromHours(3));

        gaps.Should().ContainSingle().Which.Should().Be(TimeSpan.FromHours(3));
    }

    /// <summary>释放后退订 —— 进程级时钟不能一直握住已关闭的会话（ADR 0219 订阅 token 语义）</summary>
    [Fact]
    public async Task Dispose_UnsubscribesFromClock() {
        var clock = new StubActiveClock();
        var session = NewSession(clock);
        var gaps = new List<TimeSpan>();
        session.SuspendedDetected += gaps.Add;

        await session.DisposeAsync();
        clock.Raise(TimeSpan.FromMinutes(10));

        gaps.Should().BeEmpty("释放后的会话不该再收到时钟事件");
    }

    /// <summary>容器里没有活跃时钟时不能炸（CLI/精简装配路径）</summary>
    [Fact]
    public async Task WithoutClock_DoesNotThrow() {
        await using var session = NewSession(clock: null);

        var gaps = new List<TimeSpan>();
        session.SuspendedDetected += gaps.Add;
        gaps.Should().BeEmpty();
    }

    /// <summary>构造一个只注入了活跃时钟的会话门面</summary>
    private static JccChatSession NewSession(StubActiveClock? clock) {
        var services = new ServiceCollection();
        if (clock is not null) {
            services.AddSingleton(new global::Services.SystemActuator.SessionToolMap(null, clock));
        }
        var provider = services.BuildServiceProvider();
        #nullable disable
        return new JccChatSession(provider, null, new WorkflowConfig {
        #nullable enable
            Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
        });
    }

    /// <summary>可主动制造睡眠缺口的活跃时钟桩（生产实现只会在监控循环里自然触发）</summary>
    private sealed class StubActiveClock : JoinCode.Abstractions.Clock.IActiveRuntimeClock {
        private TimeSpan _active;

        public TimeSpan Active => _active;

        public TimeSpan Suspended { get; private set; }

        public int WallRollbacks => 0;

        public TimeSpan LastGap { get; private set; }

        public event Action<TimeSpan>? SuspendedDetected;

        public TimeSpan Advance(TimeSpan expectedInterval) {
            _active += expectedInterval;
            return TimeSpan.Zero;
        }

        /// <summary>模拟一次睡眠恢复</summary>
        /// <param name="gap">被剔除的时间缺口</param>
        public void Raise(TimeSpan gap) {
            LastGap = gap;
            Suspended += gap;
            SuspendedDetected?.Invoke(gap);
        }
    }
}
