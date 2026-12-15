namespace Tools.Handlers;

/// <summary>
/// 长时间任务注册表 — 跟踪超时续期任务，支持 resume/continue/stop 操作
/// 续期策略: kill+重启（非续等原进程），每次续期是全新执行
/// </summary>
public sealed class LongRunningTaskRegistry {
    private readonly ConcurrentDictionary<string, LongRunningTask> _tasks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ISystemActuatorRegistry _actuatorRegistry;
    private readonly ILogger<LongRunningTaskRegistry>? _logger;
    private int _nextId;

    private static readonly int MaxRetries = FeatureFlagCatalog.GetInt("LongRunningTaskRegistry.MaxRetries"); // yaml默认 5

    /// <summary>
    /// 构造长时间任务注册表
    /// </summary>
    /// <param name="actuatorRegistry">系统执行器注册表，用于获取 Bash/PowerShell 执行器</param>
    /// <param name="logger">可选日志记录器</param>
    public LongRunningTaskRegistry(ISystemActuatorRegistry actuatorRegistry, ILogger<LongRunningTaskRegistry>? logger = null) {
        _actuatorRegistry = actuatorRegistry ?? throw new ArgumentNullException(nameof(actuatorRegistry));
        _logger = logger;
    }

    /// <summary>
    /// 启动续期任务 — 以指定超时重新执行命令
    /// </summary>
    public async Task<LongRunningTaskResult> StartTaskAsync(
        string command,
        string originalTool,
        string? workingDirectory,
        int timeoutMinutes,
        CancellationToken ct = default) {
        var taskId = $"task-{Interlocked.Increment(ref _nextId)}";
        var timeoutMs = timeoutMinutes * 60 * 1000;

        var actuatorKind = originalTool.Equals("PowerShell", StringComparison.OrdinalIgnoreCase)
            ? SystemActuatorKind.PowerShell
            : SystemActuatorKind.Bash;

        var actuator = _actuatorRegistry.Get(actuatorKind);
        var stopwatch = Stopwatch.StartNew();

        var task = new LongRunningTask(taskId, command, originalTool, workingDirectory, timeoutMinutes, stopwatch);
        _tasks[taskId] = task;

        try {
            var result = await actuator.ExecuteAsync(command, timeoutMs, workingDirectory, cancellationToken: ct).ConfigureAwait(false);
            stopwatch.Stop();

            _tasks.TryRemove(taskId, out _);

            return new LongRunningTaskResult {
                TaskId = taskId,
                State = result.ExitCode == 0 ? LongRunningTaskState.Completed : LongRunningTaskState.Failed,
                Stdout = result.Stdout,
                Stderr = result.Stderr,
                ExitCode = result.ExitCode,
                Elapsed = stopwatch.Elapsed,
                RetryCount = 0,
            };
        } catch (TimeoutException) {
            stopwatch.Stop();
            task.LastElapsed = stopwatch.Elapsed;

            _logger?.LogWarning("续期任务超时 ({Minutes}min): {Command}", timeoutMinutes, command);

            return new LongRunningTaskResult {
                TaskId = taskId,
                State = LongRunningTaskState.TimedOut,
                Stdout = string.Empty,
                Stderr = $"命令在 {timeoutMinutes} 分钟内未完成",
                Elapsed = stopwatch.Elapsed,
                RetryCount = 0,
            };
        }
    }

    /// <summary>
    /// 继续续期任务 — 以指定超时重新执行同一命令
    /// </summary>
    public async Task<LongRunningTaskResult> ContinueTaskAsync(
        string taskId,
        int additionalMinutes,
        CancellationToken ct = default) {
        if (!_tasks.TryGetValue(taskId, out var task)) {
            return new LongRunningTaskResult {
                TaskId = taskId,
                State = LongRunningTaskState.NotFound,
                Stderr = $"任务 {taskId} 不存在或已完成",
            };
        }

        if (task.RetryCount >= MaxRetries) {
            _tasks.TryRemove(taskId, out _);
            return new LongRunningTaskResult {
                TaskId = taskId,
                State = LongRunningTaskState.MaxRetriesExceeded,
                Stderr = $"任务 {taskId} 已达到最大续期次数 ({MaxRetries})",
                RetryCount = task.RetryCount,
            };
        }

        task.RetryCount++;
        var timeoutMs = additionalMinutes * 60 * 1000;

        var actuatorKind = task.OriginalTool.Equals("PowerShell", StringComparison.OrdinalIgnoreCase)
            ? SystemActuatorKind.PowerShell
            : SystemActuatorKind.Bash;

        var actuator = _actuatorRegistry.Get(actuatorKind);
        var stopwatch = Stopwatch.StartNew();

        try {
            var result = await actuator.ExecuteAsync(task.Command, timeoutMs, task.WorkingDirectory, cancellationToken: ct).ConfigureAwait(false);
            stopwatch.Stop();

            _tasks.TryRemove(taskId, out _);

            return new LongRunningTaskResult {
                TaskId = taskId,
                State = result.ExitCode == 0 ? LongRunningTaskState.Completed : LongRunningTaskState.Failed,
                Stdout = result.Stdout,
                Stderr = result.Stderr,
                ExitCode = result.ExitCode,
                Elapsed = stopwatch.Elapsed,
                RetryCount = task.RetryCount,
            };
        } catch (TimeoutException) {
            stopwatch.Stop();
            task.LastElapsed = stopwatch.Elapsed;

            _logger?.LogWarning("续期任务再次超时 ({Minutes}min, retry {Retry}): {Command}", additionalMinutes, task.RetryCount, task.Command);

            return new LongRunningTaskResult {
                TaskId = taskId,
                State = LongRunningTaskState.TimedOut,
                Stdout = string.Empty,
                Stderr = $"命令在 {additionalMinutes} 分钟内未完成（第 {task.RetryCount} 次续期）",
                Elapsed = stopwatch.Elapsed,
                RetryCount = task.RetryCount,
            };
        }
    }

    /// <summary>
    /// 停止续期任务 — 从注册表移除
    /// </summary>
    public bool StopTask(string taskId) {
        return _tasks.TryRemove(taskId, out _);
    }

    /// <summary>
    /// 获取任务信息
    /// </summary>
    internal LongRunningTask? GetTask(string taskId) {
        return _tasks.TryGetValue(taskId, out var task) ? task : null;
    }
}

/// <summary>长时间任务状态</summary>
public enum LongRunningTaskState {
    /// <summary>运行中</summary>
    [EnumValue("running")]
    Running,
    /// <summary>已完成</summary>
    [EnumValue("completed")]
    Completed,
    /// <summary>失败</summary>
    [EnumValue("failed")]
    Failed,
    /// <summary>已超时</summary>
    [EnumValue("timedOut")]
    TimedOut,
    /// <summary>已停止</summary>
    [EnumValue("stopped")]
    Stopped,
    /// <summary>任务不存在</summary>
    [EnumValue("notFound")]
    NotFound,
    /// <summary>已达到最大续期次数</summary>
    [EnumValue("maxRetriesExceeded")]
    MaxRetriesExceeded,
}

/// <summary>长时间任务结果</summary>
public sealed record LongRunningTaskResult {
    /// <summary>任务ID</summary>
    public required string TaskId { get; init; }
    /// <summary>任务最终状态</summary>
    public required LongRunningTaskState State { get; init; }
    /// <summary>标准输出</summary>
    public string Stdout { get; init; } = string.Empty;
    /// <summary>标准错误输出</summary>
    public string Stderr { get; init; } = string.Empty;
    /// <summary>退出码（未执行时为 null）</summary>
    public int? ExitCode { get; init; }
    /// <summary>实际耗时</summary>
    public TimeSpan Elapsed { get; init; }
    /// <summary>续期次数</summary>
    public int RetryCount { get; init; }
}

/// <summary>长时间任务内部记录</summary>
internal sealed class LongRunningTask {
    /// <summary>获取任务 ID。</summary>
    public string TaskId { get; }
    /// <summary>获取命令文本。</summary>
    public string Command { get; }
    /// <summary>获取原始工具名称。</summary>
    public string OriginalTool { get; }
    /// <summary>获取工作目录（可为 null）。</summary>
    public string? WorkingDirectory { get; }
    /// <summary>获取超时分钟数。</summary>
    public int TimeoutMinutes { get; }
    /// <summary>获取计时器。</summary>
    public Stopwatch Stopwatch { get; }
    /// <summary>获取或设置续期次数。</summary>
    public int RetryCount { get; set; }
    /// <summary>获取或设置最近一次实际耗时。</summary>
    public TimeSpan LastElapsed { get; set; }

    /// <summary>构造长时间任务记录。</summary>
    /// <param name="taskId">任务 ID。</param>
    /// <param name="command">命令文本。</param>
    /// <param name="originalTool">原始工具名称。</param>
    /// <param name="workingDirectory">工作目录（可为 null）。</param>
    /// <param name="timeoutMinutes">超时分钟数。</param>
    /// <param name="stopwatch">计时器。</param>
    public LongRunningTask(string taskId, string command, string originalTool, string? workingDirectory, int timeoutMinutes, Stopwatch stopwatch) {
        TaskId = taskId;
        Command = command;
        OriginalTool = originalTool;
        WorkingDirectory = workingDirectory;
        TimeoutMinutes = timeoutMinutes;
        Stopwatch = stopwatch;
    }
}