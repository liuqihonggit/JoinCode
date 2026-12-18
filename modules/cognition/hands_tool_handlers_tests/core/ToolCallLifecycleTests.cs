namespace Hands.ToolHandlers.Tests.Core;

/// <summary>
/// 工具调用生命周期状态机契约（ADR 0220）。
/// <para>锁住四件事：合法边能走通、非法边落空、终态先写者胜、Pending 只从 Offloaded 投影。
/// 这四条正是改造前散在 if 分支与 CAS 里、无法审计的部分。</para>
/// </summary>
public sealed class ToolCallLifecycleTests {
    private static ToolResult Text(string value) =>
        new() { Content = [new() { Type = ToolContentType.Text, Text = value }] };

    private static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AdmitForeground_ThenComplete_ReachesCompleted() {
        var lifecycle = new ToolCallLifecycle();

        Assert.Equal(ToolCallPhase.Declared, lifecycle.Phase);
        Assert.True(lifecycle.Admit(ToolCallOperation.AdmitForeground));
        Assert.Equal(ToolCallPhase.ForegroundWaiting, lifecycle.Phase);

        Assert.True(lifecycle.TryComplete(Text("done"), Now));
        Assert.Equal(ToolCallPhase.Completed, lifecycle.Phase);
        Assert.Equal("done", lifecycle.Terminal?.Result?.Content[0].Text);
    }

    [Fact]
    public void AdmitOffloaded_ProjectsPending() {
        var lifecycle = new ToolCallLifecycle();

        Assert.True(lifecycle.Admit(ToolCallOperation.AdmitOffloaded));

        Assert.Equal(ToolCallPhase.Offloaded, lifecycle.Phase);
        Assert.Equal(ToolResultState.Pending, lifecycle.ToResultState());
        Assert.Equal(ToolTaskStatus.Running, lifecycle.ToTaskStatus());
        Assert.False(lifecycle.IsTerminal);
    }

    [Fact]
    public void ExceedBudget_MovesToOffloaded_ThenCompletes() {
        var lifecycle = new ToolCallLifecycle();
        lifecycle.Admit(ToolCallOperation.AdmitForeground);

        Assert.True(lifecycle.TryExceedBudget());
        Assert.Equal(ToolCallPhase.Offloaded, lifecycle.Phase);
        Assert.Equal(ToolResultState.Pending, lifecycle.ToResultState());

        Assert.True(lifecycle.TryComplete(Text("late"), Now));
        Assert.Equal(ToolCallPhase.Completed, lifecycle.Phase);
        Assert.Equal(ToolResultState.Completed, lifecycle.ToResultState());
    }

    [Fact]
    public void ExceedBudget_FromOffloaded_IsIllegal() {
        var lifecycle = new ToolCallLifecycle();
        lifecycle.Admit(ToolCallOperation.AdmitOffloaded);

        // Offloaded 没有回到"再次转托管"的边：结果只能取或等，不能重新变成前台等待。
        Assert.False(lifecycle.TryExceedBudget());
        Assert.Equal(ToolCallPhase.Offloaded, lifecycle.Phase);
    }

    [Fact]
    public void ExceedBudget_AfterComplete_KeepsResult() {
        // 预算到期与完成撞车时的判定：终态已写 → ExceedBudget 返回 false，
        // 调用方据此返回真实结果而不是发一个假的 Pending（改造前这里会多发一次 Pending）。
        var lifecycle = new ToolCallLifecycle();
        lifecycle.Admit(ToolCallOperation.AdmitForeground);
        Assert.True(lifecycle.TryComplete(Text("already-built"), Now));

        Assert.False(lifecycle.TryExceedBudget());
        Assert.Equal(ToolCallPhase.Completed, lifecycle.Phase);
        Assert.Equal("already-built", lifecycle.Terminal?.Result?.Content[0].Text);
    }

    [Fact]
    public void CompleteThenCancel_KeepsFirstTerminal() {
        var lifecycle = new ToolCallLifecycle();
        lifecycle.Admit(ToolCallOperation.AdmitForeground);

        Assert.True(lifecycle.TryComplete(Text("first"), Now));
        Assert.False(lifecycle.TryCancel(null, Now.AddSeconds(1)));
        Assert.Equal(ToolCallPhase.Completed, lifecycle.Phase);
        Assert.Equal("first", lifecycle.Terminal?.Result?.Content[0].Text);
    }

    [Fact]
    public void CancelThenComplete_KeepsCancelled() {
        var lifecycle = new ToolCallLifecycle();
        lifecycle.Admit(ToolCallOperation.AdmitOffloaded);

        Assert.True(lifecycle.TryCancel(null, Now));
        Assert.False(lifecycle.TryComplete(Text("late"), Now.AddSeconds(1)));
        Assert.Equal(ToolCallPhase.Cancelled, lifecycle.Phase);
        Assert.Equal(ToolTaskStatus.Cancelled, lifecycle.ToTaskStatus());
    }

    [Fact]
    public void AdmitTwice_SecondIsRejected() {
        var lifecycle = new ToolCallLifecycle();
        Assert.True(lifecycle.Admit(ToolCallOperation.AdmitForeground));

        Assert.False(lifecycle.Admit(ToolCallOperation.AdmitOffloaded));
        Assert.Equal(ToolCallPhase.ForegroundWaiting, lifecycle.Phase);
    }

    [Fact]
    public void AbandonForeground_IsIllegal() {
        var lifecycle = new ToolCallLifecycle();
        lifecycle.Admit(ToolCallOperation.AdmitForeground);

        // Abandoned 的语义是"宿主退出，结果无人接收"，只有已交出去的调用才可能没人接。
        Assert.False(lifecycle.TryAbandon(Now));
        Assert.Equal(ToolCallPhase.ForegroundWaiting, lifecycle.Phase);
    }

    [Fact]
    public void AbandonOffloaded_ReachesAbandoned() {
        var lifecycle = new ToolCallLifecycle();
        lifecycle.Admit(ToolCallOperation.AdmitOffloaded);

        Assert.True(lifecycle.TryAbandon(Now));
        Assert.Equal(ToolCallPhase.Abandoned, lifecycle.Phase);
        Assert.Equal(ToolTaskStatus.Abandoned, lifecycle.ToTaskStatus());
        Assert.Equal(ToolResultState.Completed, lifecycle.ToResultState());
    }

    [Fact]
    public void Admit_WithTerminalOperation_IsRejected() {
        var lifecycle = new ToolCallLifecycle();

        Assert.False(lifecycle.Admit(ToolCallOperation.Complete));
        Assert.Equal(ToolCallPhase.Declared, lifecycle.Phase);
    }

    [Fact]
    public void PendingOnlyFromOffloaded() {
        // Pending = "已经交出去了"。Declared / ForegroundWaiting 都还在自己手里，投影必须是 Completed。
        Assert.Equal(ToolResultState.Completed, new ToolCallLifecycle().ToResultState());

        var waiting = new ToolCallLifecycle();
        waiting.Admit(ToolCallOperation.AdmitForeground);
        Assert.Equal(ToolResultState.Completed, waiting.ToResultState());

        var offloaded = new ToolCallLifecycle();
        offloaded.Admit(ToolCallOperation.AdmitOffloaded);
        Assert.Equal(ToolResultState.Pending, offloaded.ToResultState());
    }

    [Fact]
    public async Task ConcurrentCancelAndComplete_ExactlyOneWins() {
        // 每轮：同一个已转托管的实例上，取消与完成同时动手 —— 只能有一个赢家，
        // 且终态必被记录（这正是"结果双投"与"取消后又完成"两个历史缺口的守门测试）。
        var iterations = Enumerable.Range(0, 64).Select(_ => Task.Run(async () => {
            var lifecycle = new ToolCallLifecycle();
            lifecycle.Admit(ToolCallOperation.AdmitOffloaded);

            var complete = Task.Run(() => lifecycle.TryComplete(Text("done"), Now));
            var cancel = Task.Run(() => lifecycle.TryCancel(null, Now));
            await Task.WhenAll(complete, cancel);

            Assert.True(complete.Result ^ cancel.Result, "取消与完成必须恰好一个成功");
            Assert.True(lifecycle.IsTerminal);
            Assert.NotEqual(ToolCallPhase.Offloaded, lifecycle.Phase);
        })).ToArray();

        await Task.WhenAll(iterations);
    }
}