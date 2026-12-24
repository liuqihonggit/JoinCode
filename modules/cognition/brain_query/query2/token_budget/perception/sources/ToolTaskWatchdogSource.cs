namespace Core.Query.Perception;

/// <summary>
/// 看门狗感知源（ADR 0227）— 步首投影器：查询内调用共享的 <see cref="ToolTaskWatchdogMonitor"/> 扫描事件，
/// 不重建健康态/票据；旧构造函数保留为自建本地监控实例，兼容独立宿主与单测。
/// </summary>
public sealed class ToolTaskWatchdogSource : IPerceptionSource {
    private readonly ToolTaskWatchdogMonitor? _monitor;

    /// <summary>以会话级常驻监控为后端创建投影源。</summary>
    /// <param name="monitor">看门狗监控实例。</param>
    public ToolTaskWatchdogSource(ToolTaskWatchdogMonitor monitor) {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    }

    /// <summary>
    /// 创建独立看门狗感知源（旧签名兼容；内部创建不启动后台循环的监控实例）。
    /// </summary>
    /// <param name="host">任务宿主（可选；未装配时源不可用）。</param>
    /// <param name="suspectAfter">超过该活跃时长进入 Suspect。</param>
    /// <param name="escalateAfter">超过该活跃时长进入 Escalated。</param>
    /// <param name="now">当前时间提供器（测试可注假时钟；null=UtcNow）。</param>
    /// <param name="systemActuator">系统执行器任务表（可选；shell 任务状态证据）。</param>
    /// <param name="mailbox">代理通知队列（可选；邮箱深度证据与升级通知入队）。</param>
    /// <param name="lockProbe">锁等待探针（可选；未装配时证据写 <c>lock=unknown</c>）。</param>
    /// <param name="networkProbe">网络重连探针（可选；未装配时证据写 <c>network=unknown</c>）。</param>
    /// <param name="recovery">只读任务自动恢复执行器（可选；null 表示只给建议不自动执行）。</param>
    public ToolTaskWatchdogSource(
        IToolTaskHost? host, TimeSpan suspectAfter, TimeSpan escalateAfter,
        Func<DateTimeOffset>? now = null,
        ISystemActuatorRegistry? systemActuator = null,
        IAgentNotificationQueue? mailbox = null,
        ILockWaitProbe? lockProbe = null,
        INetworkReconnectProbe? networkProbe = null,
        ToolTaskRecoveryExecutor? recovery = null) {
        if (host is not null) {
            var options = new ToolTaskWatchdogOptions(
                suspectAfter, escalateAfter,
                FeatureFlagCatalog.GetTimeSpan("PerceptionSession.WatchdogMonitorIntervalMs"),
                EnableAutoRecovery: false,
                Now: now);
            _monitor = new ToolTaskWatchdogMonitor(
                host, options, systemActuator: systemActuator, mailbox: mailbox,
                lockProbe: lockProbe, networkProbe: networkProbe, recovery: recovery);
        }
    }

    /// <inheritdoc />
    public string Name => PerceptionProviderIds.ToolTaskWatchdog;

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.Background;

    /// <inheritdoc />
    public async Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        if (_monitor is null)
            return PerceptionSourceResult.UnavailableResult;

        var events = await _monitor.ScanEventsAsync(cancellationToken).ConfigureAwait(false);
        return new PerceptionSourceResult { Events = events };
    }

    /// <summary>查询某任务的升级票据（诊断/测试）；未升级或已关单返回 null。</summary>
    /// <param name="taskId">任务句柄。</param>
    public ToolTaskEscalationTicket? TryGetTicket(TaskId taskId) => _monitor?.TryGetTicket(taskId);

    /// <summary>显式确认升级票据（用户/AI 选定处置动作后调用）；票据不存在或已确认返回 false。</summary>
    /// <param name="taskId">任务句柄。</param>
    /// <param name="action">确认的处置动作（如 <c>cancel</c> / <c>retry</c> / <c>switch_tool</c>）。</param>
    public bool TryConfirmTicket(TaskId taskId, string action) => _monitor?.TryConfirmTicket(taskId, action) ?? false;
}