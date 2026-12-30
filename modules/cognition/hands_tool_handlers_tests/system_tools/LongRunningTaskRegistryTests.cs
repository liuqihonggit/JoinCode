namespace Hands.ToolHandlers.Tests.SystemTools;

/// <summary>
/// TASK320 P1-3：LongRunningTaskRegistry 显式状态机迁移矩阵、Stopped 真产出、NotFound/InvalidState 分离与并发清理。
/// </summary>
public class LongRunningTaskRegistryTests {
    private const string Command = "sleep 1";

    private static Mock<ISystemActuator> Actuator() {
        var actuator = new Mock<ISystemActuator>();
        actuator.SetupGet(a => a.Kind).Returns(SystemActuatorKind.Bash);
        return actuator;
    }

    private static ISystemActuatorRegistry Registry(Mock<ISystemActuator> actuator) {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.Get(It.IsAny<SystemActuatorKind>())).Returns(actuator.Object);
        return registry.Object;
    }

    private static void SetupExecute(Mock<ISystemActuator> actuator, Func<CancellationToken, Task<SystemActuatorExecutionResult>> handler) {
        actuator.Setup(a => a.ExecuteAsync(
                It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns((string _, int? _, string? _, bool _, CancellationToken ct) => handler(ct));
    }

    private static SystemActuatorExecutionResult Success() => new() {
        Stdout = "ok",
        Stderr = string.Empty,
        ExitCode = 0,
    };

    [Fact]
    public async Task StateMachine_TransitionMatrix_OnlyAllowsDeclaredMoves() {
        LongRunningTaskStateMachine.TryTransition(LongRunningTaskState.Running, LongRunningTaskEvent.Succeeded, out var completed).Should().BeTrue();
        completed.Should().Be(LongRunningTaskState.Completed);
        LongRunningTaskStateMachine.TryTransition(LongRunningTaskState.Running, LongRunningTaskEvent.Failed, out var failed).Should().BeTrue();
        failed.Should().Be(LongRunningTaskState.Failed);
        LongRunningTaskStateMachine.TryTransition(LongRunningTaskState.Running, LongRunningTaskEvent.TimedOut, out var timedOut).Should().BeTrue();
        timedOut.Should().Be(LongRunningTaskState.TimedOut);
        LongRunningTaskStateMachine.TryTransition(LongRunningTaskState.Running, LongRunningTaskEvent.Stop, out var stopped).Should().BeTrue();
        stopped.Should().Be(LongRunningTaskState.Stopped);
        LongRunningTaskStateMachine.TryTransition(LongRunningTaskState.TimedOut, LongRunningTaskEvent.ContinueStarted, out var running).Should().BeTrue();
        running.Should().Be(LongRunningTaskState.Running);
        LongRunningTaskStateMachine.TryTransition(LongRunningTaskState.TimedOut, LongRunningTaskEvent.Stop, out stopped).Should().BeTrue();
        stopped.Should().Be(LongRunningTaskState.Stopped);
        LongRunningTaskStateMachine.TryTransition(LongRunningTaskState.TimedOut, LongRunningTaskEvent.RetryLimitReached, out var limit).Should().BeTrue();
        limit.Should().Be(LongRunningTaskState.MaxRetriesExceeded);

        foreach (var terminal in new[] { LongRunningTaskState.Completed, LongRunningTaskState.Failed, LongRunningTaskState.Stopped, LongRunningTaskState.MaxRetriesExceeded }) {
            foreach (var evt in Enum.GetValues<LongRunningTaskEvent>()) {
                LongRunningTaskStateMachine.TryTransition(terminal, evt, out _).Should().BeFalse($"{terminal} 是终态，不能再接受 {evt}");
            }
        }
        foreach (var evt in Enum.GetValues<LongRunningTaskEvent>()) {
            LongRunningTaskStateMachine.TryTransition(LongRunningTaskState.NotFound, evt, out _).Should().BeFalse("NotFound 只是结果状态，不进入迁移表");
            LongRunningTaskStateMachine.TryTransition(LongRunningTaskState.InvalidState, evt, out _).Should().BeFalse("InvalidState 只是操作结果状态，不进入迁移表");
        }
    }

    [Fact]
    public async Task Start_Success_CompletesAndRemovesTask() {
        var actuator = Actuator();
        SetupExecute(actuator, _ => Task.FromResult(Success()));
        var registry = new LongRunningTaskRegistry(Registry(actuator), logger: null, maxRetries: 2);

        var result = await registry.StartTaskAsync(Command, "Bash", null, Duration.FromMinutes(1));

        result.State.Should().Be(LongRunningTaskState.Completed);
        result.Stdout.Should().Be("ok");
        registry.GetTask(result.TaskId).Should().BeNull();
    }

    [Fact]
    public async Task Timeout_ThenContinue_Succeeds_WithRetryCountOne() {
        var actuator = Actuator();
        var calls = 0;
        SetupExecute(actuator, _ => {
            calls++;
            return calls == 1
                ? Task.FromException<SystemActuatorExecutionResult>(new TimeoutException())
                : Task.FromResult(Success());
        });
        var registry = new LongRunningTaskRegistry(Registry(actuator), logger: null, maxRetries: 2);

        var timedOut = await registry.StartTaskAsync(Command, "Bash", null, Duration.FromMinutes(1));
        timedOut.State.Should().Be(LongRunningTaskState.TimedOut);
        registry.GetTask(timedOut.TaskId).Should().NotBeNull("超时任务保留在注册表中等待 continue/stop");

        var continued = await registry.ContinueTaskAsync(timedOut.TaskId, Duration.FromMinutes(2));

        continued.State.Should().Be(LongRunningTaskState.Completed);
        continued.RetryCount.Should().Be(1);
        registry.GetTask(timedOut.TaskId).Should().BeNull();
    }

    [Fact]
    public async Task Continue_OnlyAllowedFromTimedOut_RunningTaskReturnsInvalidState() {
        var actuator = Actuator();
        var gate = new TaskCompletionSource<SystemActuatorExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SetupExecute(actuator, _ => {
            started.TrySetResult();
            return gate.Task;
        });
        var registry = new LongRunningTaskRegistry(Registry(actuator), logger: null, maxRetries: 2);

        var startTask = registry.StartTaskAsync(Command, "Bash", null, Duration.FromMinutes(1));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var taskId = "task-1";

        var rejected = await registry.ContinueTaskAsync(TaskId.From(taskId), Duration.FromMinutes(1));

        rejected.State.Should().Be(LongRunningTaskState.InvalidState);
        rejected.Stderr.Should().Contain("仅超时任务可以继续");
        registry.GetTask(TaskId.From(taskId)).Should().NotBeNull("被拒绝的续期不得移除运行中任务");

        gate.SetResult(Success());
        (await startTask).State.Should().Be(LongRunningTaskState.Completed);
    }

    [Fact]
    public async Task Continue_AtRetryLimit_TransitionsToMaxRetriesExceededAndRemoves() {
        var actuator = Actuator();
        SetupExecute(actuator, _ => Task.FromException<SystemActuatorExecutionResult>(new TimeoutException()));
        var registry = new LongRunningTaskRegistry(Registry(actuator), logger: null, maxRetries: 1);

        var timedOut = await registry.StartTaskAsync(Command, "Bash", null, Duration.FromMinutes(1));
        var firstContinue = await registry.ContinueTaskAsync(timedOut.TaskId, Duration.FromMinutes(1));
        firstContinue.State.Should().Be(LongRunningTaskState.TimedOut);
        firstContinue.RetryCount.Should().Be(1);

        var exceeded = await registry.ContinueTaskAsync(timedOut.TaskId, Duration.FromMinutes(1));

        exceeded.State.Should().Be(LongRunningTaskState.MaxRetriesExceeded);
        exceeded.RetryCount.Should().Be(1);
        registry.GetTask(timedOut.TaskId).Should().BeNull();
    }

    [Fact]
    public async Task StopTaskWithResult_ProducesStopped_AndSecondStopReturnsNotFound() {
        var actuator = Actuator();
        SetupExecute(actuator, _ => Task.FromException<SystemActuatorExecutionResult>(new TimeoutException()));
        var registry = new LongRunningTaskRegistry(Registry(actuator), logger: null, maxRetries: 2);
        var timedOut = await registry.StartTaskAsync(Command, "Bash", null, Duration.FromMinutes(1));

        var stopped = registry.StopTaskWithResult(timedOut.TaskId);

        stopped.State.Should().Be(LongRunningTaskState.Stopped);
        registry.StopTask(timedOut.TaskId).Should().BeFalse();
        registry.StopTaskWithResult(timedOut.TaskId).State.Should().Be(LongRunningTaskState.NotFound);
    }

    [Fact]
    public async Task Stop_DuringExecution_ReturnsStoppedAndTaskDoesNotBecomeCompletedOrZombie() {
        var actuator = Actuator();
        var gate = new TaskCompletionSource<SystemActuatorExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SetupExecute(actuator, _ => {
            started.TrySetResult();
            return gate.Task;
        });
        var registry = new LongRunningTaskRegistry(Registry(actuator), logger: null, maxRetries: 2);

        var startTask = registry.StartTaskAsync(Command, "Bash", null, Duration.FromMinutes(1));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stopped = registry.StopTaskWithResult(TaskId.From("task-1"));
        stopped.State.Should().Be(LongRunningTaskState.Stopped);

        gate.SetResult(Success());
        var final = await startTask;
        final.State.Should().Be(LongRunningTaskState.Stopped, "Stop 后并发完成的结果必须保持 Stopped");
        registry.GetTask(TaskId.From("task-1")).Should().BeNull();
    }

    [Fact]
    public async Task Cancellation_CleansUpRegistryAndRethrows() {
        var actuator = Actuator();
        SetupExecute(actuator, _ => Task.FromException<SystemActuatorExecutionResult>(new OperationCanceledException()));
        var registry = new LongRunningTaskRegistry(Registry(actuator), logger: null, maxRetries: 2);

        await FluentActions.Awaiting(() => registry.StartTaskAsync(Command, "Bash", null, Duration.FromMinutes(1)))
            .Should().ThrowAsync<OperationCanceledException>();

        registry.GetTask(TaskId.From("task-1")).Should().BeNull("取消异常不得留下僵尸任务");
    }
}