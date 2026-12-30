
namespace Core.Scheduling;

/// <summary>
/// 任务条目 — 合并 TaskItem 与 TaskStateMachine 的复合容器，按 taskId 统一索引
/// </summary>
public sealed class TaskEntry {
    /// <summary>任务项数据</summary>
    public TaskItem Item { get; set; }

    /// <summary>任务状态机（可为 null，表示尚未初始化状态机）</summary>
    public TaskStateMachine? StateMachine { get; set; }

    /// <summary>初始化任务条目</summary>
    /// <param name="item">任务项</param>
    public TaskEntry(TaskItem item) => Item = item;

    /// <summary>返回带有新任务项的副本（保持状态机引用，用于并发原子替换）</summary>
    /// <param name="newItem">新任务项</param>
    /// <returns>包含新任务项和当前状态机的新条目</returns>
    public TaskEntry WithItem(TaskItem newItem) => new(newItem) { StateMachine = StateMachine };
}

/// <summary>
/// 内存任务服务实现（仅用于测试和简单场景）
/// 生产环境应使用 FileBasedTaskService（支持跨进程/多智能体协作）
/// </summary>
public sealed partial class TaskService : ServiceEntity, ITaskService, IDisposable {

    /// <summary>
    /// 初始化内存任务服务实例
    /// </summary>
    /// <param name="telemetryService">遥测服务,用于记录任务操作指标</param>
    public TaskService(ITelemetryService? telemetryService = null) {
        _telemetryService = telemetryService;
    }
    private readonly ConcurrentDictionary<TaskId, TaskEntry> _tasks = new();
    private readonly ConcurrentDag<string> _dag = new();
    private readonly ITelemetryService? _telemetryService;
    private int _taskCounter;
    private bool _disposed;

    /// <inheritdoc/>
    public Task<OperationResult<TaskItem?>> CreateTaskAsync(
        string title,
        string? description,
        string? assignee,
        DateTime? dueDate,
        string priority,
        List<string>? tags,
        CancellationToken cancellationToken = default) {
        var taskId = $"task-{Interlocked.Increment(ref _taskCounter):D4}";
        var task = new TaskItem {
            Id = taskId,
            Title = title,
            Description = description,
            Status = TaskExecutionStatusEnumConstants.Pending,
            Priority = TodoPriorityExtensions.FromValue(priority) ?? TodoPriority.Medium,
            Assignee = assignee,
            DueDate = dueDate,
            Tags = tags ?? new List<string>()
        };

        _tasks[TaskId.From(taskId)] = new TaskEntry(task);
        RecordTaskMetrics("created", task.Priority);
        return Task.FromResult(OperationResult<TaskItem?>.Ok(task));
    }

    /// <inheritdoc/>
    public Task<TaskListResult> ListTasksAsync(
        string? status,
        string? assignee,
        string? priority,
        int limit,
        int offset,
        CancellationToken cancellationToken = default) {
        if (offset < 0) {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "offset must be non-negative");
        }
        if (limit < 0) {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "limit must be non-negative");
        }
        var query = _tasks.Values.Select(e => e.Item).AsEnumerable();

        if (!string.IsNullOrEmpty(status)) {
            query = query.Where(t => t.Status.Equals(status, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(assignee)) {
            query = query.Where(t => t.Assignee?.Equals(assignee, StringComparison.OrdinalIgnoreCase) == true);
        }

        if (!string.IsNullOrEmpty(priority)) {
            var priorityEnum = TodoPriorityExtensions.FromValue(priority);
            if (priorityEnum.HasValue) {
                query = query.Where(t => t.Priority == priorityEnum.Value);
            }
        }

        var totalCount = query.Count();
        var tasks = query
            .OrderByDescending(t => t.CreatedAt)
            .Skip(offset)
            .Take(limit)
            .ToList();

        return Task.FromResult(new TaskListResult(true, tasks, totalCount));
    }

    /// <inheritdoc/>
    public Task<OperationResult<TaskItem?>> UpdateTaskAsync(
        UpdateTaskRequest request,
        CancellationToken cancellationToken = default) {
        if (!_tasks.TryGetValue(request.TaskId, out var entry)) {
            return Task.FromResult(OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotFound, request.TaskId)));
        }

        var task = entry.Item;
        var updatedTask = task with {
            Title = request.Title ?? task.Title,
            Description = request.Description ?? task.Description,
            Status = request.Status ?? task.Status,
            Assignee = request.Assignee ?? task.Assignee,
            DueDate = request.DueDate ?? task.DueDate,
            Priority = request.Priority != null ? (TodoPriorityExtensions.FromValue(request.Priority) ?? task.Priority) : task.Priority,
            Tags = request.Tags ?? task.Tags
        };

        _tasks[request.TaskId] = entry.WithItem(updatedTask);
        RecordTaskMetrics("updated", updatedTask.Priority);
        return Task.FromResult(OperationResult<TaskItem?>.Ok(updatedTask));
    }

    /// <inheritdoc/>
    public Task<OperationResult<TaskItem?>> StopTaskAsync(
        TaskId taskId,
        string? reason,
        CancellationToken cancellationToken = default) {
        if (!_tasks.TryGetValue(taskId, out var entry)) {
            return Task.FromResult(OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotFound, taskId)));
        }

        var task = entry.Item;
        var updatedTask = task with {
            Status = TaskExecutionStatusEnumConstants.Stopped
        };

        _tasks[taskId] = entry.WithItem(updatedTask);
        RecordTaskMetrics("stopped", updatedTask.Priority);
        return Task.FromResult(OperationResult<TaskItem?>.Ok(updatedTask));
    }

    /// <inheritdoc/>
    public Task<TaskItem?> GetTaskAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        _tasks.TryGetValue(taskId, out var entry);
        return Task.FromResult(entry?.Item);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<TaskDependency>> GetTaskDependenciesAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        var dependencies = _dag.Edges.Values
            .Where(e => e.ToId.Value == taskId.Value)
            .Select(e => new TaskDependency {
                TaskId = taskId,
                DependsOnTaskId = TaskId.From(e.FromId.Value),
                DependencyType = ParseDependencyType(e.Label)
            })
            .ToList();
        return Task.FromResult<IReadOnlyList<TaskDependency>>(dependencies);
    }

    /// <inheritdoc/>
    public async Task<OperationResult<TaskItem?>> SetTaskDependencyAsync(
        TaskId taskId,
        TaskId dependsOnTaskId,
        TaskDependencyType dependencyType = TaskDependencyType.Blocks,
        CancellationToken cancellationToken = default) {
        if (!_tasks.ContainsKey(taskId)) {
            return OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotFound, taskId));
        }

        if (!_tasks.ContainsKey(dependsOnTaskId)) {
            return OperationResult<TaskItem?>.Fail(L.T(StringKey.DepTaskNotExist, dependsOnTaskId));
        }

        if (await _dag.WouldCreateCycleAsync(DagNodeId.From(dependsOnTaskId.Value), DagNodeId.From(taskId.Value), cancellationToken).ConfigureAwait(false)) {
            return OperationResult<TaskItem?>.Fail(L.T(StringKey.CircularDependencyRejected));
        }

        if (!_dag.Nodes.ContainsKey(taskId.Value))
            await _dag.AddNodeAsync(new DagNode<string> { Id = taskId.Value, Payload = taskId.Value }, cancellationToken).ConfigureAwait(false);
        if (!_dag.Nodes.ContainsKey(dependsOnTaskId.Value))
            await _dag.AddNodeAsync(new DagNode<string> { Id = dependsOnTaskId.Value, Payload = dependsOnTaskId.Value }, cancellationToken).ConfigureAwait(false);

        if (_dag.TryGetEdge(DagNodeId.From(dependsOnTaskId.Value), DagNodeId.From(taskId.Value), out var existingEdge)) {
            return OperationResult<TaskItem?>.Fail(L.T(StringKey.DependencyAlreadyExists));
        }

        var edgeResult = await _dag.AddEdgeAsync(
            new DagEdge { FromId = DagNodeId.From(dependsOnTaskId.Value), ToId = DagNodeId.From(taskId.Value), Label = dependencyType.ToValue() },
            cancellationToken).ConfigureAwait(false);
        if (!edgeResult.Success) {
            return OperationResult<TaskItem?>.Fail(edgeResult.ErrorMessage ?? "Failed to add dependency");
        }

        if (_tasks.TryGetValue(taskId, out var depEntry) && depEntry.StateMachine is { } stateMachine) {
            stateMachine.TryTransitionTo(TaskState.WaitingForDependency);
            UpdateTaskStatusFromStateMachine(taskId, stateMachine);
        }

        _tasks.TryGetValue(taskId, out var resultEntry);
        return OperationResult<TaskItem?>.Ok(resultEntry?.Item);
    }

    /// <inheritdoc/>
    public async Task<OperationResult<TaskItem?>> RemoveTaskDependencyAsync(
        TaskId taskId,
        TaskId dependsOnTaskId,
        CancellationToken cancellationToken = default) {
        if (!_dag.TryGetEdge(DagNodeId.From(dependsOnTaskId.Value), DagNodeId.From(taskId.Value), out var edgeToRemove)) {
            return OperationResult<TaskItem?>.Fail(L.T(StringKey.DepNotExist, dependsOnTaskId.Value));
        }

        var result = await _dag.RemoveEdgeAsync(DagEdgeId.From(edgeToRemove.Id), cancellationToken).ConfigureAwait(false);
        if (!result.Success) {
            return OperationResult<TaskItem?>.Fail(result.ErrorMessage ?? "Failed to remove dependency");
        }

        CheckAndUpdateTaskState(taskId);

        _tasks.TryGetValue(taskId, out var entry);
        return OperationResult<TaskItem?>.Ok(entry?.Item);
    }

    /// <inheritdoc/>
    public Task<bool> CanExecuteTaskAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        if (!_tasks.TryGetValue(taskId, out var entry)) {
            return Task.FromResult(false);
        }

        var task = entry.Item;
        if (task.Status != TaskExecutionStatusEnumConstants.Pending && task.Status != TaskExecutionStatusEnumConstants.WaitingForDependency) {
            return Task.FromResult(false);
        }

        var blockingDeps = _dag.Edges.Values
            .Where(e => e.ToId.Value == taskId.Value && e.Label == TaskDependencyType.Blocks.ToValue());

        foreach (var dep in blockingDeps) {
            if (_tasks.TryGetValue(TaskId.From(dep.FromId.Value), out var depEntry)) {
                if (depEntry.Item.Status != TaskExecutionStatusEnumConstants.Completed) {
                    return Task.FromResult(false);
                }
            }
        }

        return Task.FromResult(true);
    }

    private void CheckAndUpdateTaskState(TaskId taskId) {
        if (!_tasks.TryGetValue(taskId, out var entry) || entry.StateMachine is not { } stateMachine) {
            return;
        }

        var hasBlockingDependencies = _dag.Edges.Values
            .Where(e => e.ToId.Value == taskId.Value && e.Label == TaskDependencyType.Blocks.ToValue())
            .Any(e => _tasks.TryGetValue(TaskId.From(e.FromId.Value), out var depEntry) && depEntry.Item.Status != TaskExecutionStatusEnumConstants.Completed);

        if (!hasBlockingDependencies && stateMachine.CurrentState == TaskState.WaitingForDependency) {
            stateMachine.TryTransitionTo(TaskState.Pending);
            UpdateTaskStatusFromStateMachine(taskId, stateMachine);
        }
    }

    private void UpdateTaskStatusFromStateMachine(TaskId taskId, TaskStateMachine stateMachine) {
        var status = TaskExecutionStatusExtensions.ToValue((JoinCode.Abstractions.State.TaskExecutionStatus)stateMachine.CurrentState) ?? TaskExecutionStatusEnumConstants.Pending;

        if (_tasks.TryGetValue(taskId, out var entry)) {
            _tasks[taskId] = entry.WithItem(entry.Item with { Status = status });
        }
    }

    /// <inheritdoc/>
    public Task<bool> StopTaskAsync(TaskId taskId, bool force, CancellationToken cancellationToken = default) {
        if (!_tasks.TryGetValue(taskId, out var entry)) {
            return Task.FromResult(false);
        }

        var task = entry.Item;
        if (task.Status != TaskExecutionStatusEnumConstants.Running && task.Status != TaskExecutionStatusEnumConstants.Pending && task.Status != TaskExecutionStatusEnumConstants.WaitingForDependency) {
            return Task.FromResult(false);
        }

        var updatedTask = task with {
            Status = TaskExecutionStatusEnumConstants.Stopped
        };

        _tasks[taskId] = entry.WithItem(updatedTask);

        if (entry.StateMachine is { } stateMachine) {
            stateMachine.TryTransitionTo(TaskState.Stopped);
        }

        return Task.FromResult(true);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<RunningTaskInfo>> GetRunningTasksAsync(CancellationToken cancellationToken = default) {
        var runningTasks = _tasks.Values
            .Select(e => e.Item)
            .Where(t => t.Status == TaskExecutionStatusEnumConstants.Running)
            .Select(t => new RunningTaskInfo {
                Id = t.Id,
                Description = t.Title,
                Status = t.Status,
                StartedAt = t.CreatedAt
            })
            .ToList();

        return Task.FromResult<IReadOnlyList<RunningTaskInfo>>(runningTasks);
    }

    /// <inheritdoc/>
    public Task<RunningTaskInfo?> GetRunningTaskByIdAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        if (_tasks.TryGetValue(taskId, out var entry) && entry.Item.Status == TaskExecutionStatusEnumConstants.Running) {
            return Task.FromResult<RunningTaskInfo?>(new RunningTaskInfo {
                Id = entry.Item.Id,
                Description = entry.Item.Title,
                Status = entry.Item.Status,
                StartedAt = entry.Item.CreatedAt
            });
        }
        return Task.FromResult<RunningTaskInfo?>(null);
    }

    private void RecordTaskMetrics(string operation, TodoPriority? priority = null) {
        var tags = new Dictionary<string, string> { ["operation"] = operation };
        if (priority != null) tags["priority"] = priority.Value.ToValue();
        _telemetryService?.RecordCount("task.operation.count", tags, "count", "Task operation count");
    }

    private static TaskDependencyType ParseDependencyType(string label) {
        return TaskDependencyTypeExtensions.FromValue(label) ?? TaskDependencyType.Blocks;
    }

    /// <summary>释放资源时回调，释放内部 DAG 和任务字典。</summary>
    public override void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _tasks.Clear();
        _dag.Dispose();
        base.Dispose();
    }
}