namespace Hands.ToolHandlers.Tests.Core;

/// <summary>
/// DSG064 P1 — <see cref="ToolTaskHost"/> 托管瞬态重试循环：退避重试、次数/预算耗尽、取消即时生效、终态前不完成 Completion。
/// </summary>
public sealed class ToolTaskHostRetryTests {
    private static ToolResult Text(string value) =>
        new() { Content = [new() { Type = ToolContentType.Text, Text = value }] };

    private static ToolResult Transient(string message = "Bad Gateway") =>
        ToolResultBuilder.Error().WithText(message).WithErrorType(ToolErrorType.ExecutionFailed, ToolErrorCode.UpstreamTransient).Build();

    private sealed class ScriptedRetryPolicy : IToolTaskRetryPolicy {
        public int MaxAttempts { get; init; } = 3;
        public TimeSpan Delay { get; init; } = TimeSpan.FromMilliseconds(5);
        public string? LastCheckedTool { get; private set; }

        public bool ShouldRetry(ToolTaskStartOptions options, ToolResult result) {
            LastCheckedTool = options.ToolName;
            return result.IsError && ToolErrorCodes.IsTransient(result.ErrorCode);
        }

        public TimeSpan NextDelay(int attempt) => Delay;

        public bool BudgetExhausted(int attempt, TimeSpan activeElapsed) => attempt >= MaxAttempts;
    }

    [Fact]
    public async Task TransientFailure_RetriesInBackground_ThenSucceeds() {
        var policy = new ScriptedRetryPolicy();
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService(), retryPolicy: policy);
        var attempts = 0;

        var handle = host.Start(
            new ToolTaskStartOptions("gh_run_wait", "github", "session-a"),
            _ => {
                var current = Interlocked.Increment(ref attempts);
                return Task.FromResult(current < 2 ? Transient() : Text("ok"));
            });

        var result = await handle.Completion;

        Assert.False(result.IsError);
        Assert.Equal("ok", result.GetFirstText());
        Assert.Equal(2, attempts);
        Assert.Equal("gh_run_wait", policy.LastCheckedTool);
        var snapshot = Assert.IsType<ToolTaskSnapshot>(host.TryGet(handle.TaskId));
        Assert.Equal(ToolTaskStatus.Completed, snapshot.Status);
        Assert.Equal(2, snapshot.Attempt);
        Assert.Equal("Bad Gateway", snapshot.LastRetryError);
        Assert.Null(snapshot.NextRetryAt);
    }

    [Fact]
    public async Task TransientFailure_Exhausted_ReturnsTerminalErrorWithAttemptCount() {
        var policy = new ScriptedRetryPolicy { MaxAttempts = 3 };
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService(), retryPolicy: policy);
        var attempts = 0;

        var handle = host.Start(
            new ToolTaskStartOptions("gh_run_wait", "github", "session-a"),
            _ => {
                Interlocked.Increment(ref attempts);
                return Task.FromResult(Transient("HTTP 502 仍然失败"));
            });

        var result = await handle.Completion;

        Assert.True(result.IsError);
        Assert.Equal(3, attempts);
        var text = result.GetFirstText();
        Assert.Contains("已尝试 3 次（自动重试 2 次）仍失败", text, StringComparison.Ordinal);
        Assert.Contains("HTTP 502 仍然失败", text, StringComparison.Ordinal);
        Assert.Equal(ToolErrorCode.UpstreamTransient.ToValue(), result.ErrorCode);
        var snapshot = Assert.IsType<ToolTaskSnapshot>(host.TryGet(handle.TaskId));
        Assert.Equal(ToolTaskStatus.Completed, snapshot.Status);
        Assert.Equal(3, snapshot.Attempt);
        Assert.Equal("HTTP 502 仍然失败", snapshot.LastRetryError);
        Assert.Null(snapshot.NextRetryAt);
    }

    [Fact]
    public async Task NonTransientFailure_DoesNotRetry() {
        var policy = new ScriptedRetryPolicy();
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService(), retryPolicy: policy);
        var attempts = 0;

        var handle = host.Start(
            new ToolTaskStartOptions("gh_run_wait", "github", "session-a"),
            _ => {
                Interlocked.Increment(ref attempts);
                return Task.FromResult(ToolResultBuilder.Error().WithText("Run 不存在").Build());
            });

        var result = await handle.Completion;

        Assert.True(result.IsError);
        Assert.Equal(1, attempts);
        var snapshot = Assert.IsType<ToolTaskSnapshot>(host.TryGet(handle.TaskId));
        Assert.Equal(1, snapshot.Attempt);
        Assert.Null(snapshot.LastRetryError);
    }

    [Fact]
    public async Task RetryBackoff_KeepsTaskRunning_AndCompletionPendingUntilTerminal() {
        var policy = new ScriptedRetryPolicy { Delay = TimeSpan.FromMilliseconds(1) };
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService(), retryPolicy: policy);
        var secondAttemptStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;

        var handle = host.Start(
            new ToolTaskStartOptions("gh_run_wait", "github", "session-a"),
            async _ => {
                if (Interlocked.Increment(ref attempts) == 1) return Transient();
                secondAttemptStarted.TrySetResult(true);
                await release.Task;
                return Text("ok");
            });

        await secondAttemptStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var running = Assert.IsType<ToolTaskSnapshot>(host.TryGet(handle.TaskId));
        Assert.Equal(ToolTaskStatus.Running, running.Status);
        Assert.Equal(2, running.Attempt);
        Assert.False(handle.Completion.IsCompleted);

        release.SetResult(true);
        var result = await handle.Completion;
        Assert.False(result.IsError);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task CancellationDuringRetryBackoff_CancelsImmediately() {
        var policy = new ScriptedRetryPolicy { Delay = TimeSpan.FromSeconds(30) };
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService(), retryPolicy: policy);
        var attempts = 0;

        var handle = host.Start(
            new ToolTaskStartOptions("gh_run_wait", "github", "session-a"),
            _ => {
                Interlocked.Increment(ref attempts);
                return Task.FromResult(Transient());
            });

        // 等第一次失败进入退避（Attempt 已递增到 2 且 NextRetryAt 非空）。
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        ToolTaskSnapshot? waiting = null;
        while (DateTime.UtcNow < deadline) {
            waiting = host.TryGet(handle.TaskId);
            if (waiting is { Attempt: 2, NextRetryAt: not null }) break;
            await Task.Delay(10);
        }
        Assert.NotNull(waiting);
        Assert.Equal(ToolTaskStatus.Running, waiting.Status);
        Assert.Equal(2, waiting.Attempt);
        Assert.NotNull(waiting.NextRetryAt);

        Assert.True(host.TryCancel(handle.TaskId));

        var result = await handle.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(result.IsError);
        Assert.Equal(1, attempts);
        var snapshot = Assert.IsType<ToolTaskSnapshot>(host.TryGet(handle.TaskId));
        Assert.Equal(ToolTaskStatus.Cancelled, snapshot.Status);
        Assert.Null(snapshot.NextRetryAt);
    }

    [Fact]
    public async Task WithoutRetryPolicy_TransientFailure_IsTerminalAtOnce() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var attempts = 0;

        var handle = host.Start(
            new ToolTaskStartOptions("gh_run_wait", "github", "session-a"),
            _ => {
                Interlocked.Increment(ref attempts);
                return Task.FromResult(Transient());
            });

        var result = await handle.Completion;
        Assert.True(result.IsError);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RetrySuccess_IncrementsTransientRetryMetrics() {
        var policy = new ScriptedRetryPolicy();
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService(), retryPolicy: policy);
        var attempts = 0;
        var before = BackgroundEventMetrics.Snapshot();

        var handle = host.Start(
            new ToolTaskStartOptions("gh_run_wait", "github", "session-a"),
            _ => Task.FromResult(Interlocked.Increment(ref attempts) == 1 ? Transient() : Text("ok")));

        var result = await handle.Completion;

        Assert.False(result.IsError);
        var after = BackgroundEventMetrics.Snapshot();
        Assert.Equal(before.TransientRetry + 1, after.TransientRetry);
        Assert.Equal(before.TransientRetrySucceeded + 1, after.TransientRetrySucceeded);
        Assert.Equal(before.TransientRetryExhausted, after.TransientRetryExhausted);
    }

    [Fact]
    public async Task RetryExhausted_IncrementsExhaustedMetric() {
        var policy = new ScriptedRetryPolicy { MaxAttempts = 2 };
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService(), retryPolicy: policy);
        var before = BackgroundEventMetrics.Snapshot();

        var handle = host.Start(
            new ToolTaskStartOptions("gh_run_wait", "github", "session-a"),
            _ => Task.FromResult(Transient()));

        var result = await handle.Completion;

        Assert.True(result.IsError);
        var after = BackgroundEventMetrics.Snapshot();
        Assert.Equal(before.TransientRetry + 1, after.TransientRetry);
        Assert.Equal(before.TransientRetryExhausted + 1, after.TransientRetryExhausted);
        Assert.Equal(before.TransientRetrySucceeded, after.TransientRetrySucceeded);
    }
}

/// <summary>
/// DSG064 P2 — 默认重试策略零件：结构化瞬态码 + yaml 声明 retry: transient 两个条件同时满足才重试，参数驱动次数与退避。
/// </summary>
public sealed class ToolTaskRetryPolicyTests {
    private static ToolResult ErrorWith(ToolErrorCode? code, string message = "fail") {
        var builder = ToolResultBuilder.Error().WithText(message);
        if (code is { } errorCode)
            builder = builder.WithErrorType(ToolErrorType.ExecutionFailed, errorCode);
        return builder.Build();
    }

    [Theory]
    [InlineData("EF005")]
    [InlineData("EF006")]
    public void ShouldRetry_DeclaredTransientTool_TransientCode_IsTrue(string code) {
        var policy = new ToolTaskRetryPolicy();
        var errorCode = code == "EF005" ? ToolErrorCode.UpstreamTransient : ToolErrorCode.UpstreamRateLimited;

        policy.ShouldRetry(new ToolTaskStartOptions("gh_run_wait", "github", "s"), ErrorWith(errorCode)).Should().BeTrue();
    }

    [Fact]
    public void ShouldRetry_DeclaredTransientTool_NonTransientError_IsFalse() {
        var policy = new ToolTaskRetryPolicy();
        var plain = ToolResultBuilder.Error().WithText("Run 不存在").Build();

        policy.ShouldRetry(new ToolTaskStartOptions("gh_run_wait", "github", "s"), plain).Should().BeFalse();
        policy.ShouldRetry(new ToolTaskStartOptions("gh_run_wait", "github", "s"),
            ErrorWith(ToolErrorCode.ExecutionFailedException)).Should().BeFalse();
    }

    [Fact]
    public void ShouldRetry_UndeclaredTool_IsFalse() {
        var policy = new ToolTaskRetryPolicy();

        policy.ShouldRetry(new ToolTaskStartOptions("shell_bash", "shell", "s"),
            ErrorWith(ToolErrorCode.UpstreamTransient)).Should().BeFalse();
    }

    [Fact]
    public void NextDelay_Exponential_WithCap() {
        var policy = new ToolTaskRetryPolicy();

        policy.NextDelay(1).Should().Be(TimeSpan.FromMilliseconds(2000));
        policy.NextDelay(2).Should().Be(TimeSpan.FromMilliseconds(4000));
        policy.NextDelay(3).Should().Be(TimeSpan.FromMilliseconds(8000));
        policy.NextDelay(10).Should().Be(TimeSpan.FromMilliseconds(30000));
    }

    [Fact]
    public void BudgetExhausted_ByAttempts_AndByActiveElapsed() {
        var policy = new ToolTaskRetryPolicy();

        policy.MaxAttempts.Should().Be(3);
        policy.BudgetExhausted(1, TimeSpan.Zero).Should().BeFalse();
        policy.BudgetExhausted(2, TimeSpan.Zero).Should().BeFalse();
        policy.BudgetExhausted(3, TimeSpan.Zero).Should().BeTrue();
        policy.BudgetExhausted(1, TimeSpan.FromMinutes(5)).Should().BeTrue();
    }
}