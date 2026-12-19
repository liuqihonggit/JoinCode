namespace Tools.Handlers;

/// <summary>
/// 长时间任务注册表 — 跟踪超时续期任务，支持 resume/continue/stop 操作
/// 续期策略: kill+重启（非续等原进程），每次续期是全新执行
/// </summary>
public sealed class LongRunningTaskRegistry {
    private readonly ConcurrentDictionary<string, LongRunningTask> _tasks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ISystemActuatorRegistry _actuatorRegistry;
    private readonly ILogger<LongRunningTaskRegistry>? _logger;
    private readonly int _maxRetries;
    private int _nextId;

    private static readonly int DefaultMaxRetries = FeatureFlagCatalog.GetInt("LongRunningTaskRegistry.MaxRetries"); // yaml默认 5

    /// <summary>
    /// 构造长时间任务注册表
    /// </summary>
    /// <param name="actuatorRegistry">系统执行器注册表，用于获取 Bash/PowerShell 执行器</param>
    /// <param name="logger">可选日志记录器</param>
    public LongRunningTaskRegistry(ISystemActuatorRegistry actuatorRegistry, ILogger<LongRunningTaskRegistry>? logger = null)
        : this(actuatorRegistry, logger, DefaultMaxRetries) {
    }

    /// <summary>测试用构造 — 可注入最大续期次数。</summary>
    internal LongRunningTaskRegistry(ISystemActuatorRegistry actuatorRegistry, ILogger<LongRunningTaskRegistry>? logger, int maxRetries) {
        _actuatorRegistry = actuatorRegistry ?? throw new ArgumentNullException(nameof(actuatorRegistry));
        _logger = logger;
        _maxRetries = maxRetries;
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
        var task = new LongRunningTask(taskId, command, originalTool, workingDirectory, timeoutMinutes);
        _tasks[taskId] = task;

        return await ExecuteAttemptAsync(task, timeoutMinutes, timeoutMs, retryCount: 0, isContinue: false, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 继续续期任务 — 仅允许对处于 <see cref="LongRunningTaskState.TimedOut"/> 的任务再次执行同一命令
    /// </summary>
    public async Task<LongRunningTaskResult> ContinueTaskAsync(
        string taskId,
        int additionalMinutes,
        CancellationToken ct = default) {
        if (!_tasks.TryGetValue(taskId, out var task)) {
            return NotFoundResult(taskId, $"任务 {taskId} 不存在或已完成");
        }

        var outcome = task.TryBeginContinue(_maxRetries, out var state, out var retryCount);
        if (outcome == ContinueAttemptOutcome.RetryLimitReached) {
            _tasks.TryRemove(taskId, out _);
            return new LongRunningTaskResult {
                TaskId = taskId,
                State = LongRunningTaskState.MaxRetriesExceeded,
                Stderr = $"任务 {taskId} 已达到最大续期次数 ({_maxRetries})",
                RetryCount = retryCount,
            };
        }

        if (outcome == ContinueAttemptOutcome.InvalidState) {
            return new LongRunningTaskResult {
                TaskId = taskId,
                State = LongRunningTaskState.InvalidState,
                Stderr = $"任务 {taskId} 当前状态为 {state}，仅超时任务可以继续",
                RetryCount = retryCount,
            };
        }

        var timeoutMs = additionalMinutes * 60 * 1000;
        return await ExecuteAttemptAsync(task, additionalMinutes, timeoutMs, retryCount, isContinue: true, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 停止续期任务 — 从注册表移除；兼容返回 bool
    /// </summary>
    public bool StopTask(string taskId) => StopTaskWithResult(taskId).State == LongRunningTaskState.Stopped;

    /// <summary>
    /// 停止任务并返回状态机结果 — 成功迁移到 <see cref="LongRunningTaskState.Stopped"/> 时产出 Stopped，
    /// 不存在或已终结时产出 <see cref="LongRunningTaskState.NotFound"/>。
    /// </summary>
    public LongRunningTaskResult StopTaskWithResult(string taskId) {
        if (!_tasks.TryGetValue(taskId, out var task)) {
            return NotFoundResult(taskId, $"任务 {taskId} 不存在或已完成");
        }

        if (!task.TryTransition(LongRunningTaskEvent.Stop, out var next) || next != LongRunningTaskState.Stopped) {
            _tasks.TryRemove(taskId, out _);
            return NotFoundResult(taskId, $"任务 {taskId} 已结束，无法停止");
        }

        _tasks.TryRemove(taskId, out _);
        return new LongRunningTaskResult {
            TaskId = taskId,
            State = LongRunningTaskState.Stopped,
            Stderr = $"任务 {taskId} 已终止",
            Elapsed = task.LastElapsed,
            RetryCount = task.RetryCount,
        };
    }

    /// <summary>
    /// 获取任务信息
    /// </summary>
    internal LongRunningTask? GetTask(string taskId) {
        return _tasks.TryGetValue(taskId, out var task) ? task : null;
    }

    /// <summary>
    /// 统一执行分支 — Start 与 Continue 共用同一套执行、状态迁移、清理与结果映射逻辑。
    /// 调用前任务必须已处于 <see cref="LongRunningTaskState.Running"/>。
    /// </summary>
    private async Task<LongRunningTaskResult> ExecuteAttemptAsync(
        LongRunningTask task,
        int timeoutMinutes,
        int timeoutMs,
        int retryCount,
        bool isContinue,
        CancellationToken ct) {
        var actuatorKind = task.OriginalTool.Equals("PowerShell", StringComparison.OrdinalIgnoreCase)
            ? SystemActuatorKind.PowerShell
            : SystemActuatorKind.Bash;
        var actuator = _actuatorRegistry.Get(actuatorKind);
        var stopwatch = Stopwatch.StartNew();

        try {
            var result = await actuator.ExecuteAsync(task.Command, timeoutMs, task.WorkingDirectory, cancellationToken: ct).ConfigureAwait(false);
            stopwatch.Stop();
            return CompleteAttempt(task, result, stopwatch.Elapsed, retryCount);
        } catch (TimeoutException) {
            stopwatch.Stop();
            return HandleTimeout(task, timeoutMinutes, stopwatch.Elapsed, retryCount, isContinue);
        } catch (OperationCanceledException) {
            stopwatch.Stop();
            HandleCanceled(task, stopwatch.Elapsed);
            throw;
        } catch (Exception ex) {
            stopwatch.Stop();
            return HandleUnexpectedException(task, ex, stopwatch.Elapsed, retryCount);
        }
    }

    private LongRunningTaskResult CompleteAttempt(
        LongRunningTask task,
        SystemActuatorExecutionResult result,
        TimeSpan elapsed,
        int retryCount) {
        task.LastElapsed = elapsed;
        var evt = result.ExitCode == 0 ? LongRunningTaskEvent.Succeeded : LongRunningTaskEvent.Failed;
        var next = task.TryTransition(evt, out var transitioned) ? transitioned : LongRunningTaskState.Stopped;
        _tasks.TryRemove(task.TaskId, out _);

        if (next == LongRunningTaskState.Stopped) {
            return StoppedByConcurrencyResult(task, elapsed, retryCount);
        }

        return new LongRunningTaskResult {
            TaskId = task.TaskId,
            State = next,
            Stdout = result.Stdout,
            Stderr = result.Stderr,
            ExitCode = result.ExitCode,
            Elapsed = elapsed,
            RetryCount = retryCount,
        };
    }

    private LongRunningTaskResult HandleTimeout(
        LongRunningTask task,
        int timeoutMinutes,
        TimeSpan elapsed,
        int retryCount,
        bool isContinue) {
        task.LastElapsed = elapsed;

        if (!task.TryTransition(LongRunningTaskEvent.TimedOut, out var next) || next != LongRunningTaskState.TimedOut) {
            _tasks.TryRemove(task.TaskId, out _);
            return StoppedByConcurrencyResult(task, elapsed, retryCount);
        }

        if (isContinue) {
            _logger?.LogWarning("续期任务再次超时 ({Minutes}min, retry {Retry}): {Command}", timeoutMinutes, retryCount, task.Command);
        } else {
            _logger?.LogWarning("续期任务超时 ({Minutes}min): {Command}", timeoutMinutes, task.Command);
        }

        return new LongRunningTaskResult {
            TaskId = task.TaskId,
            State = LongRunningTaskState.TimedOut,
            Stdout = string.Empty,
            Stderr = isContinue
                ? $"命令在 {timeoutMinutes} 分钟内未完成（第 {retryCount} 次续期）"
                : $"命令在 {timeoutMinutes} 分钟内未完成",
            Elapsed = elapsed,
            RetryCount = retryCount,
        };
    }

    private void HandleCanceled(LongRunningTask task, TimeSpan elapsed) {
        task.LastElapsed = elapsed;
        task.TryTransition(LongRunningTaskEvent.Stop, out _);
        _tasks.TryRemove(task.TaskId, out _);
    }

    private LongRunningTaskResult HandleUnexpectedException(LongRunningTask task, Exception ex, TimeSpan elapsed, int retryCount) {
        task.LastElapsed = elapsed;
        var next = task.TryTransition(LongRunningTaskEvent.Failed, out var transitioned)
            ? transitioned
            : LongRunningTaskState.Stopped;
        _tasks.TryRemove(task.TaskId, out _);

        if (next == LongRunningTaskState.Stopped) {
            return StoppedByConcurrencyResult(task, elapsed, retryCount);
        }

        _logger?.LogWarning(ex, "续期任务执行异常: {Command}", task.Command);
        return new LongRunningTaskResult {
            TaskId = task.TaskId,
            State = LongRunningTaskState.Failed,
            Stdout = string.Empty,
            Stderr = ex.Message,
            Elapsed = elapsed,
            RetryCount = retryCount,
        };
    }

    private static LongRunningTaskResult StoppedByConcurrencyResult(LongRunningTask task, TimeSpan elapsed, int retryCount) => new() {
        TaskId = task.TaskId,
        State = LongRunningTaskState.Stopped,
        Stderr = $"任务 {task.TaskId} 已终止",
        Elapsed = elapsed,
        RetryCount = retryCount,
    };

    private static LongRunningTaskResult NotFoundResult(string taskId, string message) => new() {
        TaskId = taskId,
        State = LongRunningTaskState.NotFound,
        Stderr = message,
    };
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
    /// <summary>任务不存在（仅作为查询/操作结果，不是任务存储状态）</summary>
    [EnumValue("notFound")]
    NotFound,
    /// <summary>已达到最大续期次数</summary>
    [EnumValue("maxRetriesExceeded")]
    MaxRetriesExceeded,
    /// <summary>当前状态不允许该操作（仅作为操作结果，不是任务存储状态）</summary>
    [EnumValue("invalidState")]
    InvalidState,
}

/// <summary>长时间任务状态机事件</summary>
internal enum LongRunningTaskEvent {
    /// <summary>执行成功</summary>
    Succeeded,
    /// <summary>执行失败</summary>
    Failed,
    /// <summary>执行超时</summary>
    TimedOut,
    /// <summary>请求续期</summary>
    ContinueStarted,
    /// <summary>续期次数达到上限</summary>
    RetryLimitReached,
    /// <summary>停止任务</summary>
    Stop,
}

/// <summary>续期请求的状态机判定结果</summary>
internal enum ContinueAttemptOutcome {
    /// <summary>允许续期并已迁移到 Running</summary>
    Started,
    /// <summary>达到最大续期次数并迁移到 MaxRetriesExceeded</summary>
    RetryLimitReached,
    /// <summary>当前状态不允许续期</summary>
    InvalidState,
}

/// <summary>
/// 长时间任务显式状态机 — 唯一定义合法迁移的真相源。
/// 存储状态仅含 Running/TimedOut，以及终态 Completed/Failed/Stopped/MaxRetriesExceeded；
/// NotFound/InvalidState 只作为结果状态，不进入迁移表。
/// </summary>
internal static class LongRunningTaskStateMachine {
    internal static bool TryTransition(LongRunningTaskState current, LongRunningTaskEvent evt, out LongRunningTaskState next) {
        switch (current) {
            case LongRunningTaskState.Running:
                return TryTransitionFromRunning(evt, out next);
            case LongRunningTaskState.TimedOut:
                return TryTransitionFromTimedOut(evt, out next);
            default:
                next = current;
                return false;
        }
    }

    private static bool TryTransitionFromRunning(LongRunningTaskEvent evt, out LongRunningTaskState next) {
        switch (evt) {
            case LongRunningTaskEvent.Succeeded:
                next = LongRunningTaskState.Completed;
                return true;
            case LongRunningTaskEvent.Failed:
                next = LongRunningTaskState.Failed;
                return true;
            case LongRunningTaskEvent.TimedOut:
                next = LongRunningTaskState.TimedOut;
                return true;
            case LongRunningTaskEvent.Stop:
                next = LongRunningTaskState.Stopped;
                return true;
            default:
                next = LongRunningTaskState.Running;
                return false;
        }
    }

    private static bool TryTransitionFromTimedOut(LongRunningTaskEvent evt, out LongRunningTaskState next) {
        switch (evt) {
            case LongRunningTaskEvent.ContinueStarted:
                next = LongRunningTaskState.Running;
                return true;
            case LongRunningTaskEvent.Stop:
                next = LongRunningTaskState.Stopped;
                return true;
            case LongRunningTaskEvent.RetryLimitReached:
                next = LongRunningTaskState.MaxRetriesExceeded;
                return true;
            default:
                next = LongRunningTaskState.TimedOut;
                return false;
        }
    }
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

/// <summary>长时间任务不可变快照 — CAS 迁移的状态载体</summary>
internal sealed class LongRunningTaskSnapshot {
    /// <summary>构造任务状态快照。</summary>
    /// <param name="state">任务状态。</param>
    /// <param name="retryCount">续期次数。</param>
    public LongRunningTaskSnapshot(LongRunningTaskState state, int retryCount) {
        State = state;
        RetryCount = retryCount;
    }

    /// <summary>获取任务状态。</summary>
    public LongRunningTaskState State { get; }
    /// <summary>获取续期次数。</summary>
    public int RetryCount { get; }
}

/// <summary>长时间任务内部记录</summary>
internal sealed class LongRunningTask {
    private LongRunningTaskSnapshot _snapshot = new(LongRunningTaskState.Running, 0);
    private long _lastElapsedTicks;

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
    /// <summary>获取续期次数。</summary>
    public int RetryCount => Volatile.Read(ref _snapshot).RetryCount;
    /// <summary>获取当前状态。</summary>
    public LongRunningTaskState State => Volatile.Read(ref _snapshot).State;
    /// <summary>获取或设置最近一次实际耗时。</summary>
    public TimeSpan LastElapsed {
        get => TimeSpan.FromTicks(Volatile.Read(ref _lastElapsedTicks));
        set => Volatile.Write(ref _lastElapsedTicks, value.Ticks);
    }

    /// <summary>构造长时间任务记录。</summary>
    /// <param name="taskId">任务 ID。</param>
    /// <param name="command">命令文本。</param>
    /// <param name="originalTool">原始工具名称。</param>
    /// <param name="workingDirectory">工作目录（可为 null）。</param>
    /// <param name="timeoutMinutes">超时分钟数。</param>
    public LongRunningTask(string taskId, string command, string originalTool, string? workingDirectory, int timeoutMinutes) {
        TaskId = taskId;
        Command = command;
        OriginalTool = originalTool;
        WorkingDirectory = workingDirectory;
        TimeoutMinutes = timeoutMinutes;
    }

    /// <summary>尝试执行状态迁移；非法迁移返回 false 且状态不变（不可变快照 + CAS）。</summary>
    public bool TryTransition(LongRunningTaskEvent evt, out LongRunningTaskState next) {
        var current = Volatile.Read(ref _snapshot);
        while (true) {
            if (!LongRunningTaskStateMachine.TryTransition(current.State, evt, out next)) {
                return false;
            }

            var updated = new LongRunningTaskSnapshot(next, current.RetryCount);
            var observed = Interlocked.CompareExchange(ref _snapshot, updated, current);
            if (ReferenceEquals(observed, current)) {
                return true;
            }
            current = observed;
        }
    }

    /// <summary>尝试开始续期 — 原子校验 TimedOut + 续期上限并迁移状态/递增续期计数（不可变快照 + CAS）。</summary>
    public ContinueAttemptOutcome TryBeginContinue(int maxRetries, out LongRunningTaskState state, out int retryCount) {
        var current = Volatile.Read(ref _snapshot);
        while (true) {
            if (current.State != LongRunningTaskState.TimedOut) {
                state = current.State;
                retryCount = current.RetryCount;
                return ContinueAttemptOutcome.InvalidState;
            }

            if (current.RetryCount >= maxRetries) {
                LongRunningTaskStateMachine.TryTransition(current.State, LongRunningTaskEvent.RetryLimitReached, out var limitState);
                var limitSnapshot = new LongRunningTaskSnapshot(limitState, current.RetryCount);
                var limitObserved = Interlocked.CompareExchange(ref _snapshot, limitSnapshot, current);
                if (ReferenceEquals(limitObserved, current)) {
                    state = limitState;
                    retryCount = current.RetryCount;
                    return ContinueAttemptOutcome.RetryLimitReached;
                }
                current = limitObserved;
                continue;
            }

            LongRunningTaskStateMachine.TryTransition(current.State, LongRunningTaskEvent.ContinueStarted, out var runningState);
            var nextRetryCount = current.RetryCount + 1;
            var runningSnapshot = new LongRunningTaskSnapshot(runningState, nextRetryCount);
            var observed = Interlocked.CompareExchange(ref _snapshot, runningSnapshot, current);
            if (ReferenceEquals(observed, current)) {
                state = runningState;
                retryCount = nextRetryCount;
                return ContinueAttemptOutcome.Started;
            }
            current = observed;
        }
    }
}