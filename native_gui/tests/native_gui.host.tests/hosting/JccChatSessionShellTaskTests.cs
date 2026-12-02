namespace JoinCode.Gui.Tests.Hosting;

/// <summary>
/// 面板上的 shell 后台进程（ADR 0177 需求⑥）：列表按会话过滤、停止同口径、睡眠单独标出。
/// <para>
/// 与 <c>JccChatSessionToolTaskTests</c> 分工：那边是托管工具任务，这边是真实子进程 ——
/// 两类任务的"看得到 / 停得掉 / 不串会话"必须各自成立，不能靠一个成立去推断另一个。
/// </para>
/// </summary>
public sealed class JccChatSessionShellTaskTests {
    /// <summary>只列本会话与未归因的条目；别的会话的进程不能出现在当前面板里</summary>
    [Fact]
    public async Task GetBackgroundShellTasksAsync_FiltersBySessionAndShowsSleep() {
        var clock = new StubActiveClock();
        var map = new global::Services.SystemActuator.SessionToolMap(null, clock);
        map.Register(Entry("bash:dotnet run", instance: "i-mine", pid: int.MaxValue, sessionId: "s-1"));
        map.Register(Entry("bash:npm build", instance: "i-other", pid: int.MaxValue - 1, sessionId: "s-2"));
        map.Register(Entry("bash:git status", instance: "i-anon", pid: int.MaxValue - 2, sessionId: null));
        clock.Advance(TimeSpan.FromMinutes(10));
        await using var session = NewSession(map, "s-1");

        var tasks = await session.GetBackgroundShellTasksAsync();

        tasks.Select(task => task.TaskId).Should().BeEquivalentTo(["i-mine", "i-anon"],
            "本会话的与未归因的都要看得到；别的会话的不能混进来");
        var mine = tasks.Single(task => task.TaskId == "i-mine");
        mine.Command.Should().Be("bash:dotnet run");
        mine.State.Should().Be("running");
        mine.ActiveElapsed.Should().Be(TimeSpan.FromMinutes(10));
        // 注册与读取之间的真实时间差会落在 Suspended 里（墙钟 - 活跃），显示层按一个 tick 过滤噪声
        mine.Suspended.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    /// <summary>停止不能跨会话：面板看不到的东西也不该被一个传对的 id 停掉</summary>
    [Fact]
    public async Task StopBackgroundShellTaskAsync_CannotStopAnotherSessionsProcess() {
        var map = new global::Services.SystemActuator.SessionToolMap(null, new StubActiveClock());
        map.Register(Entry("bash:dotnet run", instance: "i-other", pid: int.MaxValue, sessionId: "s-2"));
        await using var session = NewSession(map, "s-1");

        (await session.StopBackgroundShellTaskAsync("i-other")).Should().BeFalse("不能停别的会话的进程");
        map.Get("i-other").Should().NotBeNull("被拒绝的停止不能顺手把条目删掉");
    }

    /// <summary>未知句柄返回 false，不抛也不误伤</summary>
    [Fact]
    public async Task StopBackgroundShellTaskAsync_UnknownHandle_ReturnsFalse() {
        var map = new global::Services.SystemActuator.SessionToolMap(null, new StubActiveClock());
        await using var session = NewSession(map, "s-1");

        (await session.StopBackgroundShellTaskAsync("i-missing")).Should().BeFalse();
    }

    /// <summary>没有工具生命周期表时返回空列表（精简装配/占位会话不该抛）</summary>
    [Fact]
    public async Task GetBackgroundShellTasksAsync_WithoutToolMap_ReturnsEmpty() {
        await using var session = NewSession(map: null, sessionId: "s-1");

        (await session.GetBackgroundShellTasksAsync()).Should().BeEmpty();
    }

    /// <summary>造一个归因到指定会话的 shell 条目</summary>
    private static global::Services.SystemActuator.ToolLifecycleInfo Entry(
        string command, string instance, int pid, string? sessionId) =>
        new(command, pid, DateTime.UtcNow.AddMinutes(-10),
            TimeoutDuration: TimeSpan.FromMinutes(30),
            WarningThreshold: TimeSpan.FromMinutes(5),
            KillThreshold: TimeSpan.FromMinutes(20)) {
            InstanceId = instance,
            SessionId = sessionId,
        };

    /// <summary>构造注入了工具生命周期表的会话门面</summary>
    private static JccChatSession NewSession(global::Services.SystemActuator.SessionToolMap? map, string? sessionId) {
        var services = new ServiceCollection();
        if (map is not null) {
            services.AddSingleton(map);
        }
        if (sessionId is not null) {
            var context = new Mock<IChatContextManager>();
            context.SetupGet(c => c.SessionId).Returns(sessionId);
            services.AddSingleton(context.Object);
        }
        var provider = services.BuildServiceProvider();
        #nullable disable
        return new JccChatSession(provider, null, new WorkflowConfig {
        #nullable enable
            Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
        });
    }

    /// <summary>可推进的活跃时钟（只用于让 ActiveElapsed 有确定值）</summary>
    private sealed class StubActiveClock : JoinCode.Abstractions.Clock.IActiveRuntimeClock {
        private TimeSpan _active;

        public TimeSpan Active => _active;

        public TimeSpan Suspended => TimeSpan.Zero;

        public int WallRollbacks => 0;

        public TimeSpan LastGap => TimeSpan.Zero;

        public event Action<TimeSpan>? SuspendedDetected {
            add { }
            remove { }
        }

        public TimeSpan Advance(TimeSpan expectedInterval) {
            _active += expectedInterval;
            return TimeSpan.Zero;
        }
    }
}
