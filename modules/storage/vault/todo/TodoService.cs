namespace Services.Todo;

/// <summary>
/// Todo 服务实现 — 基于 DAG 维护 Todo 项的依赖关系,支持持久化、加载、拓扑排序与就绪项查询。
/// </summary>
public sealed partial class TodoService : ServiceEntity, ITodoService, IDisposable {

    /// <summary>
    /// 构造函数 — 注入时钟、任务运行时、遥测、持久化管道、文件系统与日志等依赖。
    /// </summary>
    public TodoService(IClockService clock, ITaskRuntime? taskRuntime = null, ITelemetryService? telemetryService = null, IPersistencePipeline? persistencePipeline = null, IFileSystem? fs = null, ILogger<TodoService>? logger = null) {
        _clock = clock;
        _taskRuntime = taskRuntime;
        _telemetryService = telemetryService;
        _persistencePipeline = persistencePipeline;
        _fs = fs;
        _logger = logger;
    }
    private readonly ITaskRuntime? _taskRuntime;
    private readonly ITelemetryService? _telemetryService;
    private readonly IClockService _clock;
    private readonly IPersistencePipeline? _persistencePipeline;
    private readonly IFileSystem? _fs;
    private readonly ILogger<TodoService>? _logger;
    private readonly ConcurrentDag<TodoItem> _todoDag = new();
    private int _todosLoaded;
    private static readonly string TodosSubDir = Path.Combine(AppDataConstants.AppDataFolder, "todo");
    private const string TodosFileName = "todos.json";
    private bool _disposed;

    /// <inheritdoc />
    public async Task<TodoServiceResult> WriteTodosAsync(List<TodoItemInput> todos, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(todos);
        await EnsureTodosLoadedAsync(cancellationToken).ConfigureAwait(false);
        var createdCount = 0;
        var updatedCount = 0;
        var deletedCount = 0;

        var pendingTasks = new List<Task>();

        foreach (var todoInput in todos) {
            var todoId = todoInput.Id ?? $"todo_{Guid.NewGuid():N}";
            var todoPriority = ResolveTodoPriority(todoInput.Priority);
            var existingNode = _todoDag.Nodes.TryGetValue(todoId, out var n) ? n : null;
            var existingTodo = existingNode?.Payload;

            if (todoInput.Status.Equals("deleted", StringComparison.OrdinalIgnoreCase)) {
                if (existingTodo == null) continue;

                _todoDag.RemoveNode(DagNodeId.From(todoId));
                deletedCount++;

                if (_taskRuntime != null) {
                    pendingTasks.Add(_taskRuntime.UpdateTaskAsync(TaskId.From(todoId), new RuntimeTaskUpdate { Status = TaskExecutionStatus.Cancelled }, cancellationToken));
                }

                continue;
            }

            var todo = BuildTodoItem(TodoId.From(todoId), todoInput, todoPriority, existingTodo, _clock.GetUtcNow(), _clock.GetUtcNow());

            if (existingTodo == null) {
                if (AddTodoItem(TodoId.From(todoId), todo, todoInput, todoPriority, pendingTasks, cancellationToken)) createdCount++;
                else deletedCount++;
            } else {
                UpdateTodoItem(TodoId.From(todoId), todo, todoInput, todoPriority, pendingTasks, cancellationToken);
                updatedCount++;
            }
        }

        if (pendingTasks.Count > 0) {
            await Task.WhenAll(pendingTasks).ConfigureAwait(false);
        }

        var allTodos = _todoDag.Nodes.Values.Select(n => n.Payload).ToList();
        RecordTodoMetrics("write", createdCount + updatedCount + deletedCount);

        await SaveTodosAsync(cancellationToken).ConfigureAwait(false);

        return new TodoServiceResult(true, createdCount, updatedCount, deletedCount, allTodos);
    }

    /// <summary>新增待办并创建运行期任务；返回 false 表示依赖成环被撤销（计入 deleted）。</summary>
    private bool AddTodoItem(TodoId todoId, TodoItem todo, TodoItemInput todoInput, string todoPriority, List<Task> pendingTasks, CancellationToken cancellationToken) {
        var addResult = _todoDag.AddNode(new DagNode<TodoItem> { Id = todoId.Value, Payload = todo });
        if (addResult.Success && todo.DependsOn is { Count: > 0 } && HasCycleDependency(todoId, todo.DependsOn)) {
            _todoDag.RemoveNode(DagNodeId.From(todoId.Value));
            return false;
        }

        if (_taskRuntime != null) {
            pendingTasks.Add(_taskRuntime.CreateTaskAsync(new RuntimeTaskInput {
                Description = todoInput.Content,
                Priority = MapPriority(todoPriority),
                GoalId = GoalId.From(todoInput.ParentId),
                IsLightweight = true,
                IsDurable = false
            }, cancellationToken));
        }
        return true;
    }

    /// <summary>更新已存在的待办并重建依赖边。</summary>
    private void UpdateTodoItem(TodoId todoId, TodoItem todo, TodoItemInput todoInput, string todoPriority, List<Task> pendingTasks, CancellationToken cancellationToken) {
        _todoDag.RemoveNode(DagNodeId.From(todoId.Value));
        _todoDag.AddNode(new DagNode<TodoItem> { Id = todoId.Value, Payload = todo });
        if (todo.DependsOn is { Count: > 0 }) {
            AddDependencyEdges(todoId, todo.DependsOn);
        }

        if (_taskRuntime != null) {
            pendingTasks.Add(_taskRuntime.UpdateTaskAsync(TaskId.From(todoId.Value), new RuntimeTaskUpdate {
                Description = todoInput.Content,
                Status = MapStatus(todoInput.Status),
                Priority = MapPriority(todoPriority)
            }, cancellationToken));
        }
    }

    /// <inheritdoc />
    public async Task<TodoListResult> ListTodosAsync(string? status = null, string? priority = null, bool includeCompleted = false, CancellationToken cancellationToken = default) {
        await EnsureTodosLoadedAsync(cancellationToken).ConfigureAwait(false);

        var query = _todoDag.Nodes.Values.Select(n => n.Payload).AsEnumerable();

        if (!string.IsNullOrEmpty(status)) {
            query = query.Where(t => t.Status.Equals(status, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(priority)) {
            query = query.Where(t => t.Priority.Equals(priority, StringComparison.OrdinalIgnoreCase));
        }

        if (!includeCompleted) {
            query = query.Where(t => !t.Status.Equals(TodoStatusEnumConstants.Completed, StringComparison.OrdinalIgnoreCase));
        }

        var result = query.OrderBy(t => t.CreatedAt).ToList();
        return new TodoListResult(true, result);
    }

    /// <inheritdoc />
    public async Task<OperationResult<TodoItem?>> UpdateTodoAsync(TodoId todoId, string? content = null, string? status = null, string? priority = null, CancellationToken cancellationToken = default) {
        var todoIdValue = todoId.Value;
        ArgumentException.ThrowIfNullOrWhiteSpace(todoIdValue);
        await EnsureTodosLoadedAsync(cancellationToken).ConfigureAwait(false);
        if (!_todoDag.Nodes.TryGetValue(todoIdValue, out var existingNode)) {
            return OperationResult<TodoItem?>.Fail(L.T(StringKey.VaultTodoNotFound));
        }

        var existingTodo = existingNode.Payload;
        var updatedTodo = existingTodo with {
            Content = content ?? existingTodo.Content,
            Status = status ?? existingTodo.Status,
            Priority = priority ?? existingTodo.Priority,
            UpdatedAt = _clock.GetUtcNow()
        };

        _todoDag.RemoveNode(DagNodeId.From(todoIdValue));
        _todoDag.AddNode(new DagNode<TodoItem> { Id = todoIdValue, Payload = updatedTodo });
        if (updatedTodo.DependsOn is { Count: > 0 }) {
            foreach (var depId in updatedTodo.DependsOn) {
                if (_todoDag.Nodes.ContainsKey(depId)) {
                    _todoDag.AddEdge(new DagEdge { FromId = DagNodeId.From(depId), ToId = DagNodeId.From(todoIdValue), Label = "depends-on" });
                }
            }
        }

        if (_taskRuntime != null) {
            await _taskRuntime.UpdateTaskAsync(TaskId.From(todoIdValue), new RuntimeTaskUpdate {
                Description = content,
                Status = status != null ? MapStatus(status) : null,
                Priority = priority != null ? MapPriority(priority) : null
            }, cancellationToken).ConfigureAwait(false);
        }

        await SaveTodosAsync(cancellationToken).ConfigureAwait(false);

        return OperationResult<TodoItem?>.Ok(updatedTodo);
    }

    /// <inheritdoc />
    public async Task ClearTodosAsync(CancellationToken cancellationToken = default) {
        _todoDag.Clear();
        RecordTodoMetrics("clear", 0);

        await SaveTodosAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TodoItem>> GetTopologicalOrderAsync(CancellationToken cancellationToken = default) {
        await EnsureTodosLoadedAsync(cancellationToken).ConfigureAwait(false);
        var sorted = _todoDag.TopologicalSort().Select(n => n.Payload).ToList();
        return sorted;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TodoItem>> GetReadyTodosAsync(CancellationToken cancellationToken = default) {
        await EnsureTodosLoadedAsync(cancellationToken).ConfigureAwait(false);

        var completedIds = _todoDag.Nodes.Values
            .Where(n => n.Payload.Status.Equals(TodoStatusEnumConstants.Completed, StringComparison.OrdinalIgnoreCase))
            .Select(n => n.Id)
            .ToHashSet(StringComparer.Ordinal);

        var ready = _todoDag.Nodes.Values
            .Where(n => !n.Payload.Status.Equals(TodoStatusEnumConstants.Completed, StringComparison.OrdinalIgnoreCase))
            .Where(n => !n.Payload.Status.Equals(TodoStatusEnumConstants.Cancelled, StringComparison.OrdinalIgnoreCase))
            .Where(n => {
                var deps = n.Payload.DependsOn;
                if (deps is null || deps.Count == 0) return true;
                return deps.All(d => completedIds.Contains(d));
            })
            .Select(n => n.Payload)
            .ToList();

        return ready;
    }

    private async Task SaveTodosAsync(CancellationToken ct) {
        if (_persistencePipeline is null) return;

        var snapshot = _todoDag.Nodes.Values.Select(n => n.Payload).ToList();
        var json = RelaxedJsonSerializer.Serialize(snapshot, TodoJsonContext.Default);
        var request = new PersistRequest {
            Category = "todo",
            Directory = TodosSubDir,
            FileName = TodosFileName,
            Content = json,
        };
        await _persistencePipeline.EnqueueAndWaitAsync(request, ct).ConfigureAwait(false);
    }

    private async Task EnsureTodosLoadedAsync(CancellationToken ct) {
        var fs = _fs;
        if (fs is null || Interlocked.CompareExchange(ref _todosLoaded, 1, 0) != 0) return;

        try {
            var root = GitWorkspaceResolver.FindGitWorkspaceDir(null, fs);
            if (root is null) return;
            var path = Path.Combine(Path.Combine(root, TodosSubDir), TodosFileName);
            if (!fs.FileExists(path)) return;
            var json = await fs.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            var list = RelaxedJsonSerializer.Deserialize<List<TodoItem>>(json, TodoJsonContext.Default);
            if (list is null) return;
            foreach (var todo in list) {
                _todoDag.AddNode(new DagNode<TodoItem> { Id = todo.Id, Payload = todo });
            }
            foreach (var todo in list) {
                if (todo.DependsOn is { Count: > 0 }) {
                    foreach (var depId in todo.DependsOn) {
                        if (_todoDag.Nodes.ContainsKey(depId)) {
                            _todoDag.AddEdge(new DagEdge { FromId = DagNodeId.From(depId), ToId = DagNodeId.From(todo.Id), Label = "depends-on" });
                        }
                    }
                }
            }
        } catch (Exception ex) {
            _logger?.LogError("Todo 加载失败: {Message}", ex.Message);
        }
    }

    internal static TaskExecutionStatus MapStatus(string todoStatus) {
        var status = TodoStatusExtensions.FromValue(todoStatus);
        return status switch {
            TodoStatus.Pending => TaskExecutionStatus.Pending,
            TodoStatus.InProgress => TaskExecutionStatus.Running,
            TodoStatus.Completed => TaskExecutionStatus.Completed,
            TodoStatus.Cancelled => TaskExecutionStatus.Cancelled,
            _ => TaskExecutionStatus.Pending
        };
    }

    internal static RuntimeTaskPriority MapPriority(string todoPriority) {
        var priority = TodoPriorityExtensions.FromValue(todoPriority);
        return priority switch {
            TodoPriority.High => RuntimeTaskPriority.Now,
            TodoPriority.Medium => RuntimeTaskPriority.Next,
            _ => RuntimeTaskPriority.Later
        };
    }

    /// <summary>
    /// 解析待办优先级 — null 时回退到 Medium — 纯计算
    /// </summary>
    internal static string ResolveTodoPriority(string? priority) {
        return priority ?? TodoPriorityEnumConstants.Medium;
    }

    /// <summary>
    /// 从输入构建 TodoItem — 纯计算,集中字段映射与时间戳解析
    /// </summary>
    internal static TodoItem BuildTodoItem(
        TodoId todoId,
        TodoItemInput input,
        string todoPriority,
        TodoItem? existingTodo,
        DateTime createdAt,
        DateTime updatedAt) {
        var effectiveCreatedAt = existingTodo?.CreatedAt ?? createdAt;
        var effectiveUpdatedAt = updatedAt < effectiveCreatedAt ? effectiveCreatedAt : updatedAt;
        return new TodoItem(
            todoId.Value,
            input.Content,
            input.Status,
            todoPriority,
            input.ParentId,
            input.ActiveForm,
            effectiveCreatedAt,
            effectiveUpdatedAt,
            input.DependsOn,
            input.OwnedFiles);
    }

    private void RecordTodoMetrics(string operation, int count) {
        _telemetryService?.RecordCount("todo.operation.count", new Dictionary<string, string> { ["operation"] = operation }, "count", "Todo operation count");
        _telemetryService?.RecordHistogram("todo.operation.items", count, new Dictionary<string, string> { ["operation"] = operation }, "items", "Todo items affected");
    }

    /// <summary>
    /// 检查添加依赖边是否产生环（提取以扁平化嵌套）
    /// </summary>
    private bool HasCycleDependency(TodoId todoId, IReadOnlyList<string> dependsOn) {
        foreach (var depId in dependsOn) {
            if (!_todoDag.Nodes.ContainsKey(depId)) continue;
            var edgeResult = _todoDag.AddEdge(new DagEdge { FromId = DagNodeId.From(depId), ToId = DagNodeId.From(todoId.Value), Label = "depends-on" });
            if (edgeResult.CyclePath.Count > 0) return true;
        }
        return false;
    }

    /// <summary>
    /// 添加依赖边（提取以扁平化嵌套）
    /// </summary>
    private void AddDependencyEdges(TodoId todoId, IReadOnlyList<string> dependsOn) {
        foreach (var depId in dependsOn) {
            if (!_todoDag.Nodes.ContainsKey(depId)) continue;
            _todoDag.AddEdge(new DagEdge { FromId = DagNodeId.From(depId), ToId = DagNodeId.From(todoId.Value), Label = "depends-on" });
        }
    }

    /// <summary>
    /// 释放 Todo DAG 资源。
    /// </summary>
    public override void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _todoDag.Dispose();
        base.Dispose();
    }
}