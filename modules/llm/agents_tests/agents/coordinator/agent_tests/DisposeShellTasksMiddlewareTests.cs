namespace Core.Tests.Agents.Coordinator;

/// <summary>
/// 后台任务释放中间件（DSG069）：Agent 释放时除 Shell 进程外，还要取消它派发的托管工具任务。
/// </summary>
public sealed class DisposeShellTasksMiddlewareTests {
    [Fact]
    public async Task Invoke_CancelsOwnedToolTasks_AndRecordsCount() {
        var host = new FakeToolTaskHost { CancelResult = 2 };
        await using var middleware = new DisposeShellTasksMiddleware(
            NullLogger<DisposeShellTasksMiddleware>.Instance, actuatorRegistry: null, toolTaskHost: host);
        var ctx = new AgentDisposeContext { AgentId = AgentId.From("agent-42") };
        var nextCalled = false;

        await middleware.InvokeAsync(ctx, (_, _) => {
            nextCalled = true;
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.Equal("agent-42", host.LastCancelledAgent);
        Assert.Equal(2, ctx.CancelledToolTaskCount);
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task Invoke_ToolTaskHostThrows_StillContinuesPipeline() {
        var host = new FakeToolTaskHost { ThrowOnCancel = true };
        await using var middleware = new DisposeShellTasksMiddleware(
            NullLogger<DisposeShellTasksMiddleware>.Instance, actuatorRegistry: null, toolTaskHost: host);
        var ctx = new AgentDisposeContext { AgentId = AgentId.From("agent-42") };
        var nextCalled = false;

        await middleware.InvokeAsync(ctx, (_, _) => {
            nextCalled = true;
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.Equal(0, ctx.CancelledToolTaskCount);
        Assert.True(nextCalled);
    }

    private sealed class FakeToolTaskHost : IToolTaskHost {
        public int CancelResult { get; init; }
        public bool ThrowOnCancel { get; init; }
        public string? LastCancelledAgent { get; private set; }

        public ToolTaskHandle Start(ToolTaskStartOptions options, Func<CancellationToken, Task<ToolResult>> execute) =>
            throw new NotSupportedException();
        public ToolTaskSnapshot? TryGet(TaskId taskId) => null;
        public Task<ToolResult>? TryGetCompletion(TaskId taskId) => null;
        public IReadOnlyList<ToolTaskSnapshot> List(SessionId? sessionId = null, AgentId? agentId = null) => [];
        public bool TryFindRunningByWaitKey(SessionId? sessionId, string matchKey, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ToolTaskSnapshot? task) {
            task = null;
            return false;
        }
        public bool TryCancel(TaskId taskId) => false;
        public ToolTaskHandle? TryRestart(TaskId taskId) => null;
        public int CancelSession(SessionId sessionId) => 0;

        public int CancelByAgent(AgentId agentId) {
            LastCancelledAgent = agentId.Value;
            if (ThrowOnCancel) throw new InvalidOperationException("boom");
            return CancelResult;
        }
    }
}