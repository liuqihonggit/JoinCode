
namespace Core.Scheduling;

/// <summary>
/// 基于文件系统的任务服务实现
/// 参考 TS 原版 的任务管理设计，支持跨进程/多智能体协作
/// </summary>
public sealed partial class FileBasedTaskService : ServiceEntity, ITaskService, IDisposable {
    private readonly TaskDirectoryOptions _options;
    private readonly HighWaterMarkManager _highWaterMarkManager;
    private readonly ITaskFileWriter _taskFileWriter;
    private readonly ITaskFileReader _taskFileReader;
    private readonly ILogger<FileBasedTaskService>? _logger;
    private readonly IFileOperationService _fileOperationService;
    private TaskCompletionSource? _initSignal;
    private bool _initialized;
    private int _disposed;

    /// <summary>
    /// 基于文件系统的任务服务构造函数
    /// </summary>
    /// <param name="fileOps">聚合的文件操作依赖</param>
    /// <param name="options">任务目录配置选项</param>
    /// <param name="logger">日志记录器</param>
    public FileBasedTaskService(
        TaskFileOperations fileOps,
        TaskDirectoryOptions? options = null,
        ILogger<FileBasedTaskService>? logger = null) {
        _options = options ?? new TaskDirectoryOptions();
        _fileOperationService = fileOps.FileOperationService ?? throw new ArgumentNullException(nameof(fileOps), "FileOperationService cannot be null");
        _taskFileWriter = fileOps.TaskFileWriter ?? throw new ArgumentNullException(nameof(fileOps), "TaskFileWriter cannot be null");
        _taskFileReader = fileOps.TaskFileReader ?? throw new ArgumentNullException(nameof(fileOps), "TaskFileReader cannot be null");
        _logger = logger;
        _highWaterMarkManager = new HighWaterMarkManager(fileOps.LeaseFactory, _options.GetHighWaterMarkKey());

    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken = default) {
        if (_initialized) return;

        var signal = Volatile.Read(ref _initSignal);
        if (signal is null) {
            var mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            signal = Interlocked.CompareExchange(ref _initSignal, mine, null) ?? mine;
            if (ReferenceEquals(signal, mine)) {
                RunInitialize(mine);
            }
        }

        await signal.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private void RunInitialize(TaskCompletionSource completion) {
        try {
            if (!_fileOperationService.DirectoryExists(_options.TaskDirectoryPath.Value)) {
                _fileOperationService.CreateDirectory(_options.TaskDirectoryPath.Value);
                _logger?.LogInformation(L.T(StringKey.CreateTaskDirLog), _options.TaskDirectoryPath.Value);
            }

            _initialized = true;
            completion.TrySetResult();
        } catch (Exception ex) {
            completion.TrySetException(ex);
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult<TaskItem?>> CreateTaskAsync(
        string title,
        string? description,
        string? assignee,
        DateTime? dueDate,
        string priority,
        List<string>? tags,
        CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);

        try {
            // 生成新任务ID - HighWaterMarkManager 内部已处理锁
            var newId = await _highWaterMarkManager.IncrementAndGetAsync(cancellationToken).ConfigureAwait(false);
            var taskId = TaskId.From($"task-{newId:D4}");

            var task = new TaskItem {
                Id = taskId.Value,
                Title = title,
                Description = description,
                Status = TaskState.Pending.ToStateString(),
                Priority = TodoPriorityExtensions.FromValue(priority) ?? TodoPriority.Medium,
                Assignee = assignee,
                DueDate = dueDate,
                Tags = tags ?? new List<string>()
            };

            var metadata = FileTaskMetadata.FromTaskItem(task);
            var filePath = _options.GetTaskFilePath(taskId).Value;

            await _taskFileWriter.WriteAtomicAsync(filePath, metadata, cancellationToken).ConfigureAwait(false);

            _logger?.LogInformation(L.T(StringKey.CreateTaskLog), taskId.Value, title);

            return OperationResult<TaskItem?>.Ok(task);
        } catch (Exception ex) {
            _logger?.LogError(ex, L.T(StringKey.CreateTaskFailedLog));
            return OperationResult<TaskItem?>.Fail(ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<TaskListResult> ListTasksAsync(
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
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);

        try {
            var allTasks = await _taskFileReader.ReadAllAsync(_options.TaskDirectoryPath.Value, cancellationToken).ConfigureAwait(false);

            var filtered = allTasks
                .Select(t => t.ToTaskItem())
                .AsEnumerable();

            if (!string.IsNullOrEmpty(status)) {
                filtered = filtered.Where(t => t.Status.Equals(status, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrEmpty(assignee)) {
                filtered = filtered.Where(t => t.Assignee?.Equals(assignee, StringComparison.OrdinalIgnoreCase) == true);
            }

            if (!string.IsNullOrEmpty(priority)) {
                var priorityEnum = TodoPriorityExtensions.FromValue(priority);
                if (priorityEnum.HasValue) {
                    filtered = filtered.Where(t => t.Priority == priorityEnum.Value);
                }
            }

            var totalCount = filtered.Count();
            var tasks = filtered
                .OrderByDescending(t => t.CreatedAt)
                .Skip(offset)
                .Take(limit)
                .ToList();

            return new TaskListResult(true, tasks, totalCount);
        } catch (Exception ex) {
            _logger?.LogError(ex, L.T(StringKey.ListTaskFailedLog));
            return new TaskListResult(false, new List<TaskItem>(), 0, ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<TaskItem?> GetTaskAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);

        var filePath = _options.GetTaskFilePath(taskId).Value;
        var metadata = await _taskFileReader.ReadAsync(filePath, cancellationToken).ConfigureAwait(false);

        return metadata?.ToTaskItem();
    }

    /// <inheritdoc />
    public async Task<OperationResult<TaskItem?>> UpdateTaskAsync(
        UpdateTaskRequest request,
        CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);

        var filePath = _options.GetTaskFilePath(request.TaskId).Value;

        // 先检查任务是否存在
        var existing = await _taskFileReader.ReadAsync(filePath, cancellationToken).ConfigureAwait(false);
        if (existing == null) {
            return OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotExist, request.TaskId));
        }

        try {
            // 读取最新内容
            var readResult = await _fileOperationService.ReadFileAsync(filePath, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!readResult.Success) {
                return OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotExist, request.TaskId));
            }

            var latest = FileTaskMetadata.FromJson(readResult.Content);
            if (latest == null) {
                return OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotExist, request.TaskId));
            }

            var updated = latest with {
                Title = request.Title ?? latest.Title,
                Description = request.Description ?? latest.Description,
                Status = request.Status ?? latest.Status,
                Assignee = request.Assignee ?? latest.Assignee,
                DueDate = request.DueDate ?? latest.DueDate,
                Priority = request.Priority ?? latest.Priority,
                Tags = request.Tags ?? latest.Tags
            };

            await _fileOperationService.WriteFileAsync(filePath, updated.ToJson(), cancellationToken).ConfigureAwait(false);

            _logger?.LogInformation(L.T(StringKey.UpdateTaskLog), request.TaskId);

            return OperationResult<TaskItem?>.Ok(updated.ToTaskItem());
        } catch (Exception ex) {
            _logger?.LogError(ex, L.T(StringKey.UpdateTaskFailedLog), request.TaskId);
            return OperationResult<TaskItem?>.Fail(ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult<TaskItem?>> StopTaskAsync(
        TaskId taskId,
        string? reason,
        CancellationToken cancellationToken = default) {
        return await UpdateTaskAsync(new UpdateTaskRequest { TaskId = taskId, Status = TaskState.Stopped.ToStateString() }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TaskDependency>> GetTaskDependenciesAsync(
        TaskId taskId,
        CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);

        var filePath = _options.GetTaskFilePath(taskId).Value;
        var metadata = await _taskFileReader.ReadAsync(filePath, cancellationToken).ConfigureAwait(false);

        if (metadata == null) {
            return new List<TaskDependency>();
        }

        var dependencies = metadata.Dependencies
            .Select(depId => new TaskDependency {
                TaskId = taskId,
                DependsOnTaskId = TaskId.From(depId),
                DependencyType = TaskDependencyType.Blocks
            })
            .ToList();

        return dependencies;
    }

    /// <inheritdoc />
    public async Task<OperationResult<TaskItem?>> SetTaskDependencyAsync(
        TaskId taskId,
        TaskId dependsOnTaskId,
        TaskDependencyType dependencyType = TaskDependencyType.Blocks,
        CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);

        var filePath = _options.GetTaskFilePath(taskId).Value;

        var existing = await _taskFileReader.ReadAsync(filePath, cancellationToken).ConfigureAwait(false);
        if (existing == null) {
            return OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotExist, taskId));
        }

        try {
            var readResult = await _fileOperationService.ReadFileAsync(filePath, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!readResult.Success) {
                return OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotExist, taskId));
            }

            var latest = FileTaskMetadata.FromJson(readResult.Content);
            if (latest == null) {
                return OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotExist, taskId));
            }

            var updated = latest with {
                Dependencies = dependencyType == TaskDependencyType.Blocks
                    ? latest.Dependencies.Concat(new[] { dependsOnTaskId.Value }).ToList()
                    : latest.Dependencies,
                BlockedBy = dependencyType == TaskDependencyType.Blocks
                    ? latest.BlockedBy.Concat(new[] { dependsOnTaskId.Value }).ToList()
                    : latest.BlockedBy
            };

            await _fileOperationService.WriteFileAsync(filePath, updated.ToJson(), cancellationToken).ConfigureAwait(false);

            return OperationResult<TaskItem?>.Ok(updated.ToTaskItem());
        } catch (Exception ex) {
            _logger?.LogError(ex, L.T(StringKey.SetTaskDepFailedLog), taskId);
            return OperationResult<TaskItem?>.Fail(ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult<TaskItem?>> RemoveTaskDependencyAsync(
        TaskId taskId,
        TaskId dependsOnTaskId,
        CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);

        var filePath = _options.GetTaskFilePath(taskId).Value;

        var existing = await _taskFileReader.ReadAsync(filePath, cancellationToken).ConfigureAwait(false);
        if (existing == null) {
            return OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotExist, taskId));
        }

        try {
            var readResult = await _fileOperationService.ReadFileAsync(filePath, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!readResult.Success) {
                return OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotExist, taskId));
            }

            var latest = FileTaskMetadata.FromJson(readResult.Content);
            if (latest == null) {
                return OperationResult<TaskItem?>.Fail(L.T(StringKey.TaskNotExist, taskId));
            }

            var updated = latest with {
                Dependencies = latest.Dependencies.Where(d => d != dependsOnTaskId.Value).ToList(),
                BlockedBy = latest.BlockedBy.Where(d => d != dependsOnTaskId.Value).ToList()
            };

            await _fileOperationService.WriteFileAsync(filePath, updated.ToJson(), cancellationToken).ConfigureAwait(false);

            return OperationResult<TaskItem?>.Ok(updated.ToTaskItem());
        } catch (Exception ex) {
            _logger?.LogError(ex, L.T(StringKey.RemoveTaskDepFailedLog), taskId);
            return OperationResult<TaskItem?>.Fail(ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task<bool> CanExecuteTaskAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        var task = await GetTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
        if (task == null) {
            return false;
        }

        var dependencies = await GetTaskDependenciesAsync(taskId, cancellationToken).ConfigureAwait(false);

        foreach (var dep in dependencies.Where(d => d.DependencyType == TaskDependencyType.Blocks)) {
            var depTask = await GetTaskAsync(dep.DependsOnTaskId, cancellationToken).ConfigureAwait(false);
            if (depTask == null || depTask.Status != TaskState.Completed.ToStateString()) {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public async Task<bool> StopTaskAsync(
        TaskId taskId,
        bool force,
        CancellationToken cancellationToken = default) {
        var result = await UpdateTaskAsync(new UpdateTaskRequest { TaskId = taskId, Status = TaskState.Stopped.ToStateString() }, cancellationToken).ConfigureAwait(false);
        return result.Success;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RunningTaskInfo>> GetRunningTasksAsync(CancellationToken cancellationToken = default) {
        var result = await ListTasksAsync(TaskState.Running.ToStateString(), null, null, 100, 0, cancellationToken).ConfigureAwait(false);

        return result.Tasks.Select(t => new RunningTaskInfo {
            Id = t.Id,
            Description = t.Title,
            Status = t.Status,
            StartedAt = t.CreatedAt
        }).ToList();
    }

    /// <inheritdoc />
    public async Task<RunningTaskInfo?> GetRunningTaskByIdAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        var task = await GetTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
        if (task is not null && task.Status == TaskExecutionStatusEnumConstants.Running) {
            return new RunningTaskInfo {
                Id = task.Id,
                Description = task.Title,
                Status = task.Status,
                StartedAt = task.CreatedAt
            };
        }
        return null;
    }

    /// <summary>
    /// 重置任务列表（保留高水位标记）
    /// </summary>
    public async Task ResetTaskListAsync(CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);

        // 找到最高ID
        var allTasks = await _taskFileReader.ReadAllAsync(_options.TaskDirectoryPath.Value, cancellationToken).ConfigureAwait(false);
        var maxId = allTasks
            .Select(t => ParseTaskId(TaskId.From(t.Id)))
            .DefaultIfEmpty(0)
            .Max();

        // 增量更新高水位标记 — 避免全量持久化
        await _highWaterMarkManager.UpdateAsync(maxId, cancellationToken).ConfigureAwait(false);

        // 删除所有任务文件
        var taskFiles = _fileOperationService.GetFiles(
            _options.TaskDirectoryPath.Value,
            $"{TaskDirectoryOptions.TaskFilePrefix}*{TaskDirectoryOptions.TaskFileExtension}",
            SearchOption.TopDirectoryOnly);

        var deleteTasks = taskFiles.Select(async file => {
            try {
                await _fileOperationService.DeleteFileAsync(file, cancellationToken).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger?.LogWarning(ex, L.T(StringKey.DeleteTaskFileFailedLog), file);
            }
        });
        await Task.WhenAll(deleteTasks).ConfigureAwait(false);

        _logger?.LogInformation(L.T(StringKey.TaskListResetLog), maxId);
    }

    /// <summary>
    /// 删除任务
    /// </summary>
    public async Task<bool> DeleteTaskAsync(TaskId taskId, CancellationToken cancellationToken = default) {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);

        var filePath = _options.GetTaskFilePath(taskId).Value;

        if (!_fileOperationService.FileExists(filePath)) {
            return false;
        }

        try {
            await _fileOperationService.DeleteFileAsync(filePath, cancellationToken).ConfigureAwait(false);
            return true;
        } catch {
            return false;
        }
    }

    /// <summary>
    /// 从任务ID解析整数值
    /// </summary>
    private static int ParseTaskId(TaskId taskId) {
        // 移除 "task-" 前缀 - 使用 Span 避免 Substring 分配
        var raw = taskId.Value;
        if (raw.StartsWith("task-", StringComparison.OrdinalIgnoreCase)) {
            return int.TryParse(raw.AsSpan(5), out var parsedValue) ? parsedValue : 0;
        }

        if (int.TryParse(raw, out var value)) {
            return value;
        }
        return 0;
    }

    /// <summary>释放资源时回调，释放初始化锁与高水位标记管理器。</summary>
    public override void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _highWaterMarkManager.Dispose();
        base.Dispose();
    }
}