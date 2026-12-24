namespace Core.Ssh;

/// <summary>
/// SshSessionManager Actor 命令 — Channel 中的消息类型
/// </summary>
public interface ISshCommand;

internal sealed record CreateSessionCmd(SshSessionConfig Config, CancellationToken Ct, TaskCompletionSource<ISshSession> Tcs) : ISshCommand;
internal sealed record DestroySessionCmd(SessionId SessionId, CancellationToken Ct, TaskCompletionSource Tcs) : ISshCommand;
internal sealed record CleanupSessionsCmd(TaskCompletionSource Tcs) : ISshCommand;

/// <summary>
/// SSH 会话管理器 — Actor 化串行处理会话创建、销毁与清理命令，线程独占 _sessions 字典
/// </summary>
public sealed partial class SshSessionManager : ActorBase<ISshCommand, Unit>, ISshSessionManager {

    /// <summary>
    /// 构造会话管理器
    /// </summary>
    /// <param name="fs">文件系统抽象，传递给会话实例用于写入私钥</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="telemetryService">可选遥测服务，用于记录会话操作计数</param>
    public SshSessionManager(IFileSystem fs, ILogger<SshSessionManager>? logger = null, ITelemetryService? telemetryService = null)
        : base() {
        _fs = fs;
        _logger = logger;
        _telemetryService = telemetryService;
    }
    private ImmutableHamT<SessionId, SshSession> _sessions = ImmutableHamT<SessionId, SshSession>.Empty;
    private readonly ConcurrentDictionary<SessionId, IDisposable> _sessionSubscriptions = new();
    private readonly ILogger<SshSessionManager>? _logger;
    private readonly IFileSystem _fs;
    private readonly ITelemetryService? _telemetryService;
    private int _isDisposed;

    /// <summary>子会话连接状态变更时触发，参数携带会话标识与状态信息</summary>
    public event EventHandler<SshSessionStateChangedEventArgs>? SessionStateChanged;


    /// <summary>
    /// 创建新的 SSH 会话 — 通过 Actor 串行处理，订阅其状态变更事件
    /// </summary>
    /// <param name="config">SSH 会话配置</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已创建的 SSH 会话实例</returns>
    public async Task<ISshSession> CreateSessionAsync(
        SshSessionConfig config,
        CancellationToken ct = default) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _isDisposed) != 0, this);
        ArgumentNullException.ThrowIfNull(config);

        var tcs = TcsFactory.Create<ISshSession>();
        Tell(new CreateSessionCmd(config, ct, tcs));
        return await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 按标识获取已存在的会话实例
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <returns>命中时返回会话实例，未命中时返回 null</returns>
    public ISshSession? GetSession(SessionId sessionId) {
        return Volatile.Read(ref _sessions).TryGetValue(sessionId, out var session) ? session : null;
    }

    /// <summary>
    /// 获取所有处于 Connected 状态的活动会话
    /// </summary>
    /// <returns>活动会话集合</returns>
    public IEnumerable<ISshSession> GetActiveSessions() {
        return Volatile.Read(ref _sessions).Values
            .Where(s => s.ConnectionState == SshConnectionState.Connected);
    }

    /// <summary>
    /// 销毁指定会话 — 通过 Actor 串行处理，移除并释放对应会话
    /// </summary>
    /// <param name="sessionId">待销毁会话标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步销毁操作的任务</returns>
    public async Task DestroySessionAsync(
        SessionId sessionId,
        CancellationToken ct = default) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _isDisposed) != 0, this);

        var tcs = TcsFactory.Create();
        Tell(new DestroySessionCmd(sessionId, ct, tcs));
        await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    private void RecordSessionMetrics(string operation, bool isSuccess) =>
        ToolTelemetryHelper.RecordToolCount(_telemetryService, "ssh.session.count", operation, isSuccess, "SSH session operation count");

    private void OnSessionConnectionStateChanged(object? sender, SshConnectionStateChangedEventArgs e) {
        SessionStateChanged?.Invoke(this, new SshSessionStateChangedEventArgs {
            SessionId = e.SessionId,
            NewState = e.NewState,
            PreviousState = e.PreviousState,
            Error = e.Error
        });
    }

    /// <summary>
    /// Actor Consumer — 线程独占 _sessions，串行处理命令，无需锁。
    /// </summary>
    protected override void Handle(ISshCommand command, CancellationToken ct) {
        RegisterInFlight(HandleAsyncImpl(command, ct).AsTask());
    }

    private async ValueTask HandleAsyncImpl(ISshCommand command, CancellationToken ct) {
        switch (command) {
            case CreateSessionCmd cmd: {
                try {
                    var session = new SshSession(cmd.Config, _fs, _logger);
                    ImmutableInterlocked.Update(ref _sessions, d => d.SetItem(session.SessionId, session));
                    _sessionSubscriptions[session.SessionId] = session.SubscribeConnectionStateChanged(OnSessionConnectionStateChanged);

                    _logger?.LogInformation("SSH 会话已创建: {SessionId} -> {Username}@{Host}:{Port}",
                        session.SessionId, cmd.Config.Username, cmd.Config.Host, cmd.Config.Port);

                    RecordSessionMetrics("create", true);
                    cmd.Tcs.TrySetResult(session);
                } catch (Exception ex) { cmd.Tcs.TrySetException(ex); }
                break;
            }

            case DestroySessionCmd cmd: {
                var hadSession = Volatile.Read(ref _sessions).TryGetValue(cmd.SessionId, out var session);
                ImmutableInterlocked.Update(ref _sessions, d => d.Remove(cmd.SessionId));
                if (hadSession && session is not null) {
                    if (_sessionSubscriptions.TryRemove(cmd.SessionId, out var subscription)) {
                        subscription.Dispose();
                    }
                    await session.DisposeAsync().ConfigureAwait(false);
                    _logger?.LogInformation("SSH 会话已销毁: {SessionId}", cmd.SessionId);
                    RecordSessionMetrics("destroy", true);
                }
                cmd.Tcs.TrySetResult();
                break;
            }

            case CleanupSessionsCmd cmd: {
                var sessions = Volatile.Read(ref _sessions).Values.ToList();
                foreach (var session in sessions) {
                    if (_sessionSubscriptions.TryRemove(session.SessionId, out var subscription)) {
                        subscription.Dispose();
                    }
                }

                await Task.WhenAll(sessions.Select(s => s.DisposeAsync().AsTask())).ConfigureAwait(false);

                Volatile.Write(ref _sessions, ImmutableHamT<SessionId, SshSession>.Empty);
                cmd.Tcs.TrySetResult();
                break;
            }
        }
    }

    /// <summary>消费者异常回调 — 记录日志</summary>
    /// <param name="ex">异常对象</param>
    protected override void OnConsumerError(Exception ex) {
        _logger?.LogError(ex, "[SshSessionManager] Actor Consumer 异常");
    }

    /// <summary>
    /// 异步释放资源 — 通过 Actor 串行清理所有会话后释放基类
    /// </summary>
    /// <returns>表示异步释放操作的任务</returns>
    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) {
            return;
        }

        var tcs = TcsFactory.Create();
        Tell(new CleanupSessionsCmd(tcs));
        await tcs.Task.ConfigureAwait(false);
        foreach (var subscription in _sessionSubscriptions.Values) {
            subscription.Dispose();
        }
        _sessionSubscriptions.Clear();
        await base.DisposeAsync().ConfigureAwait(false);
    }
}