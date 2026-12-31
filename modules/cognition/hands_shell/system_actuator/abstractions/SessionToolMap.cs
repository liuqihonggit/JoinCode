namespace Services.SystemActuator;

/// <summary>
/// 工具执行信息 — 记录每个工具（如 bash）的子进程生命周期（ADR 0152 session 级别工具 map）
/// </summary>
/// <param name="ToolName">工具唯一描述名（如 "bash:ls" / "bash:dotnet_build"）</param>
/// <param name="ProcessId">子进程 ID</param>
/// <param name="StartTime">开始时间（UTC）— 仅用于排序与展示，不参与预算判定（ADR 0177）</param>
/// <param name="TimeoutDuration">超时时间（总超时上限）</param>
/// <param name="WarningThreshold">警报时间（到此时异步提示宿主代理"工具执行时间较长"）</param>
/// <param name="KillThreshold">真实杀死时间（到此时强制杀死子进程）</param>
/// <param name="AgentId">启动此工具的子代理 ID（子代理崩溃时杀死其所有工具子进程）</param>
public sealed record ToolLifecycleInfo(
    ToolName ToolName,
    int ProcessId,
    DateTime StartTime,
    TimeSpan TimeoutDuration,
    TimeSpan WarningThreshold,
    TimeSpan KillThreshold,
    AgentId? AgentId = null
) {
    /// <summary>
    /// 工具所属会话 ID — 让监控循环（不在子代理作用域内）也能按会话寻址（ADR 0171）
    /// <para>null 表示未归因：历史调用点、单元测试构造，或工具在无会话作用域内启动。</para>
    /// </summary>
    public SessionId? SessionId { get; init; }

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
    public TaskId? BackgroundTaskId { get; init; }

    /// <summary>
    /// 命令耗时特征键 — 到期待决事件用它去查历史耗时，把"这类命令通常多久"直接写进提示（ADR 0172）
    /// </summary>
    public string? CommandSignature { get; init; }

    /// <summary>
    /// 等待对象的人读主题（DSG058）— 前台进程没有工具参数可查，只能在注册时从命令提取一次；
    /// null 表示未提取，摘要回退工具名（宁多一行，不错误合并）。
    /// </summary>
    public string? Subject { get; init; }

    /// <summary>
    /// 等待对象的目标键（DSG058）— 同命令多路等待共享同一个键，摘要据此合并成一行；
    /// null 表示提取失败，该条目单独成行。
    /// </summary>
    public string? WaitKey { get; init; }

    /// <summary>
    /// 注册时的原始命令（DSG059）— 摘要用它判断"这条进程是不是编译"，编译身份由编译队列承载，
    /// 避免同一进程在摘要里既出现"队列 b-0001"又出现"PID 1234"两行。
    /// </summary>
    public string? Command { get; init; }

    /// <summary>
    /// 注册时的活跃时长锚点（毫秒）— 条目 elapsed 一律按 <c>clock.Active - 锚点</c> 计算（ADR 0177）
    /// <para>睡眠/休眠期间活跃时钟不推进，因此唤醒后不会凭空产生"已运行 3 小时"。</para>
    /// </summary>
    public long ActiveAnchorMs { get; init; }

    /// <summary>
    /// 硬上限续期增量（活跃时长）— 由主代理显式续期（<c>shell_background_extend</c>）时累加（ADR 0172/0177）
    /// </summary>
    public TimeSpan HardLimitExtension { get; init; }

    /// <summary>
    /// 已发出"即将兜底终止"二次确认时的活跃时刻（毫秒）— 宽限期按活跃时长计，不被睡眠吃掉（ADR 0172/0177）
    /// </summary>
    public long? HardWarnedActiveMs { get; init; }

    /// <summary>
    /// 硬上限提醒是否已确认送达主代理 — 未送达时执行层不得处决，只能重试投递（ADR 0177）
    /// </summary>
    public bool DecisionDelivered { get; init; }

    /// <summary>
    /// 送达回执落库时刻（UTC）— 仅用于展示与排障，不参与预算判定（ADR 0177）
    /// </summary>
    public DateTime? DecisionDeliveredAt { get; init; }

    /// <summary>
    /// 首次进入"已提醒但未送达"状态的活跃时刻（毫秒）— 未送达兜底窗口从这里起算（ADR 0177）
    /// <para>送达后清空：窗口只用来衡量"这条消息到底有没有人可能收到"，而不是"提醒发了多久"。</para>
    /// </summary>
    public long? UndeliveredSinceActiveMs { get; init; }

    /// <summary>map 内部索引键 — 有实例键用实例键，否则退化为工具名</summary>
    public string Key => InstanceId ?? ToolName.Value;

    /// <summary>是否到达警报时间（按活跃时长判定，睡眠不计入）</summary>
    public bool ShouldWarn(TimeSpan active) => active >= WarningThreshold;

    /// <summary>是否到达杀死阈值（按活跃时长判定，睡眠不计入）</summary>
    public bool ShouldKill(TimeSpan active) => active >= KillThreshold;

    /// <summary>是否已超时（按活跃时长判定，睡眠不计入）</summary>
    public bool IsTimedOut(TimeSpan active) => active >= TimeoutDuration;
}

/// <summary>
/// session 级别工具生命周期 map — 每个会话持有，管理所有工具子进程的生命周期（ADR 0152）
/// </summary>
public sealed class SessionToolMap : IToolLifecycleKiller {
    private readonly ConcurrentDictionary<string, ToolLifecycleInfo> _tools = new(StringComparer.Ordinal);
    private readonly ILogger? _logger;
    private readonly IActiveRuntimeClock _clock;

    /// <summary>该 map 使用的活跃时钟 — 供命令上下文按活跃时长重排自身超时预算（ADR 0177）</summary>
    public IActiveRuntimeClock Clock => _clock;

    /// <summary>构造函数 — 注入可选日志记录器与活跃时钟。</summary>
    /// <param name="logger">日志记录器（可选）。</param>
    /// <param name="clock">活跃时钟（可选；null=进程内新建，测试可注入假时钟）。</param>
    public SessionToolMap(ILogger? logger = null, IActiveRuntimeClock? clock = null) {
        _logger = logger;
        _clock = clock ?? new ActiveRuntimeClock();
    }

    /// <summary>注册工具执行信息 — 同时把当前活跃读数写成条目锚点（ADR 0177）</summary>
    public void Register(ToolLifecycleInfo info) {
        var anchored = info with { ActiveAnchorMs = (long)_clock.Active.TotalMilliseconds };
        _tools[anchored.Key] = anchored;
        _logger?.LogDebug("[SessionToolMap] 注册工具 {Name} 实例={Instance} PID={Pid} Agent={Agent} Session={Session}",
            anchored.ToolName, anchored.InstanceId ?? "-", anchored.ProcessId, anchored.AgentId, anchored.SessionId.HasValue ? anchored.SessionId.Value.Value : "-");
    }

    /// <summary>
    /// 条目活跃时长 — 所有阈值判定的唯一口径（ADR 0177）
    /// </summary>
    /// <param name="info">生命周期条目</param>
    /// <returns>注册至今的活跃时长；时钟未推进时为零</returns>
    public TimeSpan ActiveElapsed(ToolLifecycleInfo info) {
        var elapsed = _clock.Active - TimeSpan.FromMilliseconds(info.ActiveAnchorMs);
        return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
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
    private ToolLifecycleInfo? FindByToolName(string toolName) {
        if (!ToolName.TryParse(toolName, out var parsed))
            return null;
        return _tools.Values
            .Where(t => t.ToolName == parsed)
            .OrderBy(t => t.StartTime)
            .FirstOrDefault();
    }

    /// <summary>获取所有工具</summary>
    public IReadOnlyDictionary<string, ToolLifecycleInfo> GetAll() => _tools;

    /// <summary>获取指定子代理的所有工具</summary>
    public IReadOnlyList<ToolLifecycleInfo> GetByAgent(AgentId agentId) =>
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
    public int KillByCommand(CommandLine command, SessionId? sessionId = null, AgentId? agentId = null) {
        var toolName = BuildToolName(command);
        var killed = 0;
        foreach (var info in _tools.Values.Where(t => t.ToolName == toolName
                     && (sessionId is null || t.SessionId == sessionId)
                     && (agentId is null || t.AgentId == agentId)).ToList()) {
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
    public bool MarkExplicitStop(TaskId backgroundTaskId) {
        if (backgroundTaskId.IsEmpty)
            return false;

        foreach (var kvp in _tools) {
            if (kvp.Value.BackgroundTaskId != backgroundTaskId)
                continue;
            if (!_tools.TryRemove(kvp.Key, out _))
                continue;
            BackgroundEventMetrics.RecordDecidedStop();
            return true;
        }
        return false;
    }

    /// <summary>
    /// 用户在前台直接掐死一个 shell 任务（面板停止按钮）— 按实例键定位并杀进程树（ADR 0177 需求⑥）
    /// <para>
    /// 与 <see cref="MarkExplicitStop"/> 分工：那个按后台任务 ID（模型转后台的句柄）记账，
    /// 这个按面板行句柄动手。计数走 <c>user_cancelled</c> 而不是 <c>decided_stop</c> ——
    /// 是用户点的，不是主代理决定的，混在一起会让"决策权是否交回主代理"这个指标失真。
    /// </para>
    /// </summary>
    /// <param name="keyOrToolName">实例键或工具名（面板行的 <c>TaskId</c>）</param>
    /// <returns>真的杀掉了返回 true；条目不存在或进程已自行退出返回 false</returns>
    public bool TryStop(string keyOrToolName) {
        if (string.IsNullOrWhiteSpace(keyOrToolName))
            return false;

        var info = Get(keyOrToolName);
        if (info is null)
            return false;

        if (!TryKillProcess(info))
            return false;

        BackgroundEventMetrics.RecordUserCancelled();
        return true;
    }

    /// <summary>
    /// 构造工具注册名 — 统一命名格式，供注册方和查找方共用。
    /// 取原始命令前 50 个字符拼接 <c>bash:</c> 前缀，并将不符合 ToolName 字符集 <c>[A-Za-z0-9_.:-]</c>
    /// 的字符（空格、引号、路径分隔符、非 ASCII 等）逐字符替换为 <c>_</c>，保证结果始终是合法 ToolName。
    /// </summary>
    public static ToolName BuildToolName(CommandLine command) {
        var text = command.Value;
        var take = Math.Min(50, text.Length);
        var builder = new StringBuilder("bash:", 5 + take);
        for (var i = 0; i < take; i++) {
            var c = text[i];
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or ':' or '-' ? c : '_');
        }
        return ToolName.Parse(builder.ToString());
    }

    /// <summary>
    /// 回填后台任务句柄 — 命令转后台后调用，使"到期待决"事件能带上可直接兑换的终止句柄（ADR 0172）
    /// </summary>
    /// <param name="keyOrToolName">实例键或工具名</param>
    /// <param name="backgroundTaskId">后台任务 ID</param>
    /// <returns>回填成功返回 true；条目不存在返回 false</returns>
    public bool TrySetBackgroundTaskId(string keyOrToolName, TaskId backgroundTaskId) {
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
    public int KillByAgent(AgentId agentId) {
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
    public SessionToolTimeouts CheckTimeouts() {
        var toWarn = new List<ToolLifecycleInfo>();
        var toKill = new List<ToolLifecycleInfo>();
        var nowWall = DateTime.UtcNow;

        foreach (var kvp in _tools) {
            var info = kvp.Value;
            var elapsed = ActiveElapsed(info);
            if (info.ShouldKill(elapsed)) {
                // 到期事件只投递一次（ADR 0172）— 否则每个 5s tick 都会重复推同一件事
                if (info.KillNotifiedAt is not null)
                    continue;

                var notified = info with { KillNotifiedAt = nowWall };
                if (_tools.TryUpdate(info.Key, notified, info)) {
                    toKill.Add(notified);
                    BackgroundEventMetrics.RecordExpiredPrompted();
                }
                continue;
            }
            if (!info.ShouldWarn(elapsed) || info.WarnedAt is not null)
                continue;

            var marked = info with { WarnedAt = nowWall };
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
        var interval = checkInterval ?? FeatureFlagCatalog.GetTimeSpan("SessionToolMap.DurationMs");

        _monitoringTask = Task.Run(async () => {
            while (!_monitoringCts.Token.IsCancellationRequested) {
                try {
                    await Task.Delay(interval, _monitoringCts.Token).ConfigureAwait(false);
                    var gap = _clock.Advance(interval);
                    if (gap > TimeSpan.Zero) {
                        _logger?.LogInformation(
                            "[SessionToolMap] 检测到时间缺口 {Gap}s（睡眠/休眠/时钟跳变），本次不计入活跃预算",
                            (int)gap.TotalSeconds);
                        // ADR 0177: 把"旧墙钟口径本会误报到期的任务数"记下来 —— 这是保护生效的客观证据
                        BackgroundEventMetrics.RecordSuspendGap();
                        var reaped = ReapDeadProcesses().Count;
                        if (reaped > 0)
                            _logger?.LogInformation("[SessionToolMap] 睡眠恢复对账：注销 {Count} 个睡眠期间已退出的进程", reaped);
                        var suppressed = CountWallOnlyExpiries();
                        if (suppressed > 0)
                            BackgroundEventMetrics.RecordExpiredSuppressedBySuspend(suppressed);
                    }

                    var (toWarn, toKill) = CheckTimeouts();
                    foreach (var info in toWarn)
                        await NotifyWarningAsync(notifier, info).ConfigureAwait(false);
                    foreach (var info in toKill)
                        await NotifyKillAsync(notifier, info).ConfigureAwait(false);

                    // 到期不执刑：越硬上限也先问一次（二段确认），宽限期过后仍无人决策才兜底终止
                    var (toHardWarn, toHardKill, toHardKillUndelivered) = CheckHardLimits();
                    foreach (var info in toHardWarn) {
                        var receipt = await NotifyHardLimitAsync(notifier, info).ConfigureAwait(false);
                        // ADR 0177: 只有确认送达主代理，宽限期结束才允许兜底处决
                        MarkHardLimitDelivery(info, receipt);
                    }
                    foreach (var info in toHardKill) {
                        BackgroundEventMetrics.RecordHardKilled();
                        TryKillProcess(info);
                    }
                    foreach (var info in toHardKillUndelivered) {
                        // 这条路径是"决策权交不出去"的兜底：计数独立，便于在诊断里把它与正常的宽限后处决分开
                        BackgroundEventMetrics.RecordHardKilled();
                        BackgroundEventMetrics.RecordHardKilledUndelivered();
                        _logger?.LogWarning(
                            "[SessionToolMap] 硬上限提醒在 {Window} 活跃时长内未能送达任何决策方，按资源兜底终止 {Name} 实例={Instance} PID={Pid} 会话={Session}（ADR 0177）",
                            (int)UndeliveredFallback.TotalMinutes, info.ToolName, info.InstanceId ?? "-", info.ProcessId, info.SessionId.HasValue ? info.SessionId.Value.Value : "-");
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
    /// 死进程对账 — 注销已在系统中退出的工具进程（ADR 0177 / ADR 0217）。
    /// <para>
    /// 睡眠恢复时以零宽限调用；感知轮询传入活跃宽限，避免与正常 Unregister 的收尾竞态。
    /// 返回被摘除的条目，供感知层生成“进程已退出但登记仍在”的必达事件。
    /// </para>
    /// </summary>
    /// <param name="minAge">最小活跃时长宽限；零表示不设宽限。</param>
    /// <returns>被摘除的条目。</returns>
    public IReadOnlyList<ToolLifecycleInfo> ReapDeadProcesses(TimeSpan minAge = default) {
        var removed = new List<ToolLifecycleInfo>();
        foreach (var kvp in _tools) {
            var info = kvp.Value;
            if (info.ProcessId <= 0)
                continue;
            if (minAge > TimeSpan.Zero && ActiveElapsed(info) < minAge)
                continue;

            var dead = false;
            try {
                using var process = System.Diagnostics.Process.GetProcessById(info.ProcessId);
                dead = process.HasExited;
            } catch (ArgumentException) {
                dead = true;
            } catch (InvalidOperationException) {
                dead = true;
            }

            if (dead && _tools.TryRemove(kvp.Key, out var removedInfo))
                removed.Add(removedInfo);
        }
        return removed;
    }

    /// <summary>
    /// 统计"墙钟已越过杀死阈值、但活跃时长还没到"的任务数 — 只用于指标，不参与判定（ADR 0177）
    /// <para>这些任务在旧实现里会在唤醒首 tick 被误判到期；计数用于证明活跃口径确实挡下了它们。</para>
    /// </summary>
    /// <returns>被睡眠保护的任务数</returns>
    private int CountWallOnlyExpiries() {
        var now = DateTime.UtcNow;
        var count = 0;
        foreach (var info in _tools.Values) {
            if (now - info.StartTime >= info.KillThreshold && ActiveElapsed(info) < info.KillThreshold)
                count++;
        }
        return count;
    }

    /// <summary>
    /// 硬上限 — 到期后长时间无人决策才执行的兜底终止线（ADR 0172，默认 30 分钟）
    /// <para>ADR 0177：单位是"活跃时长"，睡眠/休眠不消耗这条线。</para>
    /// </summary>
    public TimeSpan HardLimit { get; set; } = FeatureFlagCatalog.GetTimeSpan("SessionToolMap.HardLimitMs");

    /// <summary>
    /// 硬上限二次确认宽限期 — 发出"即将兜底终止"后再给主代理这段时间做决定（ADR 0172）
    /// <para>ADR 0177：单位是"活跃时长"，睡眠不替主代理消耗决策窗口。</para>
    /// </summary>
    public TimeSpan GracePeriod { get; set; } = FeatureFlagCatalog.GetTimeSpan("SessionToolMap.GracePeriodMs");

    /// <summary>
    /// 未送达兜底窗口 — 硬上限提醒连续这么久（活跃时长）都送不出去，就按资源兜底终止（ADR 0177）
    /// <para>
    /// 这一条存在的原因：`DecisionDelivered=false` 时"绝不静默处决"若没有上界，会话已关闭、
    /// 唤醒目标不存在、通知器缺失这三种情况下，进程会一直跑到机器重启 —— 防卡死的设计反过来成了卡死来源。
    /// </para>
    /// <para>
    /// 它不是"静默处决"：进入这条路径前已经按宽限期重投过 N 次，终止那一刻还会写 warning 日志并单独计数
    /// （<c>hard_killed_undelivered</c>），让"通道坏了"与"主代理选择继续等"在事后能分开。
    /// </para>
    /// </summary>
    public TimeSpan UndeliveredFallback { get; set; } = FeatureFlagCatalog.GetTimeSpan("SessionToolMap.UndeliveredFallbackMs");

    /// <summary>
    /// 实际硬上限（活跃时长）— 全局上限 + 条目自身的续期增量（ADR 0172/0177）
    /// </summary>
    /// <param name="info">生命周期条目</param>
    /// <returns>活跃时长上限</returns>
    public TimeSpan EffectiveHardLimit(ToolLifecycleInfo info) =>
        HardLimit + info.HardLimitExtension;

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
    public bool TryExtend(TaskId? backgroundTaskId, int? processId, TimeSpan extension) {
        if (extension <= TimeSpan.Zero)
            return false;

        foreach (var kvp in _tools) {
            var info = kvp.Value;
            var matches = (backgroundTaskId is { IsEmpty: false } id && info.BackgroundTaskId == id)
                          || (processId is not null && info.ProcessId == processId.Value);
            if (!matches)
                continue;

            var updated = info with {
                HardLimitExtension = info.HardLimitExtension + extension,
                HardWarnedActiveMs = null,
                DecisionDelivered = false,
                DecisionDeliveredAt = null,
                UndeliveredSinceActiveMs = null,
            };
            if (!_tools.TryUpdate(info.Key, updated, info))
                continue;

            _logger?.LogInformation("[SessionToolMap] 工具续期 {Name} +{Minutes}min（新活跃上限 {Limit}min）",
                info.ToolName, (int)extension.TotalMinutes, (int)EffectiveHardLimit(updated).TotalMinutes);
            return true;
        }
        return false;
    }

    /// <summary>
    /// 硬上限二次确认检查 — 首次返回"该提醒"的条目，宽限期过后返回"该终止"的条目（ADR 0172）
    /// <para>
    /// 只有已经发过"到期待决"的条目才进入硬上限流程：没到期的命令不该被硬上限牵扯。
    /// </para>
    /// <para>ADR 0177：跨越判定与宽限期都按活跃时长，睡眠不产生"刚醒就该杀"。</para>
    /// <para>ADR 0177：只有 <see cref="ToolLifecycleInfo.DecisionDelivered"/> 为 true 的条目才进入终止分支；
    /// 未送达时按宽限期重试投递，但重试总量受 <see cref="UndeliveredFallback"/> 约束 —— 通道彻底坏掉时
    /// 仍然要有资源上界，否则"绝不静默处决"会变成"永不处决"。</para>
    /// </summary>
    /// <returns>需提醒、需兜底终止（已送达）、需兜底终止（未送达）的条目</returns>
    public SessionToolHardLimits CheckHardLimits() {
        var toWarn = new List<ToolLifecycleInfo>();
        var toKill = new List<ToolLifecycleInfo>();
        var toKillUndelivered = new List<ToolLifecycleInfo>();
        var active = _clock.Active;

        foreach (var kvp in _tools) {
            var info = kvp.Value;
            if (info.KillNotifiedAt is null)
                continue;
            if (ActiveElapsed(info) < EffectiveHardLimit(info))
                continue;

            if (info.HardWarnedActiveMs is null) {
                var marked = info with {
                    HardWarnedActiveMs = (long)active.TotalMilliseconds,
                    DecisionDelivered = false,
                    UndeliveredSinceActiveMs = (long)active.TotalMilliseconds,
                };
                if (_tools.TryUpdate(info.Key, marked, info))
                    toWarn.Add(marked);
                continue;
            }

            var sinceWarn = active - TimeSpan.FromMilliseconds(info.HardWarnedActiveMs.Value);

            // 未确认送达：先按宽限期重投；累计超过兜底窗口则交资源兜底（不是静默处决，见 UndeliveredFallback）
            if (!info.DecisionDelivered) {
                if (UndeliveredElapsed(info, active) >= UndeliveredFallback) {
                    toKillUndelivered.Add(info);
                    continue;
                }
                RetryHardWarn(info, sinceWarn, active, toWarn);
                continue;
            }

            if (sinceWarn >= GracePeriod)
                toKill.Add(info);
        }

        return new SessionToolHardLimits(toWarn, toKill, toKillUndelivered);
    }

    /// <summary>
    /// 未送达已持续的活跃时长 — 没有起点时（旧条目/首次调用）视为刚开始，返回零（ADR 0177）
    /// </summary>
    /// <param name="info">硬上限到期的条目</param>
    /// <param name="active">当前活跃读数</param>
    /// <returns>未送达持续时长</returns>
    private static TimeSpan UndeliveredElapsed(ToolLifecycleInfo info, TimeSpan active) {
        if (info.UndeliveredSinceActiveMs is not { } since)
            return TimeSpan.Zero;
        var elapsed = active - TimeSpan.FromMilliseconds(since);
        return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
    }

    /// <summary>
    /// 未送达时按宽限期重排一次投递 — 每过一个活跃宽限期重试一次，避免每 5s tick 刷屏（ADR 0177）
    /// </summary>
    /// <param name="info">硬上限到期的条目</param>
    /// <param name="sinceWarn">距上次提醒的活跃时长</param>
    /// <param name="active">当前活跃读数</param>
    /// <param name="toWarn">待投递列表</param>
    private void RetryHardWarn(ToolLifecycleInfo info, TimeSpan sinceWarn, TimeSpan active, List<ToolLifecycleInfo> toWarn) {
        if (sinceWarn < GracePeriod)
            return;

        var retry = info with { HardWarnedActiveMs = (long)active.TotalMilliseconds };
        if (_tools.TryUpdate(info.Key, retry, info))
            toWarn.Add(retry);
    }

    /// <summary>
    /// 回填硬上限提醒的送达回执 — 未送达的条目不会被处决（ADR 0177）
    /// </summary>
    /// <param name="info">刚进入 toWarn 的条目</param>
    /// <param name="receipt">通知器返回的送达回执</param>
    public void MarkHardLimitDelivery(ToolLifecycleInfo info, ToolNoticeReceipt receipt) {
        var delivered = receipt == ToolNoticeReceipt.Delivered;
        var updated = info with {
            DecisionDelivered = delivered,
            DecisionDeliveredAt = delivered ? DateTime.UtcNow : info.DecisionDeliveredAt,
            // 送达即停止累计未送达窗口：之后不会再有"通道坏了"的判断
            UndeliveredSinceActiveMs = delivered ? null : info.UndeliveredSinceActiveMs,
        };
        if (_tools.TryUpdate(info.Key, updated, info)) {
            _logger?.LogInformation("[SessionToolMap] 硬上限提醒送达回执 {Receipt}: {Name} 实例={Instance} PID={Pid}",
                receipt, info.ToolName, info.InstanceId ?? "-", info.ProcessId);
        }
    }

    private async Task NotifyWarningAsync(IToolTimeoutNotifier? notifier, ToolLifecycleInfo info) {
        if (notifier is null) return;
        await notifier.NotifyWarningAsync(ToTimeoutInfo(info)).ConfigureAwait(false);
    }

    private async Task NotifyKillAsync(IToolTimeoutNotifier? notifier, ToolLifecycleInfo info) {
        if (notifier is null) return;
        await notifier.NotifyKillAsync(ToTimeoutInfo(info)).ConfigureAwait(false);
    }

    private async Task<ToolNoticeReceipt> NotifyHardLimitAsync(IToolTimeoutNotifier? notifier, ToolLifecycleInfo info) {
        if (notifier is null) return ToolNoticeReceipt.Undeliverable;
        return await notifier.NotifyHardLimitAsync(ToTimeoutInfo(info)).ConfigureAwait(false);
    }

    /// <summary>生命周期条目 → 超时通知信息，随行带出会话、实例身份与挂起时长（ADR 0171/0177）</summary>
    private ToolTimeoutInfo ToTimeoutInfo(ToolLifecycleInfo info) {
        var active = ActiveElapsed(info);
        var wall = DateTime.UtcNow - info.StartTime;
        var suspended = wall > active ? wall - active : TimeSpan.Zero;
        return new(info.ToolName.Value, info.ProcessId, info.AgentId, active, info.WarningThreshold, info.KillThreshold) {
            SessionId = info.SessionId,
            InstanceId = info.InstanceId,
            BackgroundTaskId = info.BackgroundTaskId,
            CommandSignature = info.CommandSignature,
            Suspended = suspended,
        };
    }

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
/// <param name="ToWarn">刚越过硬上限、需要提醒一次的条目（含宽限期后的重投）</param>
/// <param name="ToKill">已提醒、已确认送达且宽限期已过、需要终止的条目</param>
/// <param name="ToKillUndelivered">提醒始终送不出去、已超过未送达兜底窗口、需要按资源终止的条目（ADR 0177）</param>
public sealed record SessionToolHardLimits(
    List<ToolLifecycleInfo> ToWarn,
    List<ToolLifecycleInfo> ToKill,
    List<ToolLifecycleInfo> ToKillUndelivered) {
    /// <summary>兼容两段式构造 — 不需要区分未送达兜底时使用</summary>
    /// <param name="toWarn">需提醒条目</param>
    /// <param name="toKill">需终止条目</param>
    public SessionToolHardLimits(List<ToolLifecycleInfo> toWarn, List<ToolLifecycleInfo> toKill)
        : this(toWarn, toKill, []) { }
}
