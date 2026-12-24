namespace Hands.Tests.Shell;

/// <summary>
/// ShellExecutionMiddleware 单元测试 — 覆盖 ADR 0172 的执行权移交边界：
/// 转后台的命令不能被管道 Dispose（Dispose 会杀死仍在运行的进程）
/// </summary>
public sealed class ShellExecutionMiddlewareTests {
    [Fact]
    public async Task BackgroundedContext_IsNotDisposed() {
        var (sut, provider, ctx, registry) = CreateSut(SystemActuatorCommandStatus.Backgrounded);
        var context = new ShellPipelineContext { Command = "dotnet build", Provider = provider.Object };

        await sut.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None);

        ctx.Verify(c => c.DisposeAsync(), Times.Never);
        registry.Verify(r => r.RegisterContextAsync(It.IsAny<ISystemActuatorCommandContext>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        context.ExecutingContext.Should().BeSameAs(ctx.Object);
    }

    [Fact]
    public async Task ForegroundCompletedContext_IsDisposed() {
        var (sut, provider, ctx, _) = CreateSut(SystemActuatorCommandStatus.Completed);
        var context = new ShellPipelineContext { Command = "dotnet build", Provider = provider.Object };

        await sut.InvokeAsync(context, (_, _) => Task.CompletedTask, CancellationToken.None);

        ctx.Verify(c => c.DisposeAsync(), Times.Once);
        context.ExecutingContext.Should().BeSameAs(ctx.Object);
    }

    private static (ShellExecutionMiddleware Sut,
        Mock<ISystemActuator> Provider,
        Mock<ISystemActuatorCommandContext> Context,
        Mock<ISystemActuatorRegistry> Registry) CreateSut(SystemActuatorCommandStatus status) {
        var provider = new Mock<ISystemActuator>();
        provider.SetupGet(p => p.Kind).Returns(SystemActuatorKind.Bash);

        var ctx = new Mock<ISystemActuatorCommandContext>();
        ctx.SetupGet(c => c.TaskId).Returns(TaskId.From("bash-task-1"));
        ctx.SetupGet(c => c.Command).Returns("dotnet build");
        ctx.SetupGet(c => c.Status).Returns(status);
        ctx.SetupGet(c => c.ResultTask).Returns(Task.FromResult(new SystemActuatorExecutionResult {
            Stdout = string.Empty,
            Stderr = string.Empty,
            ExitCode = null,
            BackgroundTaskId = status == SystemActuatorCommandStatus.Backgrounded ? TaskId.From("bash-task-1") : null,
        }));
        ctx.Setup(c => c.DisposeAsync()).Returns(ValueTask.CompletedTask);

        provider.Setup(p => p.StartWithBackgroundSupportAsync(
                It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<string?>(),
                It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ctx.Object);

        var registry = new Mock<ISystemActuatorRegistry>();
        return (new ShellExecutionMiddleware(registry.Object), provider, ctx, registry);
    }
}
