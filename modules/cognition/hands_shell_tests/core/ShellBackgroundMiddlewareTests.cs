namespace Hands.Tests.Shell;

/// <summary>
/// ShellBackgroundMiddleware 单元测试 — 后台上下文所有权必须移交给注册表，禁止中间件提前释放。
/// </summary>
public sealed class ShellBackgroundMiddlewareTests {
    [Fact]
    public async Task Background_RegistrationSucceeds_DoesNotDisposeContext() {
        var resultTcs = new TaskCompletionSource<SystemActuatorExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cmdContext = CreateCommandContext(TaskId.From("task-1"), resultTcs.Task);
        var registry = CreateRegistry(cmdContext.Object);
        await using var sut = new ShellBackgroundMiddleware(registry.Object);

        await sut.InvokeAsync(CreateContext(cmdContext.Object), (_, _) => Task.CompletedTask, CancellationToken.None);

        cmdContext.Verify(c => c.DisposeAsync(), Times.Never, "后台上下文所有权已移交注册表，提前释放会取消进程等待并杀死后台任务");
        registry.Verify(r => r.RegisterContextAsync(cmdContext.Object, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Background_RegistrationThrows_DisposesContextAndRethrows() {
        var resultTcs = new TaskCompletionSource<SystemActuatorExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cmdContext = CreateCommandContext(TaskId.From("task-2"), resultTcs.Task);
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.RegisterContextAsync(cmdContext.Object, null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("registry failed"));
        await using var sut = new ShellBackgroundMiddleware(registry.Object);

        var act = () => sut.InvokeAsync(CreateContext(cmdContext.Object), (_, _) => Task.CompletedTask, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("registry failed");
        cmdContext.Verify(c => c.DisposeAsync(), Times.Once, "注册失败时必须释放上下文，避免进程/输出收集器泄漏");
    }

    /// <summary>全前台（ADR 0253）：run_in_background=true 被忽略，直接走后续前台执行，不注册后台任务。</summary>
    [Fact]
    public async Task AllForeground_IgnoresBackgroundFlag_RunsNextWithoutRegistry() {
        var envName = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default
            .Flags[nameof(JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlag.AllForeground)].Env;
        using var scope = EnvVarScope.Set(envName, "1");
        var resultTcs = new TaskCompletionSource<SystemActuatorExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cmdContext = CreateCommandContext(TaskId.From("task-3"), resultTcs.Task);
        var registry = new Mock<ISystemActuatorRegistry>();
        await using var sut = new ShellBackgroundMiddleware(registry.Object);
        var nextCalled = false;

        await sut.InvokeAsync(CreateContext(cmdContext.Object), (_, _) => { nextCalled = true; return Task.CompletedTask; }, CancellationToken.None);

        nextCalled.Should().BeTrue("全前台下 run_in_background 被忽略，应继续走前台执行链");
        registry.Verify(r => r.RegisterContextAsync(It.IsAny<ISystemActuatorCommandContext>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static Mock<ISystemActuatorCommandContext> CreateCommandContext(TaskId taskId, Task<SystemActuatorExecutionResult> resultTask) {
        var cmdContext = new Mock<ISystemActuatorCommandContext>();
        cmdContext.SetupGet(c => c.TaskId).Returns(taskId);
        cmdContext.SetupGet(c => c.Command).Returns("echo bg");
        cmdContext.SetupGet(c => c.ResultTask).Returns(resultTask);
        cmdContext.Setup(c => c.Background(It.IsAny<TaskId>())).Returns(true);
        cmdContext.Setup(c => c.DisposeAsync()).Returns(ValueTask.CompletedTask);
        return cmdContext;
    }

    private static Mock<ISystemActuatorRegistry> CreateRegistry(ISystemActuatorCommandContext cmdContext) {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.RegisterContextAsync(cmdContext, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemActuatorBackgroundTaskInfo {
                TaskId = cmdContext.TaskId,
                Command = cmdContext.Command,
                Status = TaskExecutionStatus.Running
            });
        return registry;
    }

    private static ShellPipelineContext CreateContext(ISystemActuatorCommandContext cmdContext) {
        var provider = new Mock<ISystemActuator>();
        provider.SetupGet(p => p.Kind).Returns(SystemActuatorKind.Bash);
        provider.Setup(p => p.StartWithBackgroundSupportAsync(
                "echo bg", null, null, false, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(cmdContext);
        return new ShellPipelineContext {
            Command = "echo bg",
            Provider = provider.Object,
            Background = true
        };
    }
}
