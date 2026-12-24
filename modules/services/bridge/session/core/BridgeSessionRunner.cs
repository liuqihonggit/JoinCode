namespace Core.Bridge;

/// <summary>
/// Bridge 会话运行器 - 管理会话生命周期
/// 对标 TS 原版的 sessionRunner.ts 和 createSession.ts
/// </summary>
public sealed partial class BridgeSessionRunner : ServiceEntity {
    private readonly SessionRegistry _registry = new();
    private readonly BridgeSessionFactory _sessionFactory;
    private readonly BridgeSessionConfiguration _configuration;
    private readonly ILogger? _logger;
    private readonly TimeProvider _timeProvider;

    private CancellationTokenSource? _cleanupCts;
    private Task? _cleanupTask;
    private int _asyncDisposed;

    /// <summary>会话状态变更事件</summary>
    public event EventHandler<BridgeSessionStateChangedEventArgs>? SessionStateChanged;

    /// <summary>会话过期事件</summary>
    public event EventHandler<BridgeSessionExpiredEventArgs>? SessionExpired;

    /// <summary>
    /// 构造 BridgeSessionRunner
    /// </summary>
    /// <param name="sessionFactory">会话工厂</param>
    /// <param name="configuration">可选会话配置，默认使用默认配置</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="timeProvider">可选时间提供者，默认系统时间</param>
    public BridgeSessionRunner(
        BridgeSessionFactory sessionFactory,
        BridgeSessionConfiguration? configuration = null,
        ILogger? logger = null,
        TimeProvider? timeProvider = null)
        : base(nameof(BridgeSessionRunner)) {
        _sessionFactory = sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
        _configuration = configuration ?? new BridgeSessionConfiguration();
        _logger = logger;

        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// 启动会话运行器（启动过期清理后台任务）
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    public Task StartAsync(CancellationToken cancellationToken = default) {
        if (_cleanupTask is { IsCompleted: false }) {
            _logger?.LogWarning("[SessionRunner] 会话运行器已在运行");
            return Task.CompletedTask;
        }

        _cleanupCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _cleanupTask = RunCleanupLoopAsync(_cleanupCts.Token);
        _logger?.LogInformation("[SessionRunner] 会话运行器已启动，超时: {Timeout}", _configuration.SessionTimeout);

        return Task.CompletedTask;
    }

    /// <summary>
    /// 停止会话运行器
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task StopAsync(CancellationToken cancellationToken = default) {
        _cleanupCts?.Cancel();

        if (_cleanupTask is not null) {
            try {
                await _cleanupTask.ConfigureAwait(false);
            } catch (OperationCanceledException) {
                // 预期中的取消，忽略
            }
        }

        _cleanupCts?.Dispose();
        _cleanupCts = null;
        _cleanupTask = null;

        _logger?.LogInformation("[SessionRunner] 会话运行器已停止");
    }

    /// <summary>
    /// 创建并启动一个新会话
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <param name="metadata">可选元数据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新创建的会话</returns>
    /// <exception cref="InvalidOperationException">活跃会话数已达上限</exception>
    public Task<BridgeSession> StartSessionAsync(
        ClientId clientId,
        Dictionary<string, string>? metadata = null,
        CancellationToken cancellationToken = default) {
        var activeCount = _registry.CountActive();
        if (activeCount >= _configuration.MaxActiveSessions) {
            throw new InvalidOperationException(
                $"活跃会话数已达上限 ({_configuration.MaxActiveSessions})，无法创建新会话");
        }

        var session = _sessionFactory.Create(clientId, metadata);
        _registry.Add(session);

        _logger?.LogInformation(
            "[SessionRunner] 会话已创建: {SessionId}, 客户端: {ClientId}",
            session.SessionId,
            clientId);

        SessionStateChanged?.Invoke(this, new BridgeSessionStateChangedEventArgs(
            session.SessionId,
            BridgeSessionStatus.Active,
            previousStatus: null));

        return Task.FromResult(session);

    }

    /// <summary>
    /// 优雅地停止一个会话
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <exception cref="KeyNotFoundException">会话不存在</exception>
    public Task StopSessionAsync(SessionId sessionId, CancellationToken cancellationToken = default) {
        if (!_registry.TryGet(sessionId, out var session)) {
            throw new KeyNotFoundException($"[BRG009] 会话不存在: {sessionId}");
        }

        if (!BridgeSessionTransitions.CanStop(session.Status)) {
            _logger?.LogWarning("[SessionRunner] 会话已关闭: {SessionId}", sessionId);
            return Task.CompletedTask;
        }

        var previousStatus = session.Status;
        session.Status = BridgeSessionStatus.Closed;
        session.LastActiveAt = _timeProvider.GetUtcNow();

        if (_registry.IsClientMappedTo(session.ClientId, sessionId))
            _registry.RemoveClientMapping(session.ClientId);

        _logger?.LogInformation("[SessionRunner] 会话已停止: {SessionId}", sessionId);

        SessionStateChanged?.Invoke(this, new BridgeSessionStateChangedEventArgs(
            sessionId,
            BridgeSessionStatus.Closed,
            previousStatus));

        return Task.CompletedTask;

    }

    /// <summary>
    /// 挂起一个会话（暂停但可恢复）
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    public Task SuspendSessionAsync(SessionId sessionId, CancellationToken cancellationToken = default) {
        if (!_registry.TryGet(sessionId, out var session)) {
            throw new KeyNotFoundException($"[BRG010] 会话不存在: {sessionId}");
        }

        if (!BridgeSessionTransitions.CanSuspend(session.Status)) {
            _logger?.LogWarning("[SessionRunner] 无法挂起非活跃/空闲会话: {SessionId}, 状态: {Status}", sessionId, session.Status);
            return Task.CompletedTask;
        }

        var previousStatus = session.Status;
        session.Status = BridgeSessionStatus.Suspended;
        session.LastActiveAt = _timeProvider.GetUtcNow();

        _logger?.LogInformation("[SessionRunner] 会话已挂起: {SessionId}", sessionId);

        SessionStateChanged?.Invoke(this, new BridgeSessionStateChangedEventArgs(
            sessionId,
            BridgeSessionStatus.Suspended,
            previousStatus));

        return Task.CompletedTask;

    }

    /// <summary>
    /// 恢复一个挂起的会话
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    public Task ResumeSessionAsync(SessionId sessionId, CancellationToken cancellationToken = default) {
        if (!_registry.TryGet(sessionId, out var session)) {
            throw new KeyNotFoundException($"[BRG011] 会话不存在: {sessionId}");
        }

        if (!BridgeSessionTransitions.CanResume(session.Status)) {
            _logger?.LogWarning("[SessionRunner] 无法恢复非挂起会话: {SessionId}, 状态: {Status}", sessionId, session.Status);
            return Task.CompletedTask;
        }

        var previousStatus = session.Status;
        session.Status = BridgeSessionStatus.Active;
        session.LastActiveAt = _timeProvider.GetUtcNow();

        _logger?.LogInformation("[SessionRunner] 会话已恢复: {SessionId}", sessionId);

        SessionStateChanged?.Invoke(this, new BridgeSessionStateChangedEventArgs(
            sessionId,
            BridgeSessionStatus.Active,
            previousStatus));

        return Task.CompletedTask;

    }

    /// <summary>
    /// 根据 ID 获取会话
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <returns>会话实例，不存在则返回 null</returns>
    public BridgeSession? GetSession(SessionId sessionId) {
        return _registry.TryGet(sessionId, out var session) ? session : null;
    }

    /// <summary>
    /// 根据客户端 ID 获取会话
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <returns>会话实例，不存在则返回 null</returns>
    public BridgeSession? GetByClientId(ClientId clientId) {
        return _registry.GetByClientId(clientId);
    }

    /// <summary>
    /// 尝试创建会话快照（用于崩溃恢复）
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="snapshot">会话快照</param>
    /// <returns>会话存在返回 true</returns>
    public bool TryCreateSnapshot(SessionId sessionId, [NotNullWhen(true)] out BridgeSessionSnapshot? snapshot) {
        var session = GetSession(sessionId);
        if (session is null) {
            snapshot = null;
            return false;
        }

        snapshot = new BridgeSessionSnapshot {
            SessionId = session.SessionId,
            ClientId = session.ClientId,
            State = session.Status,
            CapturedAt = _timeProvider.GetUtcNow()
        };
        return true;
    }

    /// <summary>
    /// 从快照恢复会话状态
    /// </summary>
    /// <param name="snapshot">会话快照</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>恢复后的会话，会话不存在或不可恢复返回 null</returns>
    public async ValueTask<BridgeSession?> RestoreFromSnapshotAsync(
        BridgeSessionSnapshot snapshot,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(snapshot);

        var session = GetSession(snapshot.SessionId);
        if (session is null) return null;

        if (!BridgeSessionTransitions.CanRestore(session.Status)) {
            return null;
        }

        // 快照记录为活跃但当前挂起 → 恢复
        if (snapshot.State == BridgeSessionStatus.Active && session.Status == BridgeSessionStatus.Suspended) {
            await ResumeSessionAsync(snapshot.SessionId, ct).ConfigureAwait(false);
        } else if (session.Status != snapshot.State) {
            // 状态不一致 → 激活
            var previousStatus = session.Status;
            session.Status = BridgeSessionStatus.Active;
            session.LastActiveAt = _timeProvider.GetUtcNow();

            SessionStateChanged?.Invoke(this, new BridgeSessionStateChangedEventArgs(
                session.SessionId,
                BridgeSessionStatus.Active,
                previousStatus));

        }

        return session;
    }

    /// <summary>
    /// 获取所有活跃会话
    /// </summary>
    /// <returns>活跃会话列表</returns>
    public IReadOnlyList<BridgeSession> GetActiveSessions() {
        return _registry.GetAllSessions()
            .Where(s => s.Status == BridgeSessionStatus.Active)
            .OrderByDescending(s => s.LastActiveAt)
            .ToList();
    }

    /// <summary>
    /// 刷新会话超时时间（Keep-Alive 心跳）
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>刷新是否成功</returns>
    public Task<bool> KeepAliveAsync(SessionId sessionId, CancellationToken cancellationToken = default) {
        if (!_registry.TryGet(sessionId, out var session)) {
            _logger?.LogWarning("[SessionRunner] KeepAlive 失败，会话不存在: {SessionId}", sessionId);
            return Task.FromResult(false);
        }

        if (!BridgeSessionTransitions.CanKeepAlive(session.Status)) {
            _logger?.LogWarning("[SessionRunner] KeepAlive 失败，会话已关闭: {SessionId}", sessionId);
            return Task.FromResult(false);
        }

        var previousStatus = session.Status;
        session.LastActiveAt = _timeProvider.GetUtcNow();
        session.Status = BridgeSessionStatus.Active;

        _logger?.LogDebug("[SessionRunner] KeepAlive 成功: {SessionId}", sessionId);

        if (previousStatus != BridgeSessionStatus.Active) {
            SessionStateChanged?.Invoke(this, new BridgeSessionStateChangedEventArgs(
                sessionId,
                BridgeSessionStatus.Active,
                previousStatus));
        }

        return Task.FromResult(true);

    }

    /// <summary>
    /// 清理过期会话
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>被清理的会话数量</returns>
    public Task<int> CleanupExpiredSessionsAsync(CancellationToken cancellationToken = default) {
        var now = _timeProvider.GetUtcNow();
        var timeout = _configuration.SessionTimeout;
        var expiredSessionIds = _registry.GetAllSessions()
            .Where(s => !BridgeSessionTransitions.IsTerminal(s.Status)
                && now - s.LastActiveAt > timeout)
            .Select(s => s.SessionId)
            .ToList();

        foreach (var sessionId in expiredSessionIds) {
            if (_registry.TryGet(sessionId, out var session)) {
                var previousStatus = session.Status;
                session.Status = BridgeSessionStatus.Closed;
                session.LastActiveAt = now;

                _logger?.LogInformation(
                    "[SessionRunner] 会话已过期并清理: {SessionId}, 空闲时长: {IdleDuration}",
                    sessionId,
                    now - session.LastActiveAt);

                SessionStateChanged?.Invoke(this, new BridgeSessionStateChangedEventArgs(
                    sessionId,
                    BridgeSessionStatus.Closed,
                    previousStatus));

                SessionExpired?.Invoke(this, new BridgeSessionExpiredEventArgs(sessionId, session.ClientId));
            }
        }

        // 移除已关闭的会话
        var closedSessionIds = _registry.GetAllSessions()
            .Where(s => BridgeSessionTransitions.IsTerminal(s.Status))
            .Select(s => s.SessionId)
            .ToList();

        foreach (var sessionId in closedSessionIds) {
            _registry.Remove(sessionId);
        }

        var totalCleaned = expiredSessionIds.Count + closedSessionIds.Count;
        if (totalCleaned > 0) {
            _logger?.LogInformation(
                "[SessionRunner] 清理完成: {ExpiredCount} 个过期, {ClosedCount} 个已关闭移除",
                expiredSessionIds.Count,
                closedSessionIds.Count);
        }

        return Task.FromResult(totalCleaned);

    }

    /// <summary>
    /// 过期清理后台循环
    /// </summary>
    private async Task RunCleanupLoopAsync(CancellationToken cancellationToken) {
        while (!cancellationToken.IsCancellationRequested) {
            try {
                await Task.Delay(_configuration.CleanupInterval, _timeProvider, cancellationToken).ConfigureAwait(false);
                await CleanupExpiredSessionsAsync(cancellationToken).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                break;
            } catch (Exception ex) {
                _logger?.LogError(ex, "[SessionRunner] 清理循环发生错误");
            }
        }
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _asyncDisposed, 1) != 0) {
            return;
        }

        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        Dispose();
    }

    /// <summary>
    /// 释放资源时的清理回调
    /// </summary>
    public override void Dispose() {
        if (_asyncDisposed == 1) return;
        base.Dispose();
    }
}
