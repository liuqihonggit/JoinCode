namespace JoinCode.Transport.Bridge;

/// <summary>
/// v1 传输适配器 — 对齐 TS 端 HybridTransport + createV1ReplTransport
/// 基于 HybridTransport（WS 读 + HTTP POST 写到 Session-Ingress）
///
/// v1 特征:
/// - 读通道: WebSocket（Session-Ingress WS）
/// - 写通道: HTTP POST 到 Session-Ingress /session/{id}/events（通过 SerialBatchEventUploader）
/// - 认证: OAuth Token（refreshHeaders 回调动态刷新）
/// - 序列号: 不使用 SSE 序列号，GetLastSequenceNum() 始终返回 0
/// - reportState/reportMetadata/reportDelivery: no-op
/// - flush: 等待 SerialBatchEventUploader 排空
/// - autoReconnect: 指数退避重连，10 分钟预算
/// - stream_event 缓冲: 100ms 延迟合并
/// - close grace period: 3s 等待优雅关闭
/// </summary>
public sealed class V1ReplBridgeTransport : IReplBridgeTransport {
    private static readonly int BatchFlushIntervalMs = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.BatchFlushIntervalMs"); // yaml默认 100
    private static readonly int CloseGraceMs = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.CloseGraceMs"); // yaml默认 3000
    private static readonly int DefaultBaseReconnectDelayMs = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.DefaultBaseReconnectDelayMs"); // yaml默认 1000
    private static readonly int DefaultMaxReconnectDelayMs = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.DefaultMaxReconnectDelayMs"); // yaml默认 30000
    private static readonly int DefaultReconnectGiveUpMs = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.DefaultReconnectGiveUpMs"); // yaml默认 600_000 // 10 分钟
    private static readonly int SleepDetectionThresholdMs = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.SleepDetectionThresholdMs"); // yaml默认 60000
    private static readonly int PostTimeoutMs = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.PostTimeoutMs"); // yaml默认 15000

    private readonly V1TransportOptions _options;
    private readonly ILogger? _logger;
    private readonly HttpClient _httpClient;
    private readonly WebSocketTransport _wsTransport;
    private readonly SerialBatchEventUploader _uploader;
    private readonly CancellationTokenSource _disposeCts;
    private readonly IDisposable _wsMessageSubscription;
    private readonly IDisposable _wsErrorSubscription;

    // 分组状态（stream_event 缓冲 / 重连 / 回调）
    private readonly StreamEventBuffer _streamBuffer = new();
    private readonly ReconnectState _reconnect = new();
    private readonly CallbackBundle _callbacks = new();

    // 连接状态（跨线程）
    private volatile int _isClosed;
    private volatile int _isConnected;

    /// <summary>stream_event 100ms 合并缓冲与定时器。</summary>
    private sealed class StreamEventBuffer {
        public readonly List<string> Buffer = [];
        public Timer? Timer;
    }

    /// <summary>autoReconnect 状态（指数退避）。</summary>
    private sealed class ReconnectState {
        public int Attempts;
        public long StartTime;
        public long LastAttemptTime;
        public Timer? Timer;
    }

    /// <summary>事件回调集合。</summary>
    private sealed class CallbackBundle {
        public Action<string>? OnData;
        public Action<int?>? OnClose;
        public Action? OnConnect;
        public Action<int, int>? OnBatchDropped;
    }
    private int _disposed;

    /// <summary>因 maxConsecutiveFailures 丢弃的批次计数</summary>
    public int DroppedBatchCount => _uploader.DroppedBatchCount;

    private readonly IClockService _clock;

    /// <summary>
    /// 构造 v1 传输适配器 — private，接收已创建的资源。uploader 在此创建（需要实例方法 OnBatchDropped）。
    /// </summary>
    private V1ReplBridgeTransport(V1TransportOptions options, ILogger? logger, IClockService clock, HttpClient httpClient, WebSocketTransport wsTransport, CancellationTokenSource disposeCts) {
        _options = options;
        _logger = logger;
        _clock = clock;
        _httpClient = httpClient;
        _wsTransport = wsTransport;
        _disposeCts = disposeCts;

        _uploader = new SerialBatchEventUploader(
            _httpClient,
            options.PostEndpoint,
            new SerialBatchUploaderOptions {
                MaxBatchSize = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.BatchSize"),
                MaxQueueSize = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.MaxQueueSize"),
                BaseDelayMs = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.BaseDelayMs"),
                MaxDelayMs = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.MaxDelayMs"),
                JitterMs = FeatureFlagCatalog.GetInt("V1ReplBridgeTransport.JitterMs"),
                MaxConsecutiveFailures = options.MaxConsecutiveFailures,
                OnBatchDropped = OnBatchDropped,
            },
            logger);

        _wsMessageSubscription = _wsTransport.SubscribeMessageReceived(OnWsMessageReceived);
        _wsErrorSubscription = _wsTransport.SubscribeErrorOccurred(OnWsError);
    }

    /// <summary>
    /// 创建 v1 传输适配器 — 工厂方法，逐步创建资源，任一步骤失败时释放已分配资源后重新抛出。
    /// </summary>
    /// <param name="options">v1 传输选项</param>
    /// <param name="logger">日志记录器（可选）</param>
    /// <param name="clock">时钟服务（可选，默认系统时钟）</param>
    public static V1ReplBridgeTransport Create(V1TransportOptions options, ILogger? logger = null, IClockService? clock = null) {
        ArgumentNullException.ThrowIfNull(options);
        var actualClock = clock ?? SystemClockService.Instance;

        HttpClient? httpClient = null;
        WebSocketTransport? wsTransport = null;
        CancellationTokenSource? disposeCts = null;

        try {
            httpClient = new HttpClient { Timeout = TimeSpan.FromMilliseconds(PostTimeoutMs) };
            wsTransport = new WebSocketTransport(options.WebSocketEndpoint, logger);
            disposeCts = new CancellationTokenSource();
            return new V1ReplBridgeTransport(options, logger, actualClock, httpClient, wsTransport, disposeCts);
        } catch {
            httpClient?.Dispose();
            disposeCts?.Dispose();
            throw;
        }
    }

    #region IReplBridgeTransport

    /// <summary>
    /// 写入单条消息 — stream_event 类型走延迟缓冲，其他类型直接入队
    /// </summary>
    /// <param name="message">消息内容</param>
    /// <param name="ct">取消令牌</param>
    public async Task WriteAsync(string message, CancellationToken ct = default) {
        if (_isClosed != 0) return;

        // 对齐 TS 端 HybridTransport.write: stream_event 延迟缓冲
        if (IsStreamEvent(message)) {
            _streamBuffer.Buffer.Add(message);
            if (_streamBuffer.Timer is null) {
                _streamBuffer.Timer = new Timer(
                    _ => {
                        try { FlushStreamEvents(); }
                        catch (Exception ex) { _logger?.LogWarning(ex, "[V1Transport] stream_event flush timer 回调异常"); }
                    },
                    null,
                    BatchFlushIntervalMs,
                    Timeout.Infinite);
            }
            return;
        }

        // 非 stream_event: 先刷出缓冲的 stream_event（保序），再入队当前消息
        var buffered = TakeStreamEvents();
        if (buffered.Count > 0) {
            await _uploader.EnqueueRangeAsync(buffered, ct).ConfigureAwait(false);
        }
        await _uploader.EnqueueAsync(message, ct).ConfigureAwait(false);
        await _uploader.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 批量写入消息 — 先刷出缓冲的 stream_event，再入队当前批次
    /// </summary>
    /// <param name="messages">消息列表</param>
    /// <param name="ct">取消令牌</param>
    public async Task WriteBatchAsync(IReadOnlyList<string> messages, CancellationToken ct = default) {
        if (_isClosed != 0) return;

        // 先刷出缓冲的 stream_event（保序）
        var buffered = TakeStreamEvents();
        if (buffered.Count > 0) {
            await _uploader.EnqueueRangeAsync(buffered, ct).ConfigureAwait(false);
        }

        foreach (var msg in messages) {
            if (_isClosed != 0) break;
            await _uploader.EnqueueAsync(msg, ct).ConfigureAwait(false);
        }

        await _uploader.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>获取连接状态布尔值</summary>
    public bool IsConnectedStatus() => _isConnected != 0;

    /// <summary>获取状态标签字符串（closed/connected/reconnecting/disconnected）</summary>
    public string GetStateLabel() {
        if (_isClosed != 0) return "closed";
        if (_isConnected != 0) return "connected";
        if (_reconnect.Attempts > 0) return "reconnecting";
        return "disconnected";
    }

    /// <summary>设置数据接收回调</summary>
    public void SetOnData(Action<string> callback) => _callbacks.OnData = callback;
    /// <summary>设置关闭回调</summary>
    public void SetOnClose(Action<int?> callback) => _callbacks.OnClose = callback;
    /// <summary>设置连接成功回调</summary>
    public void SetOnConnect(Action callback) => _callbacks.OnConnect = callback;
    /// <summary>设置批次丢弃回调</summary>
    public void SetOnBatchDropped(Action<int, int> callback) => _callbacks.OnBatchDropped = callback;

    /// <summary>启动连接（火并忘，异步建立 WS 连接）</summary>
    public void Connect() {
        _ = ConnectAsync();
    }

    /// <summary>v1 不使用 SSE 序列号，始终返回 0</summary>
    public int GetLastSequenceNum() => 0;

    /// <summary>v1: no-op</summary>
    public Task ReportStateAsync(BridgeSessionActivity state, CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>v1: no-op</summary>
    public Task ReportMetadataAsync(Dictionary<string, JsonElement> metadata, CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>v1: no-op</summary>
    public Task ReportDeliveryAsync(string eventId, string status, CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>排空写队列 — 对齐 TS 端 HybridTransport.flush()</summary>
    public async Task FlushAsync(CancellationToken ct = default) {
        var buffered = TakeStreamEvents();
        if (buffered.Count > 0) {
            await _uploader.EnqueueRangeAsync(buffered, ct).ConfigureAwait(false);
        }
        await _uploader.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 异步释放资源，关闭传输
    /// </summary>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Interlocked.Exchange(ref _isClosed, 1);
        Interlocked.Exchange(ref _isConnected, 0);
        _logger?.LogDebug("[V1Transport] 关闭传输");
        _streamBuffer.Timer?.Dispose();
        _streamBuffer.Timer = null;
        _streamBuffer.Buffer.Clear();
        _reconnect.Timer?.Dispose();
        _reconnect.Timer = null;
        var uploader = _uploader;
        await Task.Run(() => FlushAndCloseUploaderAsync(uploader)).ConfigureAwait(false);
        _disposeCts.CancelAndDisposeSafe(_logger);
        await StopWsAndCloseHttpClientAsync().ConfigureAwait(false);
    }

    private async Task FlushAndCloseUploaderAsync(SerialBatchEventUploader uploader) {
        try {
            using var cts = new CancellationTokenSource(CloseGraceMs);
            await uploader.FlushAsync(cts.Token).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[V1Transport] 优雅关闭 flush 超时");
        } finally {
            uploader.Close();
            uploader.Dispose();
        }
    }

    private async Task StopWsAndCloseHttpClientAsync() {
        _wsMessageSubscription.Dispose();
        _wsErrorSubscription.Dispose();
        try {
            await _wsTransport.StopAsync(_disposeCts.Token).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[V1Transport] Dispose 时 WS stop 失败");
        }
        _httpClient.Dispose();
    }

    #endregion

    #region WS 连接与重连

    private async Task ConnectAsync() {
        try {
            // 刷新 headers — 对齐 TS 端 WebSocketTransport 重连前 refreshHeaders
            RefreshAuthHeaders();

            await _wsTransport.StartAsync(_disposeCts.Token).ConfigureAwait(false);
            Interlocked.Exchange(ref _isConnected, 1);
            _reconnect.Attempts = 0;
            _reconnect.StartTime = 0;
            _reconnect.LastAttemptTime = 0;
            _logger?.LogInformation("[V1Transport] WS 连接已建立");
            _callbacks.OnConnect?.Invoke();
        } catch (Exception ex) {
            _logger?.LogError(ex, "[V1Transport] WS 连接失败");
            HandleConnectionError(null);
        }
    }

    /// <summary>
    /// 处理连接错误 — 对齐 TS 端 WebSocketTransport.handleConnectionError
    /// 永久关闭码不重连；否则指数退避重连，10 分钟预算
    /// </summary>
    private void HandleConnectionError(int? closeCode) {
        Interlocked.Exchange(ref _isConnected, 0);

        // 永久关闭码: 不重连 — 对齐 TS 端 PERMANENT_CLOSE_CODES (1002, 4001, 4003)
        if (IsPermanentCloseCode(closeCode)) {
            _logger?.LogError("[V1Transport] 永久关闭码 {CloseCode}，不重连", closeCode);
            _callbacks.OnClose?.Invoke(closeCode);
            return;
        }

        // 4003 (unauthorized): 尝试刷新 headers — 对齐 TS 端 4003 + refreshHeaders 路径
        if (closeCode == 4003 && _options.RefreshHeaders is not null) {
            var freshHeader = _options.RefreshHeaders();
            if (!ShouldRetryOn4003(closeCode, freshHeader, _options.AuthHeader)) {
                _logger?.LogError("[V1Transport] 4003 且 headers 未变化，不重连");
                _callbacks.OnClose?.Invoke(closeCode);
                return;
            }
            _logger?.LogInformation("[V1Transport] 4003 但 headers 已刷新，将重连");
            // 继续重连流程
        }

        ScheduleReconnect(closeCode);
    }

    /// <summary>指数退避调度重连 — 对齐 TS 端 WebSocketTransport autoReconnect，10 分钟预算。</summary>
    private void ScheduleReconnect(int? closeCode) {
        var now = _clock.GetUtcNowOffset().ToUnixTimeMilliseconds();

        if (_reconnect.StartTime == 0) {
            _reconnect.StartTime = now;
        }

        // 系统休眠检测 — 对齐 TS 端 SLEEP_DETECTION_THRESHOLD_MS
        if (ShouldResetReconnectBudget(_reconnect.LastAttemptTime, now, SleepDetectionThresholdMs)) {
            _logger?.LogInformation("[V1Transport] 检测到系统休眠，重置重连预算");
            _reconnect.StartTime = now;
            _reconnect.Attempts = 0;
        }
        _reconnect.LastAttemptTime = now;

        var elapsed = now - _reconnect.StartTime;
        if (IsReconnectBudgetExhausted(elapsed, DefaultReconnectGiveUpMs)) {
            _logger?.LogError("[V1Transport] 重连预算耗尽（{Elapsed}ms），放弃", elapsed);
            _callbacks.OnClose?.Invoke(closeCode);
            return;
        }

        _reconnect.Attempts++;
        var baseDelay = ComputeReconnectBaseDelay(_reconnect.Attempts, DefaultBaseReconnectDelayMs, DefaultMaxReconnectDelayMs);
        // ±25% 抖动 — 对齐 TS 端
        var jitter = baseDelay * 0.25 * (2.0 * Random.Shared.NextDouble() - 1.0);
        var delay = Math.Max(0, (int)(baseDelay + jitter));

        _logger?.LogInformation(
            "[V1Transport] 将在 {Delay}ms 后重连（第 {Attempt} 次，已过 {Elapsed}ms）",
            delay, _reconnect.Attempts, elapsed);

        _reconnect.Timer?.Dispose();
        _reconnect.Timer = new Timer(
            _ => _ = ReconnectAsync(),
            null,
            delay,
            Timeout.Infinite);
    }

    private async Task ReconnectAsync() {
        if (_isClosed != 0) return;

        try {
            // 重连前刷新 headers — 对齐 TS 端
            RefreshAuthHeaders();

            await _wsTransport.StopAsync(_disposeCts.Token).ConfigureAwait(false);
            await _wsTransport.StartAsync(_disposeCts.Token).ConfigureAwait(false);

            Interlocked.Exchange(ref _isConnected, 1);
            _logger?.LogInformation("[V1Transport] WS 重连成功");
            _callbacks.OnConnect?.Invoke();
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[V1Transport] 重连失败");
            HandleConnectionError(null);
        }
    }

    /// <summary>刷新认证头 — 对齐 TS 端 refreshHeaders 回调</summary>
    private void RefreshAuthHeaders() {
        if (_options.RefreshHeaders is null) return;

        var freshHeader = _options.RefreshHeaders();
        if (freshHeader is not null) {
            _httpClient.DefaultRequestHeaders.Remove("Authorization");
            _httpClient.DefaultRequestHeaders.Add("Authorization", freshHeader);
        }
    }

    #endregion

    #region 纯计算分支(internal static 测试可见)

    /// <summary>
    /// 判断是否为永久关闭码 — 对齐 TS 端 PERMANENT_CLOSE_CODES (1002, 4001)。
    /// 纯函数，给定 closeCode 返回确定性结果。
    /// </summary>
    /// <param name="closeCode">WS 关闭码（null 表示无关闭码）</param>
    /// <returns>true 表示永久关闭不重连；false 表示可重连</returns>
    internal static bool IsPermanentCloseCode(int? closeCode) => closeCode is 1002 or 4001;

    /// <summary>
    /// 判断 4003 (unauthorized) 关闭码是否应重连 — headers 已刷新（与旧值不同）时重连。
    /// 纯函数，对齐 TS 端 4003 + refreshHeaders 路径。
    /// </summary>
    /// <param name="closeCode">WS 关闭码</param>
    /// <param name="freshHeader">刷新后的认证头</param>
    /// <param name="authHeader">当前认证头</param>
    /// <returns>true 表示 headers 已变化应重连；false 表示未变化或非 4003</returns>
    internal static bool ShouldRetryOn4003(int? closeCode, string? freshHeader, string? authHeader)
        => closeCode == 4003 && freshHeader != authHeader;

    /// <summary>
    /// 判断是否应因系统休眠重置重连预算 — 上次重连距今超过阈值视为休眠。
    /// 纯函数，对齐 TS 端 SLEEP_DETECTION_THRESHOLD_MS 检测。
    /// </summary>
    /// <param name="lastReconnectAttemptTime">上次重连尝试时间（unix 毫秒），0 表示从未重连</param>
    /// <param name="now">当前时间（unix 毫秒）</param>
    /// <param name="thresholdMs">休眠检测阈值（毫秒）</param>
    /// <returns>true 表示检测到休眠应重置预算；false 表示未休眠或从未重连</returns>
    internal static bool ShouldResetReconnectBudget(long lastReconnectAttemptTime, long now, int thresholdMs)
        => lastReconnectAttemptTime > 0 && now - lastReconnectAttemptTime > thresholdMs;

    /// <summary>
    /// 判断重连预算是否耗尽 — 已过时间超过放弃阈值。
    /// 纯函数，对齐 TS 端 autoReconnect giveUp 预算。
    /// </summary>
    /// <param name="elapsed">自重连开始已过时间（毫秒）</param>
    /// <param name="giveUpMs">放弃阈值（毫秒）</param>
    /// <returns>true 表示预算耗尽应放弃；false 表示仍可重连</returns>
    internal static bool IsReconnectBudgetExhausted(long elapsed, int giveUpMs) => elapsed >= giveUpMs;

    /// <summary>
    /// 计算重连基础退避延迟（不含抖动）— 指数退避被 MaxDelayMs 钳制。
    /// 纯函数，对齐 TS 端 autoReconnect baseDelay 计算。指数上限 10 防止位移溢出。
    /// </summary>
    /// <param name="attempts">当前重连次数（≥1）</param>
    /// <param name="baseDelayMs">基础延迟（毫秒）</param>
    /// <param name="maxDelayMs">最大延迟（毫秒）</param>
    /// <returns>基础退避延迟（毫秒），不含抖动</returns>
    internal static int ComputeReconnectBaseDelay(int attempts, int baseDelayMs, int maxDelayMs) {
        if (attempts < 1) return baseDelayMs;
        return Math.Min(baseDelayMs * (1 << Math.Min(attempts - 1, 10)), maxDelayMs);
    }

    #endregion

    #region stream_event 缓冲

    /// <summary>判断是否为 stream_event 类型消息 — 对齐 TS 端 HybridTransport</summary>
    internal static bool IsStreamEvent(string message) {
        // TS 端: message.type === 'stream_event'
        // JSON 消息中包含 "type":"stream_event" 即视为流事件
        return message.Contains("\"stream_event\"", StringComparison.Ordinal)
            && message.Contains("\"type\"", StringComparison.Ordinal);
    }

    /// <summary>取出并清空 stream_event 缓冲</summary>
    private List<string> TakeStreamEvents() {
        _streamBuffer.Timer?.Dispose();
        _streamBuffer.Timer = null;

        if (_streamBuffer.Buffer.Count == 0) return [];

        var result = new List<string>(_streamBuffer.Buffer);
        _streamBuffer.Buffer.Clear();
        return result;
    }

    /// <summary>stream_event 延迟定时器到期 — 入队缓冲的事件</summary>
    private void FlushStreamEvents() {
        _streamBuffer.Timer?.Dispose();
        _streamBuffer.Timer = null;

        var buffered = TakeStreamEvents();
        if (buffered.Count == 0) return;

        foreach (var msg in buffered) {
            _ = _uploader.EnqueueAsync(msg, _disposeCts.Token);
        }
    }

    #endregion

    #region 回调

    private void OnBatchDropped(int batchSize, int failures) {
        _logger?.LogError(
            "[V1Transport] 批次丢弃（{BatchSize} 条，连续 {Failures} 次失败）— 通知上层",
            batchSize, failures);

        // 对齐 TS 端 onBatchDropped: 通知上层状态变为 reconnecting + 唤醒轮询
        _callbacks.OnBatchDropped?.Invoke(batchSize, failures);
    }

    private void OnWsMessageReceived(object? sender, TransportMessageReceivedEventArgs e) {
        _callbacks.OnData?.Invoke(e.Message);
    }

    private void OnWsError(object? sender, TransportErrorEventArgs e) {
        _logger?.LogError(e.Exception, "[V1Transport] WS 传输错误: {Message}", e.Message);
        HandleConnectionError(null);
    }

    #endregion
}