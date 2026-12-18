namespace Core.DependencyInjection;

/// <summary>
/// 会话级常驻看门狗托管服务（ADR 0227）— 启动/停止 <see cref="ToolTaskWatchdogMonitor"/> 后台扫描循环，
/// 并在宿主收尾时按会话调用 <see cref="IToolTaskHost.CancelSession"/> 清理运行任务与残留条目。
/// <para>幂等：CLI 退出可能先走 StopAsync 再走容器 Dispose；重复调用只收尾一次。</para>
/// </summary>
public sealed class ToolTaskWatchdogMonitorHostedService : IHostedService, IDisposable {
    private readonly ToolTaskWatchdogMonitor _monitor;
    private readonly IToolTaskHost _host;
    private readonly ILogger<ToolTaskWatchdogMonitorHostedService>? _logger;
    private int _stopped;

    /// <summary>初始化托管服务。</summary>
    /// <param name="monitor">会话级常驻看门狗监控。</param>
    /// <param name="host">工具任务宿主（收尾时按会话取消并清条目）。</param>
    /// <param name="logger">日志记录器。</param>
    public ToolTaskWatchdogMonitorHostedService(
        ToolTaskWatchdogMonitor monitor,
        IToolTaskHost host,
        ILogger<ToolTaskWatchdogMonitorHostedService>? logger = null) {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _logger = logger;
    }

    /// <summary>应用启动时触发 — 启动看门狗后台扫描循环（功能开关关闭时跳过）。</summary>
    /// <param name="cancellationToken">启动取消令牌。</param>
    public Task StartAsync(CancellationToken cancellationToken) {
        if (!JccFeatureFlags.ToolWatchdogEnabled) {
            Diag.WriteLine("[WATCHDOG] monitor hosted service skipped (feature flag off)");
            return Task.CompletedTask;
        }
        _monitor.Start();
        Diag.WriteLine("[WATCHDOG] monitor hosted service started");
        _logger?.LogInformation("[ToolTaskWatchdog] 常驻看门狗监控托管服务已激活，后台扫描循环运行中");
        return Task.CompletedTask;
    }

    /// <summary>停止时触发 — 停止扫描循环，按会话取消在跑任务并清监控状态（幂等）。</summary>
    /// <param name="cancellationToken">停止取消令牌。</param>
    public async Task StopAsync(CancellationToken cancellationToken) {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
            return;
        await _monitor.StopAsync().ConfigureAwait(false);
        var sessions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var snapshot in _host.List()) {
            if (!string.IsNullOrWhiteSpace(snapshot.SessionId))
                sessions.Add(snapshot.SessionId);
        }
        var cancelled = 0;
        foreach (var sessionId in sessions)
            cancelled += _host.CancelSession(sessionId);
        _monitor.ClearAll();
        Diag.WriteLine($"[WATCHDOG] monitor hosted service stopped sessions={sessions.Count} cancelled={cancelled}");
        if (cancelled > 0)
            _logger?.LogWarning("[ToolTaskWatchdog] 应用退出，按会话清理 {Sessions} 个会话共取消 {Cancelled} 个后台任务", sessions.Count, cancelled);
        else
            _logger?.LogInformation("[ToolTaskWatchdog] 常驻看门狗监控托管服务停止");
    }

    /// <summary>容器释放路径 — 等价 StopAsync，保证未显式停止的宿主也清理任务（幂等）。</summary>
    // style-allow: sync-block — Dispose 是同步释放边界，StopAsync 内部全程 ConfigureAwait(false)，不会死锁
    public void Dispose() => StopAsync(CancellationToken.None).GetAwaiter().GetResult();
}