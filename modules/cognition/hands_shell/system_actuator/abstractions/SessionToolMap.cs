namespace Services.SystemActuator;

/// <summary>
/// 工具执行信息 — 记录每个工具（如 bash）的子进程生命周期（ADR 0152 session 级别工具 map）
/// </summary>
/// <param name="ToolName">工具唯一描述名（如 "bash:ls" / "bash:dotnet build"）</param>
/// <param name="ProcessId">子进程 ID</param>
/// <param name="StartTime">开始时间（UTC）</param>
/// <param name="TimeoutDuration">超时时间（总超时上限）</param>
/// <param name="WarningThreshold">警报时间（到此时异步提示宿主代理"工具执行时间较长"）</param>
/// <param name="KillThreshold">真实杀死时间（到此时强制杀死子进程）</param>
/// <param name="AgentId">启动此工具的子代理 ID（子代理崩溃时杀死其所有工具子进程）</param>
public sealed record ToolLifecycleInfo(
    string ToolName,
    int ProcessId,
    DateTime StartTime,
    TimeSpan TimeoutDuration,
    TimeSpan WarningThreshold,
    TimeSpan KillThreshold,
    string? AgentId = null
) {
    /// <summary>
    /// 工具所属会话 ID — 让监控循环（不在子代理作用域内）也能按会话寻址（ADR 0171）
    /// <para>null 表示未归因：历史调用点、单元测试构造，或工具在无会话作用域内启动。</para>
    /// </summary>
    public string? SessionId { get; init; }

    /// <summary>
    /// 工具实例唯一键 — 同一命令并发多个实例时区分彼此（ADR 0171）
    /// <para>缺省为 null 时退化用 <see cref="ToolName"/> 作为键，保持历史行为。</para>
    /// </summary>
    public string? InstanceId { get; init; }

    /// <summary>
    /// 已发出告警的时刻 — null 表示尚未告警；写回后 <see cref="SessionToolMap.CheckTimeouts"/> 不再重复投递（ADR 0171）
    /// </summary>
    public DateTime? WarnedAt { get; init; }

    /// <summary>
    /// 已发出"到期待决"事件的时刻 — null 表示尚未投递；写回后不再重复投递（ADR 0172）
    /// </summary>
    public DateTime? KillNotifiedAt { get; init; }

    /// <summary>
    /// 后台任务句柄 — 命令已转后台时回填，到期待决事件随行带出，主代理可直接兑换终止（ADR 0172）
    /// </summary>
    public string? BackgroundTaskId { get; init; }

    /// <summary>
    /// 命令耗时特征键 — 到期待决事件用它去查历史耗时，把"这类命令通常多久"直接写进提示（ADR 0172）
    /// </summary>
    public string? CommandSignature { get; init; }

    /// <summary>
    /// 硬上限截止时刻 — 由主代理显式续期（<c>shell_background_extend</c>）时后移（ADR 0172）
    /// <para>null 表示用全局 <see cref="SessionToolMap.HardLimit"/> 从 <see cref="StartTime"/> 推算。</para>
    /// </summary>
    public DateTime? HardDeadline { get; init; }

    /// <summary>
    /// 已发出"即将兜底终止"二次确认的时刻 — 硬上限只杀一次，但杀之前必须再问一次（ADR 0172）
    /// </summary>
    public DateTime? HardWarnedAt { get; init; }

    /// <summary>map 内部索引键 — 有实例键用实例键，否则退化为工具名</summary>
    public string Key => InstanceId ?? ToolName;

    /// <summary>是否到达警报时间</summary>
    public bool ShouldWarn(DateTime now) => now - StartTime >= WarningThreshold;

    /// <summary>是否到达杀死时间</summary>
    public bool ShouldKill(DateTime now) => now - StartTime >= KillThreshold;

    /// <summary>是否已超时</summary>
    public bool IsTimedOut(DateTime now) => now - StartTime >= TimeoutDuration;
}

/// <summary>
/// session 级别工具生命周期 map — 每个会话持有，管理所有工具子进程的生命周期（ADR 0152）
/// </summary>
public sealed class SessionToolMap : IToolLifecycleKiller {
    private readonly ConcurrentDictionary<string, ToolLifecycleInfo> _tools = new(StringComparer.Ordinal);
    private readonly ILogger? _logger;

    /// <summary>构造函数 — 注入可选日志记录器。</summary>
    /// <param name="logger">日志记录器（可选）。</param>
    public SessionToolMap(ILogger? logger = null) {
        _logger = logger;
    }

    /// <summary>注册工具执行信息</summary>
    public void Register(ToolLifecycleInfo info) {
        _tools[info.Key] = info;
        _logger?.LogDebug("[SessionToolMap] 注册工具 {Name} 实例={Instance} PID={Pid} Agent={Agent} Session={Session}",
            info.ToolName, info.InstanceId ?? "-", info.ProcessId, info.AgentId, info.SessionId ?? "-");
    }

    /// <summary>注销工具 — 优先按实例键精确注销，其次按工具名注销同名最早启动的实例（ADR 0171）</summary>
    public bool Unregister(string keyOrToolName) {
        if (_tools.TryRemove(keyOrToolName, out var exact)) {
            // 到期后自然退出 = 主代理选择了"继续等"（ADR 0172 观测）
            if (exact.KillNotifiedAt is not null)
                BackgroundEventMetrics.RecordDecidedContinue();
            _logger?.LogDebug("[SessionToolMap] 注销工具 {Name} PID={Pid}", exact.ToolName, exact.ProcessId);
            return true;
        }

        var match = FindByToolName(keyOrToolName);
        if (match is null)
            return false;
        if (!_tools.TryRemove(match.Key, out var removed))
            return false;
        if (removed.KillNotifiedAt is not null)
            BackgroundEventMetrics.RecordDecidedContinue();
        _logger?.LogDebug("[SessionToolMap] 注销工具 {Name} 实例={Instance} PID={Pid}", removed.ToolName, removed.InstanceId ?? "-", removed.ProcessId);
        return true;
    }

    /// <summary>获取工具信息 — 先按实例键/工具名精确命中，再退化为按工具名扫描（ADR 0171）</summary>
    public ToolLifecycleInfo? Get(string keyOrToolName) =>
        _tools.TryGetValue(keyOrToolName, out var info) ? info : FindByToolName(keyOrToolName);

    /// <summary>按工具名扫描同名实例，返回最早启动的一个（注销与查询共用）</summary>
    private ToolLifecycleInfo? FindByToolName(string toolName) =>
        _tools.Values
            .Where(t => string.Equals(t.ToolName, toolName, StringComparison.Ordinal))
            .OrderBy(t => t.StartTime)
            .FirstOrDefault();

    /// <summary>获取所有工具</summary>
    public IReadOnlyDictionary<string, ToolLifecycleInfo> GetAll() => _tools;

    /// <summary>获取指定子代理的所有工具</summary>
    public IReadOnlyList<ToolLifecycleInfo> GetByAgent(string agentId) =>
        [.. _tools.Values.Where(t => t.AgentId == agentId)];

    /// <summary>
    /// 根据命令杀死对应工具子进程 — 供 AbsoluteTimeoutMiddleware 超时后调用（ADR 0153 统一超时）
    /// <para>
    /// ADR 0171：按会话/代理范围过滤，避免同名命令在别的会话里被误杀。
    /// 两个 scope 都为 null 时退化为"杀死全部同名实例"（无作用域的历史路径）。
    /// </para>
    /// </summary>
    /// <param name="command">原始命令</param>
    /// <param name="sessionId">限定会话；null 表示不限</param>
    /// <param name="agentId">限定代理；null 表示不限</param>
    public int KillByCommand(string command, string? sessionId = null, string? agentId = null) {
        var toolName = BuildToolName(command);
        var killed = 0;
        foreach (var info in _tools.Values.Where(t => string.Equals(t.ToolName, toolName, StringComparison.Ordinal)
                     && (sessionId is null || string.Equals(t.SessionId, sessionId, StringComparison.Ordinal))
                     && (agentId is null || string.Equals(t.AgentId, agentId, StringComparison.Ordinal))).ToList()) {
            if (TryKillProcess(info))
                killed++;
        }
        return killed;
    }

    /// <summary>
    /// 标记"主代理显式停止" — 由后台任务取消入口调用（ADR 0172 观测）
    /// <para>
    /// 先从 map 摘除条目再计数，否则进程随后退出时 <see cref="Unregister"/> 会把它记成
    /// "选择继续等"，同一件事被数两次且语义相反。
    /// </para>
    /// </summary>
    /// <param name="backgroundTaskId">后台任务 ID（转到后台时回填的那个）</param>
    /// <returns>命中条目返回 true</returns>
    public bool MarkExplicitStop(string backgroundTaskId) {
        if (string.IsNullOrEmpty(backgroundTaskId))
            return false;

        foreach (var kvp in _tools) {
            if (!string.Equals(kvp.Value.BackgroundTaskId, backgroundTaskId, StringComparison.Ordinal))
                continue;
            if (!_tools.TryRemove(kvp.Key, out _))
                continue;
            BackgroundEventMetrics.RecordDecidedStop();
            return true;
        }
        return false;
    }

    /// <summary>构造工具注册名 — 统一命名格式，供注册方和查找方共用</summary>
    public static string BuildToolName(string command) =>
        $"bash:{command[..Math.Min(50, command.Length)]}";

    /// <summary>
    /// 回填后台任务句柄 — 命令转后台后调用，使"到期待决"事件能带上可直接兑换的终止句柄（ADR 0172）
    /// </summary>
    /// <param name="keyOrToolName">实例键或工具名</param>
    /// <param name="backgroundTaskId">后台任务 ID</param>
    /// <returns>回填成功返回 true；条目不存在返回 false</returns>
    public bool TrySetBackgroundTaskId(string keyOrToolName, string backgroundTaskId) {
        for (var attempt = 0; attempt < 3; attempt++) {
            var info = Get(keyOrToolName);
            if (info is null) return false;

            var updated = info with { BackgroundTaskId = backgroundTaskId };
            if (_tools.TryUpdate(info.Key, updated, info)) {
                _logger?.LogDebug("[SessionToolMap] 回填后台句柄 {Name} -> {TaskId}", updated.ToolName, backgroundTaskId);
                return true;
            }
        }
        return false;
    }

    /// <summary>杀死指定子代理的所有工具子进程 — 子代理崩溃时调用（ADR 0152 双向绑定）</summary>
    public int KillByAgent(string agentId) {
        var tools = GetByAgent(agentId);
        var killed = 0;
        foreach (var info in tools) {
            if (TryKillProcess(info))
                killed++;
        }
        return killed;
    }

    /// <summary>杀死所有工具子进程 — session 结束时调用（兜底）</summary>
    public int KillAll() {
        var killed = 0;
        foreach (var kvp in _tools) {
            if (TryKillProcess(kvp.Value))
                killed++;
        }
        _tools.Clear();
        return killed;
    }

    /// <summary>
    /// 检查超时工具 — 返回需要警报和需要杀死的工具列表（定时器调用）
    /// <para>告警只在阈值首次越过时返回一次：命中即原子写回 <see cref="ToolLifecycleInfo.WarnedAt"/>，
    /// 并发多次调用也只有一个能取到该条（ADR 0171 修重复投递）。</para>
    /// </summary>
    public SessionToolTimeouts CheckTimeouts(DateTime now) {
        var toWarn = new List<ToolLifecycleInfo>();
        var toKill = new List<ToolLifecycleInfo>();

        foreach (var kvp in _tools) {
            var info = kvp.Value;
            if (info.ShouldKill(now)) {
                // 到期事件只投递一次（ADR 0172）— 否则每个 5s tick 都会重复推同一件事
                if (info.KillNotifiedAt is not null)
                    continue;

                var notified = info with { KillNotifiedAt = now };
                if (_tools.TryUpdate(info.Key, notified, info)) {
                    toKill.Add(notified);
                    BackgroundEventMetrics.RecordExpiredPrompted();
                }
                continue;
            }
            if (!info.ShouldWarn(now) || info.WarnedAt is not null)
                continue;

            var marked = info with { WarnedAt = now };
            if (_tools.TryUpdate(info.Key, marked, info))
                toWarn.Add(marked);
        }

        return new SessionToolTimeouts(toWarn, toKill);
    }

    private CancellationTokenSource? _monitoringCts;
    private Task? _monitoringTask;

    /// <summary>启动后台监控 — 定期检查超时工具，到达告警阈值即投递事件（ADR 0152 + ADR 0153）</summary>
    /// <remarks>
    /// ADR 0172: 到期只提示主代理，不执行处决。只有超过 <see cref="HardLimit"/>（默认 30 分钟）仍无人决策时才强制终止，
    /// 且终止前先投递事件，避免"杀→重跑→再杀"的空转。
    /// </remarks>
    /// <param name="notifier">工具超时通知器（null=不通知，仅硬上限兜底）</param>
    /// <param name="checkInterval">检查间隔（默认 5s）</param>
    /// <param name="ct">取消令牌</param>
    public void StartMonitoring(IToolTimeoutNotifier? notifier = null, TimeSpan? checkInterval = null, CancellationToken ct = default) {
        _monitoringCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var interval = checkInterval ?? TimeSpan.FromSeconds(5);

        _monitoringTask = Task.Run(async () => {
            while (!_monitoringCts.Token.IsCancellationRequested) {
                try {
                    await Task.Delay(interval, _monitoringCts.Token).ConfigureAwait(false);
                    var now = DateTime.UtcNow;
                    var (toWarn, toKill) = CheckTimeouts(now);
                    foreach (var info in toWarn)
                        await NotifyWarningAsync(notifier, info, now).ConfigureAwait(false);
                    foreach (var info in toKill)
                        await NotifyKillAsync(notifier, info, now).ConfigureAwait(false);

                    // 到期不执刑：越硬上限也先问一次（二段确认），宽限期过后仍无人决策才兜底终止
                    var (toHardWarn, toHardKill) = CheckHardLimits(now);
                    foreach (var info in toHardWarn)
                        await NotifyHardLimitAsync(notifier, info, now).ConfigureAwait(false);
                    foreach (var info in toHardKill) {
                        BackgroundEventMetrics.RecordHardKilled();
                        TryKillProcess(info);
                    }
                } catch (OperationCanceledException) {
                    break;
                } catch (Exception ex) {
                    _logger?.LogWarning(ex, "[SessionToolMap] 监控循环异常");
                }
            }
        }, _monitoringCts.Token);
    }

    /// <summary>
    /// 硬上限 — 到期后长时间无人决策才执行的兜底终止线（ADR 0172，默认 30 分钟）
    /// </summary>
    public TimeSpan HardLimit { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// 硬上限二次确认宽限期 — 发出"即将兜底终止"后再给主代理这段时间做决定（ADR 0172）
    /// </summary>
    public TimeSpan GracePeriod { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// 实际硬上限截止时刻 — 续期过的条目用自身 <see cref="ToolLifecycleInfo.HardDeadline"/>，否则按全局上限推算
    /// </summary>
    /// <param name="info">生命周期条目</param>
    /// <returns>截止时刻（UTC）</returns>
    public DateTime EffectiveHardDeadline(ToolLifecycleInfo info) =>
        info.HardDeadline ?? info.StartTime + HardLimit;

    /// <summary>
    /// 给正在跑的工具续期 — 主代理看完"到期待决"后显式延长，避免重跑（ADR 0172）
    /// <para>
    /// 续期同时清掉二次确认标记，让下一个硬上限周期仍然会先问一次，而不是直接杀。
    /// </para>
    /// </summary>
    /// <param name="backgroundTaskId">后台任务 ID（转后台后回填的句柄）</param>
    /// <param name="processId">进程 ID（前台未转后台的命令用这个）</param>
    /// <param name="extension">延长时长</param>
    /// <returns>命中并续期返回 true</returns>
    public bool TryExtend(string? backgroundTaskId, int? processId, TimeSpan extension) {
        if (extension <= TimeSpan.Zero)
            return false;

        foreach (var kvp in _tools) {
            var info = kvp.Value;
            var matches = (backgroundTaskId is { Length: > 0 } id && string.Equals(info.BackgroundTaskId, id, StringComparison.Ordinal))
                          || (processId is not null && info.ProcessId == processId.Value);
            if (!matches)
                continue;

            var updated = info with {
                HardDeadline = EffectiveHardDeadline(info) + extension,
                HardWarnedAt = null,
            };
            if (!_tools.TryUpdate(info.Key, updated, info))
                continue;

            _logger?.LogInformation("[SessionToolMap] 工具续期 {Name} +{Minutes}min（新截止 {Deadline:HH:mm:ss}）",
                info.ToolName, (int)extension.TotalMinutes, updated.HardDeadline);
            return true;
        }
        return false;
    }

    /// <summary>
    /// 硬上限二次确认检查 — 首次返回"该提醒"的条目，宽限期过后返回"该终止"的条目（ADR 0172）
    /// <para>
    /// 只有已经发过"到期待决"的条目才进入硬上限流程：没到期的命令不该被硬上限牵扯。
    /// </para>
    /// </summary>
    /// <param name="now">当前时刻（UTC）</param>
    /// <returns>需提醒与需兜底终止的条目</returns>
    public SessionToolHardLimits CheckHardLimits(DateTime now) {
        var toWarn = new List<ToolLifecycleInfo>();
        var toKill = new List<ToolLifecycleInfo>();

        foreach (var kvp in _tools) {
            var info = kvp.Value;
            if (info.KillNotifiedAt is null)
                continue;
            if (now < EffectiveHardDeadline(info))
                continue;

            if (info.HardWarnedAt is null) {
                var marked = info with { HardWarnedAt = now };
                if (_tools.TryUpdate(info.Key, marked, info))
                    toWarn.Add(marked);
                continue;
            }

            if (now - info.HardWarnedAt.Value >= GracePeriod)
                toKill.Add(info);
        }

        return new SessionToolHardLimits(toWarn, toKill);
    }

    private static async Task NotifyWarningAsync(IToolTimeoutNotifier? notifier, ToolLifecycleInfo info, DateTime now) {
        if (notifier is null) return;
        await notifier.NotifyWarningAsync(ToTimeoutInfo(info, now)).ConfigureAwait(false);
    }

    private static async Task NotifyKillAsync(IToolTimeoutNotifier? notifier, ToolLifecycleInfo info, DateTime now) {
        if (notifier is null) return;
        await notifier.NotifyKillAsync(ToTimeoutInfo(info, now)).ConfigureAwait(false);
    }

    private static async Task NotifyHardLimitAsync(IToolTimeoutNotifier? notifier, ToolLifecycleInfo info, DateTime now) {
        if (notifier is null) return;
        await notifier.NotifyHardLimitAsync(ToTimeoutInfo(info, now)).ConfigureAwait(false);
    }

    /// <summary>生命周期条目 → 超时通知信息，随行带出会话与实例身份（ADR 0171 地址）</summary>
    private static ToolTimeoutInfo ToTimeoutInfo(ToolLifecycleInfo info, DateTime now) =>
        new(info.ToolName, info.ProcessId, info.AgentId, now - info.StartTime, info.WarningThreshold, info.KillThreshold) {
            SessionId = info.SessionId,
            InstanceId = info.InstanceId,
            BackgroundTaskId = info.BackgroundTaskId,
            CommandSignature = info.CommandSignature,
        };

    /// <summary>停止后台监控（不等待 — 释放函数禁止超时，ADR 0152）</summary>
    public void StopMonitoring() {
        _monitoringCts?.Cancel();
        _monitoringCts?.Dispose();
        _monitoringCts = null;
    }

    private bool TryKillProcess(ToolLifecycleInfo info) {
        try {
            var process = System.Diagnostics.Process.GetProcessById(info.ProcessId);
            process.Kill(entireProcessTree: true);
            _tools.TryRemove(info.Key, out _);
            _logger?.LogWarning("[SessionToolMap] 杀死工具 {Name} 实例={Instance} PID={Pid} Agent={Agent}",
                info.ToolName, info.InstanceId ?? "-", info.ProcessId, info.AgentId);
            return true;
        } catch (ArgumentException) {
            _tools.TryRemove(info.Key, out _);
            return false;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[SessionToolMap] 杀死工具 {Name} PID={Pid} 失败", info.ToolName, info.ProcessId);
            return false;
        }
    }
}

/// <summary>
/// 超时检查结果 — 需要告警的工具与需要杀死的工具
/// </summary>
/// <param name="ToWarn">超过告警阈值、尚未达到杀死阈值的工具</param>
/// <param name="ToKill">超过杀死阈值、需要终止的工具</param>
public sealed record SessionToolTimeouts(List<ToolLifecycleInfo> ToWarn, List<ToolLifecycleInfo> ToKill);

/// <summary>
/// 硬上限检查结果 — 需二次确认提醒的条目与需兜底终止的条目（ADR 0172）
/// </summary>
/// <param name="ToWarn">刚越过硬上限、需要提醒一次的条目</param>
/// <param name="ToKill">已提醒过且宽限期已过、需要终止的条目</param>
public sealed record SessionToolHardLimits(List<ToolLifecycleInfo> ToWarn, List<ToolLifecycleInfo> ToKill);
