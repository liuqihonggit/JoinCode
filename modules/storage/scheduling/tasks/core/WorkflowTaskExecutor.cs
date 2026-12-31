namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流任务执行器 — 支持顺序、并行、DAG 三种执行模式,提供断点续跑、失败重试与进度上报能力。
/// 通过 Actor 化的 ConcurrentDictionary 管理活跃工作流,AsyncLock 保护取消操作。
/// </summary>
public sealed partial class WorkflowTaskExecutor : ServiceEntity, IWorkflowTaskExecutor {
    private readonly IToolExecutionGateway _toolExecutionGateway;
    private readonly IAgentLifecycleManager _agentLifecycleManager;
    private readonly ILogger<WorkflowTaskExecutor>? _logger;
    private readonly ISubAgentContextAccessor _subAgentContextAccessor;
    private readonly IClockService _clock;
    private readonly ITelemetryService? _telemetryService;
    private readonly IWorkflowStateStore? _stateStore;
    private readonly IWorkflowProgressSink? _progressSink;
    private readonly ConcurrentDictionary<WorkflowId, WorkflowRunState> _activeWorkflows = new();

    /// <summary>
    /// 构造工作流任务执行器。
    /// </summary>
    /// <param name="toolExecutionGateway">工具执行网关,ToolCall 步骤通过它调用工具。</param>
    /// <param name="agentLifecycleManager">Agent 生命周期管理器,AgentTask 步骤通过它 spawn/执行 Agent。</param>
    /// <param name="logger">日志记录器,可选。</param>
    /// <param name="telemetryService">遥测服务,可选,用于记录执行指标。</param>
    /// <param name="subAgentContextAccessor">子 Agent 上下文访问器,可选,默认使用 SubAgentContextAccessor。</param>
    /// <param name="clock">时钟服务,可选,默认使用系统时钟,用于测试时间控制。</param>
    /// <param name="stateStore">工作流状态存储,可选,提供断点续跑能力。</param>
    /// <param name="progressSink">进度上报接收器,可选,用于通知步骤启动/完成/失败/跳过/重试事件。</param>
    public WorkflowTaskExecutor(
        IToolExecutionGateway toolExecutionGateway,
        IAgentLifecycleManager agentLifecycleManager,
        ILogger<WorkflowTaskExecutor>? logger = null,
        ITelemetryService? telemetryService = null,
        ISubAgentContextAccessor? subAgentContextAccessor = null,
        IClockService? clock = null,
        IWorkflowStateStore? stateStore = null,
        IWorkflowProgressSink? progressSink = null) {
        _toolExecutionGateway = toolExecutionGateway;
        _agentLifecycleManager = agentLifecycleManager;
        _logger = logger;
        _telemetryService = telemetryService;
        _subAgentContextAccessor = subAgentContextAccessor ?? new SubAgentContextAccessor();
        _clock = clock ?? SystemClockService.Instance;
        _stateStore = stateStore;
        _progressSink = progressSink;
    }

    /// <inheritdoc/>
    public async Task<WorkflowResult> ExecuteWorkflowAsync(WorkflowDefinition definition, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(definition);

        var startTime = _clock.GetUtcNow();
        var runState = new WorkflowRunState(definition);
        await RestoreFromSnapshotAsync(runState, ct).ConfigureAwait(false);

        try {
            _activeWorkflows[definition.WorkflowId] = runState;
            var result = definition.ExecutionMode switch {
                WorkflowExecutionMode.Sequential => await ExecuteSequentialAsync(runState, ct).ConfigureAwait(false),
                WorkflowExecutionMode.Parallel => await ExecuteParallelAsync(runState, ct).ConfigureAwait(false),
                WorkflowExecutionMode.Dag => await ExecuteDagAsync(runState, ct).ConfigureAwait(false),
                _ => throw new ArgumentOutOfRangeException(nameof(definition.ExecutionMode))
            };

            var duration = _clock.GetUtcNow() - startTime;
            _telemetryService?.RecordCount("workflow.execution.count", new Dictionary<string, string> { ["mode"] = definition.ExecutionMode.ToString(), ["success"] = result.Status == TaskExecutionStatus.Completed ? true.ToString() : false.ToString() }, "count", "Workflow execution count");
            return new WorkflowResult {
                WorkflowId = result.WorkflowId,
                Status = result.Status,
                StepResults = result.StepResults,
                ErrorMessage = result.ErrorMessage,
                Duration = duration
            };
        } finally {
            _activeWorkflows.TryRemove(definition.WorkflowId, out _);
        }
    }

    /// <inheritdoc/>
    public Task<WorkflowStatus> GetWorkflowStatusAsync(WorkflowId workflowId, CancellationToken ct = default) {
        if (_activeWorkflows.TryGetValue(workflowId, out var runState)) {
            return Task.FromResult(runState.ToStatus());
        }

        return Task.FromResult<WorkflowStatus>(new WorkflowStatus {
            WorkflowId = workflowId,
            State = TaskExecutionStatus.Failed,
            CompletedSteps = 0,
            TotalSteps = 0
        });
    }

    /// <inheritdoc/>
    public Task CancelWorkflowAsync(WorkflowId workflowId, CancellationToken ct = default) {
        if (_activeWorkflows.TryGetValue(workflowId, out var runState)) {
            runState.State = TaskExecutionStatus.Cancelled;
            runState.Cts.Cancel();
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<WorkflowSnapshot?> LoadCheckpointAsync(WorkflowId workflowId, CancellationToken ct = default) {
        return _stateStore is null
            ? Task.FromResult<WorkflowSnapshot?>(null)
            : _stateStore.LoadSnapshotAsync(workflowId, ct);
    }

    private async Task<WorkflowResult> ExecuteSequentialAsync(WorkflowRunState runState, CancellationToken ct) {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, runState.Cts.Token);

        foreach (var step in runState.Definition.Steps) {
            linkedCts.Token.ThrowIfCancellationRequested();

            if (runState.StepStatuses.TryGetValue(step.StepId.Value, out var existingStatus) && existingStatus.State is StepState.Completed or StepState.Skipped) {
                continue;
            }

            var stepResult = await ExecuteStepWithFailureHandlingAsync(step, runState, linkedCts.Token).ConfigureAwait(false);
            runState.StepStatuses[step.StepId.Value] = stepResult;
            _logger?.LogDebug("Workflow checkpoint: step {StepId} -> {State}, completed {Completed}/{Total}",
                step.StepId, stepResult.State, runState.StepStatuses.Count, runState.Definition.Steps.Count);

            if (stepResult.State == StepState.Failed) {
                var action = step.OnFailure;
                if (action is WorkflowStepOnFailure.Stop or WorkflowStepOnFailure.Retry) {
                    await SaveSnapshotIfAvailableAsync(runState, linkedCts.Token).ConfigureAwait(false);
                    _logger?.LogWarning("Workflow stopped at step {StepId} due to failure. Completed: {Completed}/{Total}",
                        step.StepId, runState.StepStatuses.Count, runState.Definition.Steps.Count);
                    return BuildResult(runState, TaskExecutionStatus.Failed, stepResult.Error);
                }
                if (action == WorkflowStepOnFailure.Skip) {
                    runState.StepStatuses[step.StepId.Value] = new StepStatus { StepId = stepResult.StepId, State = StepState.Skipped, Error = stepResult.Error, ErrorCode = stepResult.ErrorCode, ErrorDetail = stepResult.ErrorDetail, Result = stepResult.Result, Duration = stepResult.Duration };
                }
            }

            await SaveSnapshotIfAvailableAsync(runState, linkedCts.Token).ConfigureAwait(false);
        }

        return BuildResult(runState, TaskExecutionStatus.Completed);
    }

    private async Task<WorkflowResult> ExecuteParallelAsync(WorkflowRunState runState, CancellationToken ct) {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, runState.Cts.Token);

        var pendingSteps = runState.Definition.Steps
            .Where(step => !runState.StepStatuses.TryGetValue(step.StepId.Value, out var st) || st.State is not (StepState.Completed or StepState.Skipped))
            .ToList();

        if (pendingSteps.Count == 0) {
            await SaveSnapshotIfAvailableAsync(runState, linkedCts.Token).ConfigureAwait(false);
            return BuildResult(runState, TaskExecutionStatus.Completed);
        }

        var tasks = pendingSteps.Select(step => ExecuteStepWithFailureHandlingAsync(step, runState, linkedCts.Token)).ToArray();

        try {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        } catch (OperationCanceledException) when (linkedCts.Token.IsCancellationRequested) {
            return BuildResult(runState, TaskExecutionStatus.Cancelled);
        }

        await SaveSnapshotIfAvailableAsync(runState, linkedCts.Token).ConfigureAwait(false);

        var hasFailure = runState.StepStatuses.Values.Any(s => s.State == StepState.Failed);
        return BuildResult(runState, hasFailure ? TaskExecutionStatus.Failed : TaskExecutionStatus.Completed);
    }

    private async Task<WorkflowResult> ExecuteDagAsync(WorkflowRunState runState, CancellationToken ct) {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, runState.Cts.Token);

        var dag = BuildWorkflowDag(runState);
        if (dag.HasCycle()) {
            return BuildResult(runState, TaskExecutionStatus.Failed, "Circular dependency detected");
        }

        var levels = dag.TopologicalSortByLevels();
        var completed = new HashSet<string>(StringComparer.Ordinal);

        foreach (var kvp in runState.StepStatuses) {
            if (kvp.Value.State is StepState.Completed or StepState.Skipped) {
                completed.Add(kvp.Key);
            }
        }

        foreach (var level in levels) {
            linkedCts.Token.ThrowIfCancellationRequested();

            var ready = level
                .Where(n => !completed.Contains(n.Payload.StepId.Value))
                .Where(n => n.Payload.DependsOn is null || n.Payload.DependsOn.All(d => completed.Contains(d)))
                .Select(n => n.Payload)
                .ToList();

            if (ready.Count == 0) {
                var failedDeps = level
                    .Where(n => n.Payload.DependsOn is not null && n.Payload.DependsOn.Any(d => runState.StepStatuses.TryGetValue(d, out var st) && st.State == StepState.Failed))
                    .Select(n => n.Payload)
                    .ToList();

                foreach (var fd in failedDeps) {
                    runState.StepStatuses[fd.StepId.Value] = new StepStatus { StepId = fd.StepId, State = StepState.Skipped, Error = "Dependency failed" };
                    completed.Add(fd.StepId.Value);
                    _progressSink?.OnStepSkipped(runState.Definition.WorkflowId, fd.StepId, "Dependency failed");
                }

                await SaveSnapshotIfAvailableAsync(runState, linkedCts.Token).ConfigureAwait(false);
                continue;
            }

            var tasks = ready.Select(step => ExecuteStepWithFailureHandlingAsync(step, runState, linkedCts.Token)).ToArray();

            try {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            } catch (OperationCanceledException) when (linkedCts.Token.IsCancellationRequested) {
                return BuildResult(runState, TaskExecutionStatus.Cancelled);
            }

            foreach (var step in ready) {
                completed.Add(step.StepId.Value);
            }

            await SaveSnapshotIfAvailableAsync(runState, linkedCts.Token).ConfigureAwait(false);
        }

        var hasFailure = runState.StepStatuses.Values.Any(s => s.State == StepState.Failed);
        return BuildResult(runState, hasFailure ? TaskExecutionStatus.Failed : TaskExecutionStatus.Completed);
    }

    private async Task SaveSnapshotIfAvailableAsync(WorkflowRunState runState, CancellationToken ct) {
        if (_stateStore is null) return;
        var snapshot = runState.ToSnapshot(_clock.GetUtcNow());
        await _stateStore.SaveSnapshotAsync(runState.Definition.WorkflowId, snapshot, ct).ConfigureAwait(false);
    }

    private async Task RestoreFromSnapshotAsync(WorkflowRunState runState, CancellationToken ct) {
        if (_stateStore is null) return;

        var snapshot = await _stateStore.LoadSnapshotAsync(runState.Definition.WorkflowId, ct).ConfigureAwait(false);
        if (snapshot is null) return;

        var validStepIds = runState.Definition.Steps.Select(s => s.StepId.Value).ToHashSet(StringComparer.Ordinal);
        if (!snapshot.StepStates.Keys.All(k => validStepIds.Contains(k))) {
            _logger?.LogWarning("快照与 definition 不一致，丢弃快照从头执行: {WorkflowId}", runState.Definition.WorkflowId);
            return;
        }

        foreach (var kvp in snapshot.StepStates) {
            runState.StepStatuses[kvp.Key] = new StepStatus { StepId = StepId.From(kvp.Key), State = kvp.Value };
        }

        var restoredCount = snapshot.StepStates.Count(kvp => kvp.Value is StepState.Completed or StepState.Skipped);
        _logger?.LogInformation("从快照恢复 workflow: {WorkflowId}, 已完成步骤: {RestoredCount}", runState.Definition.WorkflowId, restoredCount);
    }

    private static Dag<WorkflowStep> BuildWorkflowDag(WorkflowRunState runState) {
        var dag = new Dag<WorkflowStep>();

        foreach (var step in runState.Definition.Steps) {
            dag.AddNode(new DagNode<WorkflowStep> { Id = step.StepId.Value, Payload = step });
        }

        foreach (var step in runState.Definition.Steps) {
            if (step.DependsOn is null) continue;
            foreach (var depId in step.DependsOn) {
                dag.AddEdge(new DagEdge { FromId = DagNodeId.From(depId), ToId = DagNodeId.From(step.StepId.Value), Label = "DEPENDS_ON" });
            }
        }

        return dag;
    }

    private async Task<StepStatus> ExecuteStepWithFailureHandlingAsync(WorkflowStep step, WorkflowRunState runState, CancellationToken ct) {
        _progressSink?.OnStepStarted(runState.Definition.WorkflowId, step.StepId, step.Name);
        var stepStart = _clock.GetUtcNow();

        try {
            var result = await ExecuteStepAsync(step, runState, ct).ConfigureAwait(false);

            if (result.State == StepState.Failed && step.OnFailure == WorkflowStepOnFailure.Retry) {
                var maxRetries = step.MaxRetries ?? 3;
                for (var i = 0; i < maxRetries; i++) {
                    ct.ThrowIfCancellationRequested();
                    _progressSink?.OnStepRetried(runState.Definition.WorkflowId, step.StepId, i + 1);
                    await Task.Delay(TimeSpan.FromMilliseconds(FeatureFlagCatalog.GetLong("WorkflowTaskExecutor.BackoffBaseMs") * (i + 1)), ct).ConfigureAwait(false);
                    result = await ExecuteStepAsync(step, runState, ct).ConfigureAwait(false);
                    if (result.State != StepState.Failed) break;
                }
            }

            runState.StepStatuses[step.StepId.Value] = result;

            if (result.State == StepState.Completed) {
                _progressSink?.OnStepCompleted(runState.Definition.WorkflowId, step.StepId, _clock.GetUtcNow() - stepStart);
            } else if (result.State == StepState.Failed) {
                _progressSink?.OnStepFailed(runState.Definition.WorkflowId, step.StepId, result.Error ?? "Unknown", result.ErrorCode);
            }

            return result;
        } catch (OperationCanceledException) { throw; } catch (Exception ex) {
            var failedStatus = new StepStatus {
                StepId = step.StepId,
                State = StepState.Failed,
                Result = JsonElementHelper.FromString(string.Empty),
                Error = ex.Message,
                ErrorCode = ex is WorkflowException wfEx ? wfEx.ErrorCode : null,
                ErrorDetail = ex.ToString(),
                Duration = TimeSpan.Zero
            };
            runState.StepStatuses[step.StepId.Value] = failedStatus;
            _progressSink?.OnStepFailed(runState.Definition.WorkflowId, step.StepId, ex.Message, ex is WorkflowException wfEx2 ? wfEx2.ErrorCode : null);
            return failedStatus;
        }
    }

    private async Task<StepStatus> ExecuteStepAsync(WorkflowStep step, WorkflowRunState runState, CancellationToken ct) {
        var stepStart = _clock.GetUtcNow();

        try {
            var stepResult = step.StepType switch {
                WorkflowStepType.ToolCall => JsonElementHelper.FromString(await ExecuteToolCallStepAsync(step, ct).ConfigureAwait(false)),
                WorkflowStepType.AgentTask => JsonElementHelper.FromString(await ExecuteAgentTaskStepAsync(step, ct).ConfigureAwait(false)),
                WorkflowStepType.SubWorkflow => JsonElementHelper.FromString(await ExecuteSubWorkflowStepAsync(step, runState, ct).ConfigureAwait(false)),
                WorkflowStepType.Conditional => JsonElementHelper.FromString(EvaluateConditionalStep(step, runState)),
                _ => throw new ArgumentOutOfRangeException(nameof(step.StepType))
            };

            return new StepStatus {
                StepId = step.StepId,
                State = StepState.Completed,
                Result = stepResult,
                Duration = _clock.GetUtcNow() - stepStart
            };
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            return new StepStatus {
                StepId = step.StepId,
                State = StepState.Failed,
                Result = JsonElementHelper.FromString(string.Empty),
                Error = ex.Message,
                ErrorCode = ex is WorkflowException wfEx ? wfEx.ErrorCode : null,
                ErrorDetail = ex.ToString(),
                Duration = _clock.GetUtcNow() - stepStart
            };
        }
    }

    private async Task<string> ExecuteToolCallStepAsync(WorkflowStep step, CancellationToken ct) {
        if (string.IsNullOrEmpty(step.ToolName)) {
            throw new InvalidOperationException($"Step {step.StepId}: ToolName is required for ToolCall step type");
        }

        // 工具名来自工作流步骤配置：配置值按可信但可能非法处理；非法名走现有失败路径（封装为 Failed 步骤），不把未处理异常抛到执行器外。
        if (!ToolName.TryParse(step.ToolName, out var toolName)) {
            throw new InvalidOperationException($"Step {step.StepId}: invalid ToolName: {step.ToolName}");
        }

        var args = step.Parameters ?? new Dictionary<string, JsonElement>();
        var result = await _toolExecutionGateway.ExecuteAsync(toolName, args, ct).ConfigureAwait(false);
        return string.Join("\n", result.Content.Select(c => c.Text ?? string.Empty));
    }

    private async Task<string> ExecuteAgentTaskStepAsync(WorkflowStep step, CancellationToken ct) {
        var description = step.Description ?? step.Name;
        var options = new SubAgentOptions {
            AdditionalInstructions = step.Variant.HasValue ? $"Agent type: {step.Variant.Value.ToValue()}" : (step.Role != default ? $"Agent role: {step.Role.ToValue()}" : null),
            ContentReplacementState = _subAgentContextAccessor.Current?.ContentReplacementState?.Clone(),
            SessionId = _subAgentContextAccessor.Current?.SessionId ?? global::JoinCode.Abstractions.Ids.SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId),
        };

        var agent = await _agentLifecycleManager.SpawnSubAgentAsync(description, options, ct).ConfigureAwait(false);
        var result = await _agentLifecycleManager.ExecuteAsync(agent, ct).ConfigureAwait(false);
        await _agentLifecycleManager.DisposeAgentAsync(AgentId.From(agent.ObjectId.UniqueId), ct).ConfigureAwait(false);

        return result.Output ?? string.Empty;
    }

    private async Task<string> ExecuteSubWorkflowStepAsync(WorkflowStep step, WorkflowRunState parentState, CancellationToken ct) {
        var subDefinition = new WorkflowDefinition {
            WorkflowId = WorkflowId.From($"{parentState.Definition.WorkflowId}:{step.StepId}"),
            Steps = step.Parameters?.GetValueOrDefault("steps") is JsonElement stepsEl && stepsEl.ValueKind == JsonValueKind.Array
                ? RelaxedJsonSerializer.Deserialize(stepsEl, SchedulingTasksJsonContext.Default.ListWorkflowStep) ?? []
                : [],
            ExecutionMode = step.Parameters?.GetValueOrDefault("executionMode") is JsonElement modeEl && modeEl.ValueKind == JsonValueKind.String
                ? WorkflowExecutionModeExtensions.FromValue(modeEl.GetString()) ?? WorkflowExecutionMode.Sequential : WorkflowExecutionMode.Sequential,
            Variables = (step.Parameters?
                .Where(kvp => kvp.Value.ValueKind == JsonValueKind.String)
                .ToDictionary(kvp => kvp.Key, kvp => kvp.Value.GetString() ?? string.Empty)) ?? []
        };

        var subResult = await ExecuteWorkflowAsync(subDefinition, ct).ConfigureAwait(false);
        return subResult.Status == TaskExecutionStatus.Completed ? "Sub-workflow completed" : $"Sub-workflow {subResult.Status}: {subResult.ErrorMessage}";
    }

    private static string EvaluateConditionalStep(WorkflowStep step, WorkflowRunState runState) {
        if (step.Parameters is null) return "No condition specified";

        var conditionMet = step.Parameters.TryGetValue("condition", out var conditionEl) && conditionEl.ValueKind == JsonValueKind.True;
        var branchKey = conditionMet ? "onTrue" : "onFalse";

        if (step.Parameters.TryGetValue(branchKey, out var branchEl) && branchEl.ValueKind == JsonValueKind.String) {
            return branchEl.GetString() ?? string.Empty;
        }

        return conditionMet.ToString().ToLowerInvariant();
    }

    private static WorkflowResult BuildResult(WorkflowRunState runState, TaskExecutionStatus state, string? error = null) {
        var stepResults = runState.StepStatuses
            .ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Result);

        return new WorkflowResult {
            WorkflowId = runState.Definition.WorkflowId,
            Status = state,
            StepResults = stepResults,
            ErrorMessage = error
        };
    }

    /// <summary>释放资源时回调，取消所有活跃工作流，释放状态锁。</summary>
    public override void Dispose() {
        foreach (var kvp in _activeWorkflows) {
            kvp.Value.Cts.CancelAndDisposeSafe(_logger);
        }
        _activeWorkflows.Clear();
        base.Dispose();
    }

}
