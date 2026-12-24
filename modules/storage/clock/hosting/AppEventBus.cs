namespace Core.Hosting;

/// <summary>
/// 应用级事件总线实现 — 基于 ServiceMessageBus 的强类型包装
/// 对齐 Reasonix event.Sink: 将弱类型 ServiceMessage 转换为强类型 AppEvent
/// </summary>
public sealed class AppEventBus : IAppEventBus, IDisposable {
    private readonly ServiceMessageBus _messageBus;
    private readonly IDisposable _messageSubscription;
    private readonly ConcurrentDictionary<ServiceMessageType, ImmutableList<Action<AppEvent>>> _subscribers = new();
    private readonly object _lock = new();
    private readonly ILogger<AppEventBus>? _logger;

    /// <summary>
    /// 构造 AppEventBus — 绑定底层消息总线并订阅其 MessageReceived 事件
    /// </summary>
    /// <param name="messageBus">底层服务消息总线</param>
    /// <param name="logger">可选日志记录器</param>
    public AppEventBus(ServiceMessageBus messageBus, ILogger<AppEventBus>? logger = null) {
        _messageBus = messageBus;
        _logger = logger;
        _messageSubscription = _messageBus.SubscribeMessageReceived(OnMessageReceivedAsync);
    }

    /// <summary>
    /// 发布应用级事件 — 转换为 ServiceMessage 发布到底层总线
    /// </summary>
    public async Task PublishAsync(AppEvent appEvent, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(appEvent);

        var message = ServiceMessage.Create(
            appEvent.Kind.ToValue(),
            appEvent.Sender ?? "AppEventBus",
            new AppEventPayload {
                Kind = appEvent.Kind,
                Detail = appEvent.Detail,
                Data = appEvent.Data,
                SessionId = appEvent.SessionId
            });

        message = message with { Timestamp = appEvent.Timestamp };

        await _messageBus.PublishAsync(message, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 订阅指定类型的事件
    /// </summary>
    public Task<IAsyncDisposable> SubscribeAsync(ServiceMessageType kind, Action<AppEvent> handler, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(handler);
        _subscribers.AddOrUpdate(
            kind,
            _ => ImmutableList.Create(handler),
            (_, existing) => existing.Add(handler));

        var subscription = new AppEventSubscription(() => {
            _subscribers.AddOrUpdate(
                kind,
                _ => ImmutableList<Action<AppEvent>>.Empty,
                (_, existing) => existing.Remove(handler));
        });

        return Task.FromResult<IAsyncDisposable>(subscription);
    }

    /// <summary>
    /// 订阅所有事件
    /// </summary>
    public Task<IAsyncDisposable> SubscribeAllAsync(Action<AppEvent> handler, CancellationToken ct = default) {
        return SubscribeAsync((ServiceMessageType)(-1), handler, ct);
    }

    private Task OnMessageReceivedAsync(ServiceMessage message) {
        if (message.Payload is AppEventPayload payload) {
            var appEvent = new AppEvent {
                Kind = payload.Kind,
                Detail = payload.Detail,
                Data = payload.Data,
                Timestamp = message.Timestamp,
                Sender = message.Sender,
                SessionId = payload.SessionId
            };
            NotifySubscribers(appEvent);
        }
        return Task.CompletedTask;
    }

    private void NotifySubscribers(AppEvent appEvent) {
        if (_subscribers.TryGetValue(appEvent.Kind, out var handlers)) {
            foreach (var handler in handlers) {
                try { handler(appEvent); } catch (Exception ex) { _logger?.LogWarning(ex, "[AppEventBus] 订阅者处理程序失败"); }
            }
        }

        if (_subscribers.TryGetValue((ServiceMessageType)(-1), out var allHandlers)) {
            foreach (var handler in allHandlers) {
                try { handler(appEvent); } catch (Exception ex) { _logger?.LogWarning(ex, "[AppEventBus] SubscribeAll 处理程序失败"); }
            }
        }
    }

    /// <summary>释放 — 取消事件订阅（幂等）</summary>
    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _messageSubscription.Dispose();
    }

    private int _disposed;
}

/// <summary>
/// AppEvent 内部数据负载 — 序列化到 ServiceMessage.Payload
/// </summary>
internal sealed class AppEventPayload {
    /// <summary>获取事件类型。</summary>
    public ServiceMessageType Kind { get; init; }
    /// <summary>获取事件详情。</summary>
    public string? Detail { get; init; }
    /// <summary>获取事件数据。</summary>
    public object? Data { get; init; }
    /// <summary>获取会话标识。</summary>
    public SessionId? SessionId { get; init; }
}

/// <summary>
/// 订阅取消句柄
/// </summary>
internal sealed class AppEventSubscription(Action unsubscribe) : IAsyncDisposable {
    private int _disposed;

    /// <summary>异步释放资源。</summary>
    public ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return default;
        unsubscribe();
        return ValueTask.CompletedTask;
    }
}