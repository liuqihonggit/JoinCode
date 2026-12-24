namespace Core.Scheduling.Cron;

/// <summary>
/// Cron 调度器实现 — Actor 化：Consumer 线程独占 _nextFireAt/_inFlight，消除 ConcurrentDictionary。
/// <para>Timer 周期检查改为 TrySend(CronCheckTickCmd) 自消息，Consumer 串行处理。</para>
/// </summary>
public sealed partial class CronScheduler : ActorBase<ICronSchedulerCommand, Unit>, ICronScheduler, ICronSchedulerRef {
    private readonly CronSchedulerOptions _options;
    private readonly ICronTaskStore _taskStore;
    private readonly IClockService _clock;
    private readonly ILogger<CronScheduler>? _logger;
    private readonly ActorTimers<ICronSchedulerCommand> _timers;
    private int _disposed;

    private readonly Dictionary<string, long> _nextFireAt = new();
    private readonly HashSet<TaskId> _inFlight = new();

    /// <summary>
    /// 初始化 Cron 调度器实例 — 使用指定选项、任务存储与时钟
    /// </summary>
    /// <param name="options">调度器选项</param>
    /// <param name="taskStore">Cron 任务存储</param>
    /// <param name="clock">时钟服务,为 null 时使用系统时钟</param>
    /// <param name="logger">日志记录器</param>
    public CronScheduler(CronSchedulerOptions options, ICronTaskStore taskStore, IClockService? clock = null, ILogger<CronScheduler>? logger = null)
        : base() {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _taskStore = taskStore ?? throw new ArgumentNullException(nameof(taskStore));
        _clock = clock ?? SystemClockService.Instance;
        _logger = logger;
        _timers = new ActorTimers<ICronSchedulerCommand>(this);
    }

    /// <summary>
    /// DI 构造函数 — 通过 ICronTaskHandler 处理触发的任务
    /// </summary>
    public CronScheduler(ICronTaskHandler handler, ICronTaskStore taskStore, ILogger<CronScheduler>? logger = null, IClockService? clock = null)
        : this(new CronSchedulerOptions {
            OnFire = task => handler.OnFireAsync(task),
            JitterConfig = CronJitterConfig.Default
        }, taskStore, clock, logger) {
    }

    /// <summary>
    /// 通知调度器任务已变更 — 对齐 TS setScheduledTasksEnabled(true)
    /// 清除 _nextFireAt 缓存，下一个 tick 会重新计算所有触发时间
    /// </summary>
    public void NotifyTaskChanged() {
        TrySend(new CronNotifyChangedCmd());
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken ct = default) {
        if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(CronScheduler));
        Tell(new CronStartCmd());
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken ct = default) {
        Tell(new CronStopCmd());
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task<long?> GetNextFireTimeAsync(CancellationToken ct = default) {
        var tcs = TcsFactory.Create<long?>();
        Tell(new CronGetNextFireCmd(tcs));
        return await tcs.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>处理调度器命令 — 初始行为(Stopped 状态),CronStartCmd 时 Become(StartedReceive)。</summary>
    /// <param name="command">要处理的调度器命令。</param>
    /// <param name="ct">取消令牌。</param>
    protected override void Handle(ICronSchedulerCommand command, CancellationToken ct) {
        if (command is CronStartCmd) {
            _timers.StartPeriodicTimer("check", new CronCheckTickCmd(), TimeSpan.Zero, TimeSpan.FromMilliseconds(_options.CheckIntervalMs));
            _logger?.LogInformation("[CronScheduler] 已启动，检查间隔: {IntervalMs}ms", _options.CheckIntervalMs);
            Become(StartedReceive);
            return;
        }
        if (command is CronStopCmd) return;
        RegisterInFlight(HandleCommonAsync(command, ct).AsTask());
    }

    private void StartedReceive(ICronSchedulerCommand command, CancellationToken ct) {
        if (command is CronStartCmd) return;
        if (command is CronStopCmd) {
            _timers.Cancel("check");
            Become(Handle);
            return;
        }
        RegisterInFlight(HandleStartedAsync(command, ct).AsTask());
    }

    private async ValueTask HandleStartedAsync(ICronSchedulerCommand command, CancellationToken ct) {
        if (command is CronCheckTickCmd) {
            await CheckAsync(ct).ConfigureAwait(false);
            return;
        }
        await HandleCommonAsync(command, ct).ConfigureAwait(false);
    }

    private async ValueTask HandleCommonAsync(ICronSchedulerCommand command, CancellationToken ct) {
        switch (command) {
            case CronNotifyChangedCmd:
            _nextFireAt.Clear();
            break;

            case CronGetNextFireCmd(var tcs):
            var min = long.MaxValue;
            foreach (var time in _nextFireAt.Values) {
                if (time < min) min = time;
            }
            tcs.SetResult(min == long.MaxValue ? null : min);
            break;

            case CronRemoveInFlightCmd(var taskId):
            _inFlight.Remove(taskId);
            break;
        }
    }

    /// <summary>命令消费者发生异常时的回调处理，记录错误日志。</summary>
    /// <param name="ex">消费者抛出的异常。</param>
    protected override void OnConsumerError(Exception ex) {
        _logger?.LogError(ex, "[CronScheduler] 命令处理异常");
    }

    private async Task CheckAsync(CancellationToken ct) {
        if (Volatile.Read(ref _disposed) != 0) return;

        var now = _clock.GetUtcNowOffset().ToUnixTimeMilliseconds();
        var tasks = await _taskStore.GetAllTasksAsync().ConfigureAwait(false);
        var seen = new HashSet<string>();
        var firedRecurring = new List<string>();

        foreach (var task in tasks) {
            if (_options.Filter != null && !_options.Filter(task)) continue;

            seen.Add(task.Id);

            if (_inFlight.Contains(TaskId.From(task.Id))) continue;

            var next = GetNextFireTime(task, now);
            if (next == null) continue;

            if (now >= next) {
                FireTask(task, now, firedRecurring);
            }
        }

        var toRemove = _nextFireAt.Keys.Where(id => !seen.Contains(id)).ToList();
        foreach (var id in toRemove) {
            _nextFireAt.Remove(id);
        }

        if (firedRecurring.Count > 0) {
            try {
                await _taskStore.MarkTasksFiredAsync(firedRecurring, now).ConfigureAwait(false);
            } catch (Exception markEx) {
                _logger?.LogWarning(markEx, "[CronScheduler] MarkTasksFiredAsync 失败");
            }
        }
    }

    private long? GetNextFireTime(CronTask task, long now) {
        if (_nextFireAt.TryGetValue(task.Id, out var cached)) {
            return cached;
        }

        long? next;
        if (task.IsRecurring) {
            next = CronJitterHelper.JitteredNextCronRunMs(
                task.CronExpression,
                task.LastFiredAt ?? task.CreatedAt,
                TaskId.From(task.Id),
                _options.JitterConfig);
        } else {
            next = CronJitterHelper.OneShotJitteredNextCronRunMs(
                task.CronExpression,
                task.CreatedAt,
                TaskId.From(task.Id),
                _options.JitterConfig);
        }

        if (next != null) {
            _nextFireAt[task.Id] = next.Value;
        }

        return next;
    }

    private void FireTask(CronTask task, long now, List<string> firedRecurring) {
        try {
            _ = _options.OnFire?.Invoke(task);

            if (task.IsRecurring && !task.IsExpired(now, _options.JitterConfig.RecurringMaxAgeMs)) {
                var newNext = CronJitterHelper.JitteredNextCronRunMs(
                    task.CronExpression, now, TaskId.From(task.Id), _options.JitterConfig);

                _nextFireAt[task.Id] = newNext ?? long.MaxValue;
                firedRecurring.Add(task.Id);
            } else {
                _inFlight.Add(TaskId.From(task.Id));
                _nextFireAt.Remove(task.Id);

                _ = FireAndForgetTask<Unit>.Run(async ct => {
                    try {
                        await _taskStore.RemoveTasksAsync([task.Id]).ConfigureAwait(false);
                    } finally {
                        TrySend(new CronRemoveInFlightCmd(TaskId.From(task.Id)));
                    }
                }, $"cron-remove-{task.Id}");
            }
        } catch (Exception ex) {
            _logger?.LogError(ex, "[CronScheduler] 触发任务 {TaskId} 失败", task.Id);
        }
    }

    /// <inheritdoc/>
    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        await _timers.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }
}
