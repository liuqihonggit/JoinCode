namespace JoinCode.Gui.Tests.Hosting;

/// <summary>
/// 运行面板的托管工具任务门面（ADR 0173 §2.5 / §2.6）—— 面板看得到的只有这里翻译出来的东西，
/// 因此「按会话取」「停止即取消」「关会话不残留且不牵连别的会话」必须在这里被钉住。
/// <para>与 <c>DshJobServiceTests</c> 的分工：那边验证的是投影（假门面 → job 行），
/// 这里验证的是门面本身是否真的接上了 <see cref="IToolTaskHost"/> 与当前会话 —— 接线断了那边全绿也没意义。</para>
/// </summary>
public sealed class JccChatSessionToolTaskTests {
    /// <summary>取本会话任务：字段要带全，且绝不能把别的会话的任务列进来（串会话 = 在 A 里能停掉 B 的活）</summary>
    [Fact]
    public async Task GetBackgroundToolTasksAsync_ReturnsOnlyCurrentSessionTasks() {
        var host = new global::Tools.Handlers.ToolTaskHost(new TestClock());
        var mine = host.Start(new ToolTaskStartOptions("code_build", "code", SessionId.From("s-1")), Never);
        var other = host.Start(new ToolTaskStartOptions("github_pr_view", "github", SessionId.From("s-2")), Never);
        await using var session = NewSession(host, "s-1");

        var tasks = await session.GetBackgroundToolTasksAsync();

        var task = tasks.Should().ContainSingle().Subject;
        task.TaskId.Should().Be(mine.TaskId.Value);
        task.ToolName.Should().Be("code_build");
        task.GroupId.Should().Be("code");
        task.State.Should().Be(ToolTaskStatus.Running);
        task.Error.Should().BeNull();
        tasks.Should().NotContain(t => t.TaskId == other.TaskId.Value, "面板只能显示本会话的任务");
        host.CancelSession(SessionId.From("s-1"));
        host.CancelSession(SessionId.From("s-2"));
    }

    /// <summary>没有会话上下文或没有托管宿主时返回空列表 —— 精简装配/占位会话不该抛</summary>
    [Fact]
    public async Task GetBackgroundToolTasksAsync_WithoutSessionOrHost_ReturnsEmpty() {
        var host = new global::Tools.Handlers.ToolTaskHost(new TestClock());
        host.Start(new ToolTaskStartOptions("code_build", "code", SessionId.From("s-1")), Never);
        await using var withHostNoSession = NewSession(host, sessionId: null);
        await using var withSessionNoHost = NewSession(host: null, "s-1");

        (await withHostNoSession.GetBackgroundToolTasksAsync()).Should().BeEmpty();
        (await withSessionNoHost.GetBackgroundToolTasksAsync()).Should().BeEmpty();
        host.CancelSession(SessionId.From("s-1"));
    }

    /// <summary>停止按钮：运行中返回 true 且宿主立刻进终态；已结束返回 false，不能报"已停止"骗面板</summary>
    [Fact]
    public async Task StopBackgroundToolTaskAsync_OnlyReportsSuccessForRunningTasks() {
        var host = new global::Tools.Handlers.ToolTaskHost(new TestClock());
        var running = host.Start(new ToolTaskStartOptions("code_build", "code", SessionId.From("s-1")), Never);
        var done = host.Start(new ToolTaskStartOptions("github_pr_view", "github", SessionId.From("s-1")), _ => Task.FromResult(new ToolResult()));
        await done.Completion;
        await using var session = NewSession(host, "s-1");

        (await session.StopBackgroundToolTaskAsync(running.TaskId.Value)).Should().BeTrue();
        host.TryGet(running.TaskId)?.Status.Should().Be(ToolTaskStatus.Cancelled);
        (await session.StopBackgroundToolTaskAsync(done.TaskId.Value)).Should().BeFalse("已终态的任务没有可停止的东西");
        (await session.StopBackgroundToolTaskAsync("tooltask-unknown")).Should().BeFalse();
    }

    /// <summary>
    /// 停止不能跨会话：面板只列本会话任务，取消也必须同口径 ——
    /// 一个传错或捏造的 taskId 不该停掉另一个会话正在跑的活。
    /// </summary>
    [Fact]
    public async Task StopBackgroundToolTaskAsync_CannotStopAnotherSessionsTask() {
        var host = new global::Tools.Handlers.ToolTaskHost(new TestClock());
        var foreign = host.Start(new ToolTaskStartOptions("code_build", "code", SessionId.From("s-2")), Never);
        await using var session = NewSession(host, "s-1");

        (await session.StopBackgroundToolTaskAsync(foreign.TaskId.Value)).Should().BeFalse("不能停别的会话的任务");
        host.TryGet(foreign.TaskId)?.Status.Should().Be(ToolTaskStatus.Running, "被拒绝的取消不能真的把任务停掉");
        host.CancelSession(SessionId.From("s-2"));
    }

    /// <summary>
    /// 关会话要收尾本会话仍在跑的托管任务，但不能牵连同进程里别的会话。
    /// <para>这正是 §2.6 承诺的"关会话不残留"：只写一个 CancelSession 调用而不测，接错会话号也不会有人发现。</para>
    /// </summary>
    [Fact]
    public async Task DisposeAsync_CancelsOwnToolTasksWithoutTouchingOtherSessions() {
        var host = new global::Tools.Handlers.ToolTaskHost(new TestClock());
        host.Start(new ToolTaskStartOptions("code_build", "code", SessionId.From("s-1")), Never);
        host.Start(new ToolTaskStartOptions("github_pr_view", "github", SessionId.From("s-2")), Never);
        var session = NewSession(host, "s-1");

        await session.DisposeAsync();

        host.List(SessionId.From("s-1")).Should().BeEmpty("会话关闭后本会话的托管任务必须收尾");
        host.List(SessionId.From("s-2")).Should().ContainSingle("另一个会话的任务不受影响");
        host.CancelSession(SessionId.From("s-2"));
    }

    /// <summary>同一会话关闭两次只算一次收尾（Dispose 后再 Stop 不炸）</summary>
    [Fact]
    public async Task DisposeAsync_AfterStopSessionBackgroundWork_IsIdempotent() {
        var host = new global::Tools.Handlers.ToolTaskHost(new TestClock());
        host.Start(new ToolTaskStartOptions("code_build", "code", SessionId.From("s-1")), Never);
        var session = NewSession(host, "s-1");

        await session.StopSessionBackgroundWorkAsync();
        await session.DisposeAsync();

        host.List(SessionId.From("s-1")).Should().BeEmpty();
    }

    /// <summary>永不完成的任务体 — 用未完成的信号代替 Task.Delay（门禁 JCC3012 禁真实等待）</summary>
    private static Task<ToolResult> Never(CancellationToken cancellationToken) =>
        new TaskCompletionSource<ToolResult>(TaskCreationOptions.RunContinuationsAsynchronously).Task;

    /// <summary>按需装配：只注册本测试关心的两个服务，其余走 JccChatSession 的空值兜底</summary>
    private static JccChatSession NewSession(IToolTaskHost? host, string? sessionId) {
        var services = new ServiceCollection();
        if (host is not null) {
            services.AddSingleton(host);
        }
        if (sessionId is not null) {
            var context = new Mock<IChatContextManager>();
            context.SetupGet(c => c.SessionId).Returns(SessionId.From(sessionId));
            services.AddSingleton(context.Object);
        }
        var sp = services.BuildServiceProvider();
        #nullable disable
        return new JccChatSession(sp, null, new WorkflowConfig {
        #nullable enable
            Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" }
        });
    }

    /// <summary>固定时钟 — 托管任务只用到 GetUtcNow，其余成员按系统时间直出</summary>
    private sealed class TestClock : JoinCode.Abstractions.Clock.IClockService {
        public TimeProvider TimeProvider => TimeProvider.System;

        public DateTime GetUtcNow() => DateTime.UtcNow;

        public DateTime GetLocalNow() => DateTime.Now;

        public DateTimeOffset GetUtcNowOffset() => DateTimeOffset.UtcNow;
    }
}
