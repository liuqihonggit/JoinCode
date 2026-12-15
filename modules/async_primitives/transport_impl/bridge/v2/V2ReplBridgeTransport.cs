namespace JoinCode.Transport.Bridge;

/// <summary>
/// v2 传输适配器 — 对齐 TS 端 createV2ReplTransport
/// 基于 SSETransport（读）+ CCRClient（写到 CCR v2 /worker/*）
///
/// v2 特征:
/// - 读通道: SSE（/worker/events/stream）
/// - 写通道: HTTP POST 到 CCR /worker/events（通过 BridgeApiClient）
/// - 认证: JWT（worker_jwt，包含 session_id claim + worker role）
/// - 序列号: 使用 SSE Last-Event-ID / from_sequence_num
/// - 心跳: 独立心跳定时器（POST /worker/heartbeat）
/// - Epoch 管理: 409 Conflict = epoch 被更新 worker 取代
/// - reportState/reportMetadata/reportDelivery: 有实际实现
/// - flush: 等待写队列排空
/// </summary>
public sealed class V2ReplBridgeTransport : IReplBridgeTransport {
    private readonly V2TransportOptions _options;
    private readonly ILogger? _logger;
    private readonly HttpClient _writeClient;
    private readonly HttpClient _sseClient;
    private readonly SerialBatchEventUploader _eventUploader;
    private readonly SerialBatchEventUploader _deliveryUploader;
    private readonly CancellationTokenSource _heartbeatCts;
    private Task? _heartbeatTask;
    private Task? _sseReadTask;
    private int _lastSequenceNum;
    private volatile int _isClosed;
    private volatile int _isInitialized;
    private volatile int _epoch;

    private Action<string>? _onDataCallback;
    private Action<int?>? _onCloseCallback;
    private Action? _onConnectCallback;
    private int _disposed;

    /// <summary>因 maxConsecutiveFailures 丢弃的批次计数（v2 写路径不设置 maxConsecutiveFailures，始终返回 0）</summary>
    public int DroppedBatchCount => 0; // v2 写路径不设置 maxConsecutiveFailures

    /// <summary>
    /// 构造 v2 传输适配器 — private，仅做字段赋值。资源创建由 <see cref="Create"/> 工厂方法负责。
    /// </summary>
    private V2ReplBridgeTransport(V2TransportOptions options, ILogger? logger, HttpClient writeClient, HttpClient sseClient, CancellationTokenSource heartbeatCts, SerialBatchEventUploader eventUploader, SerialBatchEventUploader deliveryUploader) {
        _options = options;
        _logger = logger;
        _lastSequenceNum = options.InitialSequenceNum;
        _epoch = options.Epoch ?? 0;
        _heartbeatCts = heartbeatCts;
        _writeClient = writeClient;
        _sseClient = sseClient;
        _eventUploader = eventUploader;
        _deliveryUploader = deliveryUploader;
    }

    /// <summary>
    /// 创建 v2 传输适配器 — 工厂方法，逐步创建资源，任一步骤失败时释放已分配资源后重新抛出。
    /// </summary>
    /// <param name="options">v2 传输选项</param>
    /// <param name="logger">日志记录器（可选）</param>
    /// <param name="writeClient">自定义写入 HTTP 客户端（可选，默认新建）</param>
    /// <param name="sseClient">自定义 SSE 读流 HTTP 客户端（可选，默认新建）</param>
    public static V2ReplBridgeTransport Create(V2TransportOptions options, ILogger? logger = null, HttpClient? writeClient = null, HttpClient? sseClient = null) {
        ArgumentNullException.ThrowIfNull(options);

        var heartbeatCts = new CancellationTokenSource();
        HttpClient? ownedWriteClient = null;
        HttpClient? ownedSseClient = null;

        try {
            var actualWriteClient = writeClient ?? (ownedWriteClient = new HttpClient(SocketsHttpHandlerFactory.CreateWithDnsRefresh()));
            SetAuthHeaders(actualWriteClient, options.IngressToken);

            var actualSseClient = sseClient ?? (ownedSseClient = new HttpClient(SocketsHttpHandlerFactory.CreateWithDnsRefresh()));

            var eventUploader = new SerialBatchEventUploader(
                actualWriteClient,
                $"{options.ApiBaseUrl}/worker/events",
                new SerialBatchUploaderOptions {
                    MaxBatchSize = FeatureFlagCatalog.GetInt("V2ReplBridgeTransport.EventBatchSize"),
                    MaxQueueSize = FeatureFlagCatalog.GetInt("V2ReplBridgeTransport.EventMaxQueueSize"),
                    BaseDelayMs = FeatureFlagCatalog.GetInt("V2ReplBridgeTransport.EventBaseDelayMs"),
                    JitterMs = FeatureFlagCatalog.GetInt("V2ReplBridgeTransport.EventJitterMs"),
                },
                logger);

            var deliveryUploader = new SerialBatchEventUploader(
                actualWriteClient,
                $"{options.ApiBaseUrl}/worker/events/delivery",
                new SerialBatchUploaderOptions {
                    MaxBatchSize = FeatureFlagCatalog.GetInt("V2ReplBridgeTransport.DeliveryBatchSize"),
                    MaxQueueSize = FeatureFlagCatalog.GetInt("V2ReplBridgeTransport.DeliveryMaxQueueSize"),
                    BaseDelayMs = FeatureFlagCatalog.GetInt("V2ReplBridgeTransport.DeliveryBaseDelayMs"),
                    JitterMs = FeatureFlagCatalog.GetInt("V2ReplBridgeTransport.DeliveryJitterMs"),
                },
                logger);

            return new V2ReplBridgeTransport(options, logger, actualWriteClient, actualSseClient, heartbeatCts, eventUploader, deliveryUploader);
        } catch {
            ownedWriteClient?.Dispose();
            ownedSseClient?.Dispose();
            heartbeatCts.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 写入单条消息到事件上传器
    /// </summary>
    /// <param name="message">消息内容</param>
    /// <param name="ct">取消令牌</param>
    public async Task WriteAsync(string message, CancellationToken ct = default) {
        if (_isClosed != 0) {
            _logger?.LogDebug("[V2Transport] 已关闭，丢弃写入");
            return;
        }

        if (_isInitialized == 0) {
            throw new InvalidOperationException("[TRN008] [V2Transport] CCRClient 尚未初始化，无法写入");
        }

        await _eventUploader.EnqueueAsync(message, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 批量写入消息
    /// </summary>
    /// <param name="messages">消息列表</param>
    /// <param name="ct">取消令牌</param>
    public async Task WriteBatchAsync(IReadOnlyList<string> messages, CancellationToken ct = default) {
        foreach (var msg in messages) {
            if (_isClosed != 0) break;
            await _eventUploader.EnqueueAsync(msg, ct).ConfigureAwait(false);
        }
    }

    /// <summary>获取写就绪状态（非读就绪）</summary>
    public bool IsConnectedStatus() {
        // 写就绪状态，非读就绪 — 对齐 TS 端 ccrInitialized
        return _isInitialized != 0;
    }

    /// <summary>获取状态标签字符串（closed/connected/init）</summary>
    public string GetStateLabel() {
        if (_isClosed != 0) return "closed";
        if (_isInitialized != 0) return "connected";
        return "init";
    }

    /// <summary>设置数据接收回调</summary>
    public void SetOnData(Action<string> callback) => _onDataCallback = callback;
    /// <summary>设置关闭回调</summary>
    public void SetOnClose(Action<int?> callback) => _onCloseCallback = callback;
    /// <summary>设置连接成功回调</summary>
    public void SetOnConnect(Action callback) => _onConnectCallback = callback;
    /// <summary>设置批次丢弃回调（v2 不使用 maxConsecutiveFailures，no-op）</summary>
    public void SetOnBatchDropped(Action<int, int> callback) { /* v2 不使用 maxConsecutiveFailures，no-op */ }

    /// <summary>启动连接 — 并行启动 SSE 读流和 CCRClient 初始化</summary>
    public void Connect() {
        // 对齐 TS 端: SSE 读流和 CCRClient 初始化并行启动

        // 非 outboundOnly 模式: 启动 SSE 读流
        if (!_options.OutboundOnly) {
            _sseReadTask = RunSseReadLoopAsync();
        }

        // 初始化 CCRClient（注册 worker epoch）
        _ = InitializeCcrAsync();
    }

    /// <summary>获取最近 SSE 序列号</summary>
    public int GetLastSequenceNum() => _lastSequenceNum;

    /// <summary>
    /// 上报 worker 状态 — PUT /worker，409 Conflict 触发 epoch 不匹配处理
    /// </summary>
    /// <param name="state">会话活动状态</param>
    /// <param name="ct">取消令牌</param>
    public async Task ReportStateAsync(BridgeSessionActivity state, CancellationToken ct = default) {
        if (_isClosed != 0 || _isInitialized == 0) return;

        try {
            var payload = JsonSerializer.Serialize(
                new BridgeReportStatePayload { State = state.ToValue() },
                TransportBridgeJsonContext.Default.BridgeReportStatePayload);
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _writeClient.PutAsync($"{_options.ApiBaseUrl}/worker", content, ct).ConfigureAwait(false);

            if (response.StatusCode == System.Net.HttpStatusCode.Conflict) {
                await HandleEpochMismatchAsync("ReportState").ConfigureAwait(false);
                return;
            }

            response.EnsureSuccessStatusCode();
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[V2Transport] ReportState 失败");
        }
    }

    /// <summary>
    /// 上报 worker 元数据 — PUT /worker
    /// </summary>
    /// <param name="metadata">元数据字典</param>
    /// <param name="ct">取消令牌</param>
    public async Task ReportMetadataAsync(Dictionary<string, JsonElement> metadata, CancellationToken ct = default) {
        if (_isClosed != 0 || _isInitialized == 0) return;

        try {
            var json = JsonSerializer.Serialize(metadata, TransportBridgeJsonContext.Default.DictionaryStringJsonElement);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await _writeClient.PutAsync($"{_options.ApiBaseUrl}/worker", content, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[V2Transport] ReportMetadata 失败");
        }
    }

    /// <summary>
    /// 上报事件投递状态 — 入队到投递确认上传器
    /// </summary>
    /// <param name="eventId">事件 ID</param>
    /// <param name="status">投递状态</param>
    /// <param name="ct">取消令牌</param>
    public async Task ReportDeliveryAsync(string eventId, string status, CancellationToken ct = default) {
        if (_isClosed != 0 || _isInitialized == 0) return;

        var payload = JsonSerializer.Serialize(
            new BridgeReportDeliveryPayload { EventId = eventId, Status = status },
            TransportBridgeJsonContext.Default.BridgeReportDeliveryPayload);
        await _deliveryUploader.EnqueueAsync(payload, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 排空写队列 — 等待事件上传器和投递上传器都排空
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public async Task FlushAsync(CancellationToken ct = default) {
        // 对齐 TS 端: 等待事件上传器排空
        await _eventUploader.FlushAsync(ct).ConfigureAwait(false);
        await _deliveryUploader.FlushAsync(ct).ConfigureAwait(false);
    }

    #region CCRClient 初始化

    private async Task InitializeCcrAsync() {
        try {
            // 如果没有 epoch，需要调用 registerWorker 获取
            if (_options.Epoch is null) {
                var epoch = await RegisterWorkerAsync().ConfigureAwait(false);
                Interlocked.Exchange(ref _epoch, epoch);
            }

            Interlocked.Exchange(ref _isInitialized, 1);
            _logger?.LogInformation(
                "[V2Transport] CCRClient 已初始化 (epoch={Epoch}, sessionId={SessionId})",
                _epoch, _options.SessionId);

            // 启动心跳
            _heartbeatTask = RunHeartbeatLoopAsync(_heartbeatCts.Token);

            // 通知连接成功
            _onConnectCallback?.Invoke();
        } catch (Exception ex) {
            _logger?.LogError(ex, "[V2Transport] CCRClient 初始化失败");
            await DisposeAsync().ConfigureAwait(false);
            _onCloseCallback?.Invoke(4091); // 4091 = 初始化失败
        }
    }

    /// <summary>
    /// 注册 Worker — 对齐 TS 端 registerWorker
    /// POST /worker/register → 获取 epoch
    /// </summary>
    private async Task<int> RegisterWorkerAsync() {
        var payload = JsonSerializer.Serialize(
            new BridgeRegisterWorkerPayload { SessionId = _options.SessionId },
            TransportBridgeJsonContext.Default.BridgeRegisterWorkerPayload);
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _writeClient.PostAsync($"{_options.ApiBaseUrl}/worker/register", content).ConfigureAwait(false);

        if (response.StatusCode == System.Net.HttpStatusCode.Conflict) {
            throw new TransportFatalError("Worker epoch conflict during registration", (int)response.StatusCode, "epoch_conflict");
        }

        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!TryParseWorkerEpoch(json, out var epoch)) {
            // 对齐 TS workSecret.ts:123-126 — 非法响应 throw，禁止静默 0（恒 0 → heartbeat/state 全 409 会话不可用）
            throw new TransportFatalError($"registerWorker: invalid worker_epoch in response: {json}", (int)response.StatusCode, "invalid_epoch");
        }

        return epoch;
    }

    #endregion

    #region 纯计算分支(internal static 测试可见)

    /// <summary>
    /// 解析 registerWorker 响应的 worker_epoch — 对齐 TS workSecret.ts:115-126。
    /// TS 契约: protojson 把 int64 序列化为字符串，Go 端也可能返回 number — 双形态都收；
    /// 字段名为 worker_epoch（旧实现误用 "epoch" 且解析失败静默返回 0 — TASK071 #1）。
    /// </summary>
    /// <param name="json">响应 JSON 文本（可能为 null/非法）。</param>
    /// <param name="epoch">解析成功的 epoch 值；失败时 0。</param>
    /// <returns>true = 解析成功。</returns>
    internal static bool TryParseWorkerEpoch(string? json, out int epoch) {
        epoch = 0;
        if (string.IsNullOrEmpty(json)) {
            return false;
        }

        Dictionary<string, JsonElement>? result;
        try {
            result = RelaxedJsonSerializer.Deserialize(json, TransportBridgeJsonContext.Default.DictionaryStringJsonElement);
        } catch (JsonException) {
            return false; // 非法 JSON — 与字段缺失同语义：false → 调用方 throw
        }

        if (result?.TryGetValue("worker_epoch", out var value) != true) {
            return false;
        }

        long? parsed = value.ValueKind switch {
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), out var text) => text,
            _ => null,
        };
        if (parsed is not { } parsedValue || parsedValue < 0) {
            return false;
        }

        epoch = (int)Math.Min(parsedValue, int.MaxValue);
        return true;
    }

    /// <summary>
    /// 判断 SSE 响应状态码是否为永久拒绝 — 401/403/404 不重连。
    /// 纯函数，对齐 TS 端 SSETransport 永久拒绝码处理。
    /// </summary>
    /// <param name="statusCode">HTTP 响应状态码</param>
    /// <returns>true 表示永久拒绝应关闭；false 表示可继续</returns>
    internal static bool IsSsePermanentRejection(System.Net.HttpStatusCode statusCode)
        => statusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.NotFound;

    /// <summary>
    /// 尝试解析 SSE 事件 ID 为序列号 — 非空且为整数时成功。
    /// 纯函数，对齐 TS 端 SSETransport Last-Event-ID 序列号提取。
    /// </summary>
    /// <param name="id">SSE 事件 ID（可能为 null）</param>
    /// <param name="seqNum">解析成功的序列号</param>
    /// <returns>true 表示解析成功；false 表示 id 为 null 或非整数</returns>
    internal static bool TryParseSequenceNumber(string? id, out int seqNum) {
        if (id is null) {
            seqNum = 0;
            return false;
        }
        return int.TryParse(id, out seqNum);
    }

    #endregion

    #region SSE 读流

    /// <summary>
    /// SSE 读循环 — 对齐 TS 端 SSETransport
    /// 解析 SSE 帧，提取事件数据和序列号
    /// </summary>
    private async Task RunSseReadLoopAsync() {
        while (!_heartbeatCts.IsCancellationRequested && _isClosed == 0) {
            try {
                using var request = new HttpRequestMessage(HttpMethod.Get, _options.SseUrl);
                request.Headers.Add("Accept", "text/event-stream");
                request.Headers.Add("Cache-Control", "no-cache");

                // 携带序列号以避免全量回放
                if (_lastSequenceNum > 0) {
                    request.Headers.Add("Last-Event-ID", _lastSequenceNum.ToString());
                }

                SetAuthHeaders(_sseClient, GetEffectiveToken());

                using var response = await _sseClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    _heartbeatCts.Token).ConfigureAwait(false);

                // 永久拒绝码: 401/403/404 — 对齐 TS 端 SSETransport
                if (IsSsePermanentRejection(response.StatusCode)) {
                    _logger?.LogError("[V2Transport] SSE 永久拒绝: {StatusCode}", response.StatusCode);
                    _onCloseCallback?.Invoke((int)response.StatusCode);
                    return;
                }

                response.EnsureSuccessStatusCode();

                await using var stream = await response.Content.ReadAsStreamAsync(_heartbeatCts.Token).ConfigureAwait(false);

                await foreach (var sseEvent in SseStreamParser.ParseAsync(stream, _heartbeatCts.Token).ConfigureAwait(false)) {
                    if (TryParseSequenceNumber(sseEvent.Id, out var seqNum)) {
                        _lastSequenceNum = seqNum;
                    }

                    _onDataCallback?.Invoke(sseEvent.Data);
                    _ = ReportDeliveryFromEventAsync(sseEvent.Data);
                }
            } catch (OperationCanceledException) {
                break;
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[V2Transport] SSE 读流错误，将重连");
                await Task.Delay(FeatureFlagCatalog.GetTimeSpan("V2ReplBridgeTransport.DelayMs"), _heartbeatCts.Token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 从 SSE 事件数据中提取 event_id 并上报投递状态
    /// </summary>
    private async Task ReportDeliveryFromEventAsync(string data) {
        try {
            // 尝试从 JSON 中提取 event_id
            var evt = JsonSerializer.Deserialize(data, TransportBridgeJsonContext.Default.SseEventDataDto);
            if (evt?.EventId is { } eventId) {
                await ReportDeliveryAsync(eventId, "received").ConfigureAwait(false);
                await ReportDeliveryAsync(eventId, "processed").ConfigureAwait(false);
            }
        } catch (Exception ex) {
            // 非致命: 解析失败不影响主流程
            _logger?.LogWarning(ex, "[V2Transport] 解析 SSE 事件失败");
        }
    }

    #endregion

    #region 心跳循环

    /// <summary>
    /// 心跳循环 — 对齐 TS 端 CCRClient heartbeat
    /// POST /worker/heartbeat 延长工作租约
    /// </summary>
    private async Task RunHeartbeatLoopAsync(CancellationToken ct) {
        var intervalMs = _options.HeartbeatIntervalMs;

        while (!ct.IsCancellationRequested && _isClosed == 0) {
            try {
                // 添加抖动 — 对齐 TS 端 heartbeatJitterFraction
                var jitterMs = _options.HeartbeatJitterFraction > 0
                    ? (int)(intervalMs * _options.HeartbeatJitterFraction * (Random.Shared.NextDouble() * 2 - 1))
                    : 0;

                await Task.Delay(intervalMs + jitterMs, ct).ConfigureAwait(false);

                if (_isClosed != 0 || _isInitialized == 0) continue;

                var response = await _writeClient.PostAsync(
                    $"{_options.ApiBaseUrl}/worker/heartbeat",
                    null, ct).ConfigureAwait(false);

                if (response.StatusCode == System.Net.HttpStatusCode.Conflict) {
                    await HandleEpochMismatchAsync("Heartbeat").ConfigureAwait(false);
                    return;
                }

                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) {
                    _logger?.LogError("[V2Transport] 心跳认证失败");
                    _onCloseCallback?.Invoke((int)response.StatusCode);
                    return;
                }

                response.EnsureSuccessStatusCode();
                _logger?.LogDebug("[V2Transport] 心跳已发送");
            } catch (OperationCanceledException) {
                break;
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[V2Transport] 心跳发送失败");
            }
        }
    }

    #endregion

    #region Epoch 管理

    /// <summary>
    /// Epoch 不匹配处理 — 对齐 TS 端 onEpochMismatch
    /// 409 Conflict = 当前 worker 被另一个 worker 取代
    /// </summary>
    private async Task HandleEpochMismatchAsync(string source) {
        _logger?.LogWarning("[V2Transport] Epoch 被取代 (来源: {Source})，关闭传输以触发轮询恢复", source);
        await DisposeAsync().ConfigureAwait(false);
        _onCloseCallback?.Invoke(4090); // 4090 = epoch 不匹配
    }

    #endregion

    #region 认证

    private string? GetEffectiveToken() {
        return _options.GetAuthToken?.Invoke() ?? _options.IngressToken;
    }

    private static void SetAuthHeaders(HttpClient client, string? token) {
        client.DefaultRequestHeaders.Remove("Authorization");
        if (!string.IsNullOrEmpty(token)) {
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {token}");
        }
    }

    #endregion

    /// <summary>
    /// 异步释放资源 — 关闭传输、释放心跳和锁
    /// </summary>
    public ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return ValueTask.CompletedTask;
        Interlocked.Exchange(ref _isClosed, 1);
        _logger?.LogDebug("[V2Transport] 关闭传输");
        _heartbeatCts.Cancel();
        _eventUploader.Dispose();
        _deliveryUploader.Dispose();
        _writeClient.Dispose();
        _sseClient.Dispose();
        _heartbeatCts.Dispose();
        return new ValueTask(Task.WhenAll(_sseReadTask ?? Task.CompletedTask, _heartbeatTask ?? Task.CompletedTask));
    }
}