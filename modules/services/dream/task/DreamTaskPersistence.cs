
namespace JoinCode.Dream.Persistence;

/// <summary>
/// 做梦任务持久化接口
/// </summary>
public interface IDreamTaskPersistence {
    /// <summary>
    /// 保存任务状态
    /// </summary>
    Task SaveAsync(DreamTaskState task, CancellationToken ct = default);

    /// <summary>
    /// 加载任务状态
    /// </summary>
    Task<DreamTaskState?> LoadAsync(string taskId, CancellationToken ct = default);

    /// <summary>
    /// 加载所有任务
    /// </summary>
    Task<IReadOnlyList<DreamTaskState>> LoadAllAsync(CancellationToken ct = default);

    /// <summary>
    /// 删除任务
    /// </summary>
    Task DeleteAsync(string taskId, CancellationToken ct = default);

    /// <summary>
    /// 清理已完成的任务（保留最近N个）
    /// </summary>
    Task CleanupCompletedAsync(int keepCount, CancellationToken ct = default);

    /// <summary>设置会话隔离标识 — 路径变为 {storageDir}/{sessionId}/</summary>
    void SetSessionId(string sessionId);
}

/// <summary>
/// JSON文件持久化实现
/// </summary>
[Register(typeof(IDreamTaskPersistence), ServiceLifetime.Singleton)]
public sealed partial class JsonFileDreamTaskPersistence : IDreamTaskPersistence, IAsyncDisposable {
    private string _storageDir;
    private readonly string _baseStorageDir;
    private readonly ILogger<JsonFileDreamTaskPersistence>? _logger;
    private readonly IFileOperationService _fileOperationService;
    private bool _disposed;

    /// <summary>
    /// 构造 JSON 文件持久化实现
    /// </summary>
    /// <param name="config">Dream 自动配置</param>
    /// <param name="fileOperationService">文件操作服务</param>
    /// <param name="logger">日志记录器（可选）</param>
    public JsonFileDreamTaskPersistence(
        AutoDreamConfig config,
        IFileOperationService fileOperationService,

        ILogger<JsonFileDreamTaskPersistence>? logger = null) {
        var storageDir = Path.Combine(
            config?.AutoMemoryPath ?? AppDataConstants.Paths.JccDirectory,
            "tasks");
        _baseStorageDir = storageDir ?? throw new ArgumentNullException(nameof(storageDir));
        _storageDir = _baseStorageDir;
        _fileOperationService = fileOperationService ?? throw new ArgumentNullException(nameof(fileOperationService));
        _logger = logger;
    }

    /// <inheritdoc />
    public void SetSessionId(string sessionId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        _storageDir = Path.Combine(_baseStorageDir, sessionId);
    }

    /// <inheritdoc />
    public async Task SaveAsync(DreamTaskState task, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(task);
        var filePath = GetFilePath(task.Id);
        var dto = DreamTaskDto.FromState(task);

        // TASK159 — 这里**不能**再自己取文件租约（NamedMutexMailboxLock.AcquireAsync）：
        // IFileOperationService.WriteFileAsync 内部已经对同一文件加锁（→ AtomicFile.WriteAsync）。
        // 同进程的租约是排他的，外层持着再让内层抢同一个 key = 自己等自己，直到 30s 超时或取消
        // （TASK160 起内层会立即抛「重入」，但结论不变：外层不该再加锁）。
        // 症状是「整合的 LLM 已经回了、写进度文件却卡住」——真机表现为整个整合永远跑不完，
        // 单元测试用 mock 掉 IFileOperationService 时看不见这一层。
        var json = JsonSerializer.Serialize(dto, DreamJsonContext.Default.DreamTaskDto);
        var result = await _fileOperationService.WriteFileAsync(filePath, json, ct).ConfigureAwait(false);
        if (!result.Success) {
            _logger?.LogError("[DreamTaskPersistence] 保存任务 {TaskId} 失败: {Error}", task.Id, result.ErrorMessage);
        }

        _logger?.LogDebug("[DreamTaskPersistence] 保存任务 {TaskId}", task.Id);
    }

    /// <inheritdoc />
    public async Task<DreamTaskState?> LoadAsync(string taskId, CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        var filePath = GetFilePath(taskId);

        try {
            // 不在这里另加锁：写入方是「临时文件 + MoveFile(overwrite)」原子替换，
            // 读侧用 FileShare.ReadWrite 直接读快照即可；外层锁只增加自锁面（TASK160）。
            var result = await _fileOperationService.ReadFileAsync(filePath, cancellationToken: ct).ConfigureAwait(false);
            if (!result.Success) {
                return null;
            }

            var dto = RelaxedJsonSerializer.Deserialize(result.Content, DreamJsonContext.Default.DreamTaskDto);
            return dto?.ToState();
        } catch (Exception ex) {
            _logger?.LogError(ex, "[DreamTaskPersistence] 加载任务 {TaskId} 失败", taskId);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DreamTaskState>> LoadAllAsync(CancellationToken ct = default) {
        var tasks = new List<DreamTaskState>();

        try {
            if (!_fileOperationService.DirectoryExists(_storageDir)) {
                return tasks;
            }

            var files = _fileOperationService.GetFiles(_storageDir, "*.json", SearchOption.TopDirectoryOnly);

            foreach (var file in files) {
                try {
                    var taskId = Path.GetFileNameWithoutExtension(file);
                    var task = await LoadAsync(taskId, ct).ConfigureAwait(false);
                    if (task != null) {
                        tasks.Add(task);
                    }
                } catch (Exception ex) {
                    _logger?.LogError(ex, "[DreamTaskPersistence] 加载任务文件失败: {File}", file);
                }
            }
        } catch (Exception ex) {
            _logger?.LogError(ex, "[DreamTaskPersistence] 加载所有任务失败");
        }

        return tasks.OrderByDescending(t => t.StartTime).ToList();
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string taskId, CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        var filePath = GetFilePath(taskId);

        // TASK160 — 与 SaveAsync 同理：IFileOperationService.DeleteFileAsync 内部已经加锁，
        // 外层再拿同一把锁会被重入守卫当场拒绝（旧实现则是等 30s 超时后把失败吞成 false）。
        await _fileOperationService.DeleteFileAsync(filePath, ct).ConfigureAwait(false);

        _logger?.LogDebug("[DreamTaskPersistence] 删除任务 {TaskId}", taskId);
    }

    /// <inheritdoc />
    public async Task CleanupCompletedAsync(int keepCount, CancellationToken ct = default) {
        if (keepCount < 0) {
            throw new ArgumentOutOfRangeException(nameof(keepCount), keepCount, "keepCount must be non-negative");
        }
        var allTasks = await LoadAllAsync(ct).ConfigureAwait(false);

        var completedTasks = allTasks
            .Where(t => t.IsTerminal)
            .OrderByDescending(t => t.EndTime)
            .Skip(keepCount)
            .ToList();

        var deleteTasks = completedTasks.Select(task => DeleteAsync(task.Id, ct));
        await Task.WhenAll(deleteTasks).ConfigureAwait(false);

        if (completedTasks.Count > 0) {
            _logger?.LogInformation("[DreamTaskPersistence] 清理了 {Count} 个已完成任务", completedTasks.Count);
        }
    }

    private string GetFilePath(string taskId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        if (taskId.Contains("..", StringComparison.Ordinal)) {
            throw new ArgumentException("taskId 含目录穿越字符 '..'", nameof(taskId));
        }
        var invalidChars = Path.GetInvalidFileNameChars();
        var idx = taskId.AsSpan().IndexOfAny(invalidChars);
        if (idx >= 0) {
            throw new ArgumentException($"taskId 含非法路径字符 '{taskId[idx]}'", nameof(taskId));
        }
        return Path.Combine(_storageDir, $"{taskId}.json");
    }

    /// <summary>
    /// 异步释放资源
    /// </summary>
    /// <returns>表示异步释放操作的任务</returns>
    public ValueTask DisposeAsync() {
        if (_disposed) return ValueTask.CompletedTask; _disposed = true;
        return ValueTask.CompletedTask;
    }
}