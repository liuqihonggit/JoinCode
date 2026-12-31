namespace Hands.Tests.Shell;

/// <summary>
/// 后台任务信息里的活跃口径（ADR 0177）— 面板显示"已运行"不能再用墙钟差值：
/// 睡眠 3 小时之后的墙钟差会把 10 分钟的任务说成 3 小时，用户看到只会以为它快被超时杀掉了。
/// <para>口径归 <see cref="SessionToolMap"/> 所有（它持有每条任务的活跃锚点），
/// 注册表只负责把它带到对外信息上；没有登记时保持零值，由展示层决定"不知道就不说"。</para>
/// </summary>
public sealed class SystemActuatorRegistryActiveElapsedTests {
    [Fact]
    public async Task ListTasks_RegisteredLifecycle_CarriesActiveElapsedAndSuspended() {
        var clock = new SettableClock();
        var toolMap = new SessionToolMap(clock: clock);
        toolMap.Register(new ToolLifecycleInfo(
            ToolName: ToolName.Parse("bash"),
            ProcessId: 4242,
            StartTime: DateTime.UtcNow - TimeSpan.FromHours(3),
            TimeoutDuration: TimeSpan.FromMinutes(30),
            WarningThreshold: TimeSpan.FromMinutes(25),
            KillThreshold: TimeSpan.FromMinutes(30)) {
            InstanceId = "bg-1",
            SessionId = SessionId.From("sess-1"),
        });
        clock.Active = TimeSpan.FromMinutes(10);

        await using var registry = new SystemActuatorRegistry(TestFileSystem.Current, toolMap: toolMap);
        await registry.RegisterContextAsync(CreateContext(TaskId.From("bg-1"), "dotnet build"));

        var info = Assert.Single(await registry.ListTasksAsync());

        info.ActiveElapsed.Should().Be(TimeSpan.FromMinutes(10));
        // 墙钟走了 3h、活跃只有 10m → 剩下的都是睡眠，必须能被单独说出来
        info.Suspended.Should().BeGreaterThan(TimeSpan.FromHours(2));
    }

    [Fact]
    public async Task ListTasks_NoLifecycleEntry_LeavesActiveElapsedZero() {
        await using var registry = new SystemActuatorRegistry(TestFileSystem.Current);
        await registry.RegisterContextAsync(CreateContext(TaskId.From("bg-2"), "npm run dev"));

        var info = Assert.Single(await registry.ListTasksAsync());

        info.ActiveElapsed.Should().Be(TimeSpan.Zero);
        info.Suspended.Should().Be(TimeSpan.Zero);
    }

    /// <summary>可控进程上下文 — 任务只注册不执行（这里关心的是信息投影，不是进程生命周期）。</summary>
    private static ISystemActuatorCommandContext CreateContext(TaskId taskId, string command) {
        var context = new Mock<ISystemActuatorCommandContext>();
        context.SetupGet(c => c.TaskId).Returns(taskId);
        context.SetupGet(c => c.Command).Returns(command);
        context.SetupGet(c => c.ResultTask).Returns(
            new TaskCompletionSource<SystemActuatorExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously).Task);
        return context.Object;
    }

    /// <summary>活跃读数可外部设定的时钟（挂起读数不参与本用例断言，保持零）</summary>
    private sealed class SettableClock : IActiveRuntimeClock {
        public TimeSpan Active { get; set; }

        public TimeSpan Suspended => TimeSpan.Zero;

        public int WallRollbacks => 0;

        public TimeSpan LastGap => TimeSpan.Zero;

        public event Action<TimeSpan>? SuspendedDetected { add { } remove { } }

        public TimeSpan Advance(TimeSpan expectedInterval) => TimeSpan.Zero;
    }
}
