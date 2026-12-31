
namespace Sync.Tests.Scheduling.Tasks;

public sealed class WorkflowTaskExecutorCheckpointTests : IDisposable {
    private readonly Mock<JoinCode.Abstractions.Tools.IToolExecutionGateway> _toolGatewayMock;
    private readonly Mock<IAgentLifecycleManager> _lifecycleManagerMock;
    private readonly InMemoryFileOperationService _fileOperationService;
    private readonly WorkflowStateStore _stateStore;
    private const string PersistDir = "/test/workflow-checkpoint";
    private bool _disposed;

    public WorkflowTaskExecutorCheckpointTests() {
        _toolGatewayMock = new Mock<JoinCode.Abstractions.Tools.IToolExecutionGateway>();
        _lifecycleManagerMock = new Mock<IAgentLifecycleManager>();
        _fileOperationService = new InMemoryFileOperationService();
        _stateStore = new WorkflowStateStore(_fileOperationService, PersistDir);
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _stateStore?.Dispose();
        _fileOperationService.DisposeSafe();
    }

    private WorkflowTaskExecutor CreateExecutor() => new(
        _toolGatewayMock.Object,
        _lifecycleManagerMock.Object,
        NullLogger<WorkflowTaskExecutor>.Instance,
        stateStore: _stateStore);

    private void SetupToolSuccess(string resultText = "ok") {
        _toolGatewayMock
            .Setup(x => x.ExecuteAsync(It.IsAny<ToolName>(), It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult { Content = new List<ToolContent> { new() { Type = ToolContentType.Text, Text = resultText } } });
    }

    private static WorkflowDefinition CreateDagWorkflow(WorkflowId? workflowId = null) {
        return new WorkflowDefinition {
            WorkflowId = workflowId ?? WorkflowId.From("wf-dag"),
            ExecutionMode = WorkflowExecutionMode.Dag,
            Steps = new List<WorkflowStep>
            {
                new() { StepId = StepId.From("step-a"), Name = "A", StepType = WorkflowStepType.ToolCall, ToolName = "tool_a" },
                new() { StepId = StepId.From("step-b"), Name = "B", StepType = WorkflowStepType.ToolCall, ToolName = "tool_b" },
                new() { StepId = StepId.From("step-c"), Name = "C", StepType = WorkflowStepType.ToolCall, ToolName = "tool_c", DependsOn = new List<string> { "step-a", "step-b" } }
            }
        };
    }

    [Fact]
    public async Task ExecuteDagAsync_WithStateStore_ShouldSaveSnapshot() {
        SetupToolSuccess();
        await using var executor = CreateExecutor();

        var result = await executor.ExecuteWorkflowAsync(CreateDagWorkflow()).ConfigureAwait(true);

        result.Status.Should().Be(TaskExecutionStatus.Completed);
        var snapshot = await _stateStore.LoadSnapshotAsync(WorkflowId.From("wf-dag")).ConfigureAwait(true);
        snapshot.Should().NotBeNull("DAG 执行后应保存快照");
    }

    [Fact]
    public async Task ExecuteDagAsync_Snapshot_ShouldContainAllCompletedSteps() {
        SetupToolSuccess();
        await using var executor = CreateExecutor();

        await executor.ExecuteWorkflowAsync(CreateDagWorkflow(WorkflowId.From("wf-steps"))).ConfigureAwait(true);

        var snapshot = await _stateStore.LoadSnapshotAsync(WorkflowId.From("wf-steps")).ConfigureAwait(true);
        snapshot!.StepStates.Should().HaveCount(3);
        snapshot.StepStates["step-a"].Should().Be(StepState.Completed);
        snapshot.StepStates["step-b"].Should().Be(StepState.Completed);
        snapshot.StepStates["step-c"].Should().Be(StepState.Completed);
    }

    [Fact]
    public async Task ExecuteDagAsync_WithoutStateStore_ShouldNotThrow() {
        SetupToolSuccess();
        await using var executor = new WorkflowTaskExecutor(
            _toolGatewayMock.Object,
            _lifecycleManagerMock.Object,
            NullLogger<WorkflowTaskExecutor>.Instance);

        var result = await executor.ExecuteWorkflowAsync(CreateDagWorkflow(WorkflowId.From("wf-no-store"))).ConfigureAwait(true);

        result.Status.Should().Be(TaskExecutionStatus.Completed);
    }

    [Fact]
    public async Task ExecuteDagAsync_StepFailure_ShouldRecordFailedInSnapshot() {
        _toolGatewayMock
            .Setup(x => x.ExecuteAsync(ToolName.Parse("tool_a"), It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult { Content = new List<ToolContent> { new() { Type = ToolContentType.Text, Text = "ok" } } });
        _toolGatewayMock
            .Setup(x => x.ExecuteAsync(ToolName.Parse("tool_fail"), It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ThrowsAsync(new JoinCode.Abstractions.Exceptions.WorkflowException("tool failed", "TOOL_ERROR"));

        await using var executor = CreateExecutor();

        var definition = new WorkflowDefinition {
            WorkflowId = WorkflowId.From("wf-fail"),
            ExecutionMode = WorkflowExecutionMode.Dag,
            Steps = new List<WorkflowStep>
            {
                new() { StepId = StepId.From("step-ok"), Name = "OK", StepType = WorkflowStepType.ToolCall, ToolName = "tool_a" },
                new() { StepId = StepId.From("step-fail"), Name = "Fail", StepType = WorkflowStepType.ToolCall, ToolName = "tool_fail", OnFailure = WorkflowStepOnFailure.Continue }
            }
        };

        await executor.ExecuteWorkflowAsync(definition).ConfigureAwait(true);

        var snapshot = await _stateStore.LoadSnapshotAsync(WorkflowId.From("wf-fail")).ConfigureAwait(true);
        snapshot!.StepStates["step-ok"].Should().Be(StepState.Completed);
        snapshot.StepStates["step-fail"].Should().Be(StepState.Failed);
    }

    [Fact]
    public async Task ExecuteDagAsync_WithExistingSnapshot_ShouldSkipCompletedSteps() {
        SetupToolSuccess();
        await using var executor = CreateExecutor();

        var snapshot = new WorkflowSnapshot {
            WorkflowId = WorkflowId.From("wf-resume"),
            StepStates = new Dictionary<string, StepState> { ["step-a"] = StepState.Completed },
            LastUpdated = DateTimeOffset.UtcNow
        };
        await _stateStore.SaveSnapshotAsync(WorkflowId.From("wf-resume"), snapshot).ConfigureAwait(true);

        var definition = new WorkflowDefinition {
            WorkflowId = WorkflowId.From("wf-resume"),
            ExecutionMode = WorkflowExecutionMode.Dag,
            Steps = new List<WorkflowStep>
            {
                new() { StepId = StepId.From("step-a"), Name = "A", StepType = WorkflowStepType.ToolCall, ToolName = "tool_a" },
                new() { StepId = StepId.From("step-b"), Name = "B", StepType = WorkflowStepType.ToolCall, ToolName = "tool_b", DependsOn = new List<string> { "step-a" } }
            }
        };

        await executor.ExecuteWorkflowAsync(definition).ConfigureAwait(true);

        _toolGatewayMock.Verify(x => x.ExecuteAsync(ToolName.Parse("tool_a"), It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()), Times.Never, "快照中已完成的步骤不应重复执行");
        _toolGatewayMock.Verify(x => x.ExecuteAsync(ToolName.Parse("tool_b"), It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()), Times.Once, "未完成的步骤应执行");
    }

    [Fact]
    public async Task ExecuteDagAsync_WithExistingSnapshot_ShouldProduceCompletedResult() {
        SetupToolSuccess();
        await using var executor = CreateExecutor();

        var snapshot = new WorkflowSnapshot {
            WorkflowId = WorkflowId.From("wf-resume-result"),
            StepStates = new Dictionary<string, StepState> { ["step-a"] = StepState.Completed },
            LastUpdated = DateTimeOffset.UtcNow
        };
        await _stateStore.SaveSnapshotAsync(WorkflowId.From("wf-resume-result"), snapshot).ConfigureAwait(true);

        var definition = new WorkflowDefinition {
            WorkflowId = WorkflowId.From("wf-resume-result"),
            ExecutionMode = WorkflowExecutionMode.Dag,
            Steps = new List<WorkflowStep>
            {
                new() { StepId = StepId.From("step-a"), Name = "A", StepType = WorkflowStepType.ToolCall, ToolName = "tool_a" },
                new() { StepId = StepId.From("step-b"), Name = "B", StepType = WorkflowStepType.ToolCall, ToolName = "tool_b", DependsOn = new List<string> { "step-a" } }
            }
        };

        var result = await executor.ExecuteWorkflowAsync(definition).ConfigureAwait(true);

        result.Status.Should().Be(TaskExecutionStatus.Completed);
    }

    [Fact]
    public async Task ExecuteDagAsync_RestartWithSameStore_ShouldSkipAllCompletedSteps() {
        SetupToolSuccess();

        await using var executor1 = CreateExecutor();
        await executor1.ExecuteWorkflowAsync(CreateDagWorkflow(WorkflowId.From("wf-restart"))).ConfigureAwait(true);

        var snapshotAfterFirstRun = await _stateStore.LoadSnapshotAsync(WorkflowId.From("wf-restart")).ConfigureAwait(true);
        snapshotAfterFirstRun!.StepStates.Should().HaveCount(3, "首次执行后应保存全部 3 步骤快照");

        _toolGatewayMock.Reset();
        SetupToolSuccess();

        await using var executor2 = CreateExecutor();
        var result = await executor2.ExecuteWorkflowAsync(CreateDagWorkflow(WorkflowId.From("wf-restart"))).ConfigureAwait(true);

        _toolGatewayMock.Verify(x => x.ExecuteAsync(It.IsAny<ToolName>(), It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()), Times.Never, "重启后所有步骤应从快照恢复,不重复执行");
        result.Status.Should().Be(TaskExecutionStatus.Completed);
    }

    [Fact]
    public async Task ExecuteDagAsync_SnapshotInconsistent_ShouldDiscardAndExecuteFromScratch() {
        SetupToolSuccess();
        await using var executor = CreateExecutor();

        var snapshot = new WorkflowSnapshot {
            WorkflowId = WorkflowId.From("wf-inconsistent"),
            StepStates = new Dictionary<string, StepState> { ["non-existent-step"] = StepState.Completed },
            LastUpdated = DateTimeOffset.UtcNow
        };
        await _stateStore.SaveSnapshotAsync(WorkflowId.From("wf-inconsistent"), snapshot).ConfigureAwait(true);

        var definition = new WorkflowDefinition {
            WorkflowId = WorkflowId.From("wf-inconsistent"),
            ExecutionMode = WorkflowExecutionMode.Dag,
            Steps = new List<WorkflowStep>
            {
                new() { StepId = StepId.From("step-a"), Name = "A", StepType = WorkflowStepType.ToolCall, ToolName = "tool_a" }
            }
        };

        var result = await executor.ExecuteWorkflowAsync(definition).ConfigureAwait(true);

        result.Status.Should().Be(TaskExecutionStatus.Completed);
        _toolGatewayMock.Verify(x => x.ExecuteAsync(ToolName.Parse("tool_a"), It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()), Times.Once, "快照不一致时应从头执行");
    }

    [Fact]
    public async Task ExecuteSequentialAsync_RestartWithSameStore_ShouldSkipCompletedSteps() {
        SetupToolSuccess();

        var definition = new WorkflowDefinition {
            WorkflowId = WorkflowId.From("wf-seq-restart"),
            ExecutionMode = WorkflowExecutionMode.Sequential,
            Steps = new List<WorkflowStep>
            {
                new() { StepId = StepId.From("step-a"), Name = "A", StepType = WorkflowStepType.ToolCall, ToolName = "tool_a" },
                new() { StepId = StepId.From("step-b"), Name = "B", StepType = WorkflowStepType.ToolCall, ToolName = "tool_b" }
            }
        };

        await using var executor1 = CreateExecutor();
        await executor1.ExecuteWorkflowAsync(definition).ConfigureAwait(true);

        _toolGatewayMock.Reset();
        SetupToolSuccess();

        await using var executor2 = CreateExecutor();
        var result = await executor2.ExecuteWorkflowAsync(definition).ConfigureAwait(true);

        _toolGatewayMock.Verify(x => x.ExecuteAsync(It.IsAny<ToolName>(), It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()), Times.Never, "Sequential 重启后所有步骤应从快照恢复");
        result.Status.Should().Be(TaskExecutionStatus.Completed);
    }

    [Fact]
    public async Task ExecuteParallelAsync_RestartWithSameStore_ShouldSkipCompletedSteps() {
        SetupToolSuccess();

        var definition = new WorkflowDefinition {
            WorkflowId = WorkflowId.From("wf-par-restart"),
            ExecutionMode = WorkflowExecutionMode.Parallel,
            Steps = new List<WorkflowStep>
            {
                new() { StepId = StepId.From("step-a"), Name = "A", StepType = WorkflowStepType.ToolCall, ToolName = "tool_a" },
                new() { StepId = StepId.From("step-b"), Name = "B", StepType = WorkflowStepType.ToolCall, ToolName = "tool_b" }
            }
        };

        await using var executor1 = CreateExecutor();
        await executor1.ExecuteWorkflowAsync(definition).ConfigureAwait(true);

        _toolGatewayMock.Reset();
        SetupToolSuccess();

        await using var executor2 = CreateExecutor();
        var result = await executor2.ExecuteWorkflowAsync(definition).ConfigureAwait(true);

        _toolGatewayMock.Verify(x => x.ExecuteAsync(It.IsAny<ToolName>(), It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()), Times.Never, "Parallel 重启后所有步骤应从快照恢复");
        result.Status.Should().Be(TaskExecutionStatus.Completed);
    }

    [Fact]
    public async Task ExecuteDagAsync_WithProgressSink_ShouldPushStartedAndCompleted() {
        SetupToolSuccess();
        var sink = new RecordingWorkflowProgressSink();
        await using var executor = new WorkflowTaskExecutor(
            _toolGatewayMock.Object,
            _lifecycleManagerMock.Object,
            NullLogger<WorkflowTaskExecutor>.Instance,
            stateStore: _stateStore,
            progressSink: sink);

        await executor.ExecuteWorkflowAsync(CreateDagWorkflow(WorkflowId.From("wf-progress"))).ConfigureAwait(true);

        sink.Events.Should().Contain("Started:step-a", "Started:step-b", "Started:step-c");
        sink.Events.Should().Contain("Completed:step-a", "Completed:step-b", "Completed:step-c");
    }

    [Fact]
    public async Task ExecuteDagAsync_WithProgressSink_ShouldPushFailedOnFailure() {
        _toolGatewayMock
            .Setup(x => x.ExecuteAsync(ToolName.Parse("tool_a"), It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ReturnsAsync(new ToolResult { Content = new List<ToolContent> { new() { Type = ToolContentType.Text, Text = "ok" } } });
        _toolGatewayMock
            .Setup(x => x.ExecuteAsync(ToolName.Parse("tool_fail"), It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(), It.IsAny<CancellationToken>(), It.IsAny<ToolProgressCallback?>()))
            .ThrowsAsync(new JoinCode.Abstractions.Exceptions.WorkflowException("failed", "ERR"));

        var sink = new RecordingWorkflowProgressSink();
        await using var executor = new WorkflowTaskExecutor(
            _toolGatewayMock.Object,
            _lifecycleManagerMock.Object,
            NullLogger<WorkflowTaskExecutor>.Instance,
            stateStore: _stateStore,
            progressSink: sink);

        var definition = new WorkflowDefinition {
            WorkflowId = WorkflowId.From("wf-progress-fail"),
            ExecutionMode = WorkflowExecutionMode.Dag,
            Steps = new List<WorkflowStep>
            {
                new() { StepId = StepId.From("step-fail"), Name = "Fail", StepType = WorkflowStepType.ToolCall, ToolName = "tool_fail", OnFailure = WorkflowStepOnFailure.Continue }
            }
        };

        await executor.ExecuteWorkflowAsync(definition).ConfigureAwait(true);

        sink.Events.Should().Contain("Started:step-fail");
        sink.Events.Should().Contain("Failed:step-fail");
    }

    [Fact]
    public async Task LoadCheckpointAsync_AfterFailedRun_ReturnsSavedSnapshot() {
        SetupToolSuccess();
        await using var executor = CreateExecutor();
        var definition = new WorkflowDefinition {
            WorkflowId = WorkflowId.From("wf-cp-load"),
            Steps = new List<WorkflowStep> {
                new() { StepId = StepId.From("step-a"), Name = "A", StepType = WorkflowStepType.ToolCall, ToolName = "tool_a" }
            }
        };
        await executor.ExecuteWorkflowAsync(definition).ConfigureAwait(true);

        var checkpoint = await executor.LoadCheckpointAsync(WorkflowId.From("wf-cp-load")).ConfigureAwait(true);

        checkpoint.Should().NotBeNull();
        checkpoint!.WorkflowId.Should().Be(WorkflowId.From("wf-cp-load"));
        checkpoint.StepStates.Should().ContainKey("step-a").WhoseValue.Should().Be(StepState.Completed);
    }

    [Fact]
    public async Task LoadCheckpointAsync_WithoutStateStore_ReturnsNull() {
        await using var executor = new WorkflowTaskExecutor(
            _toolGatewayMock.Object,
            _lifecycleManagerMock.Object,
            NullLogger<WorkflowTaskExecutor>.Instance);

        var checkpoint = await executor.LoadCheckpointAsync(WorkflowId.From("wf-no-store")).ConfigureAwait(true);

        checkpoint.Should().BeNull("未配置状态存储时没有断点");
    }

    private sealed class RecordingWorkflowProgressSink : IWorkflowProgressSink {
        public List<string> Events { get; } = new();

        public void OnStepStarted(WorkflowId workflowId, StepId stepId, string stepName) => Events.Add($"Started:{stepId.Value}");
        public void OnStepCompleted(WorkflowId workflowId, StepId stepId, TimeSpan duration) => Events.Add($"Completed:{stepId.Value}");
        public void OnStepFailed(WorkflowId workflowId, StepId stepId, string error, string? errorCode = null) => Events.Add($"Failed:{stepId.Value}");
        public void OnStepSkipped(WorkflowId workflowId, StepId stepId, string reason) => Events.Add($"Skipped:{stepId.Value}");
        public void OnStepRetried(WorkflowId workflowId, StepId stepId, int attempt) => Events.Add($"Retried:{stepId.Value}:{attempt}");
    }
}