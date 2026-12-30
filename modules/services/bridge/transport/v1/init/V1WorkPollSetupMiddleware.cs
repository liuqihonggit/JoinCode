namespace Core.Bridge.Init.V1;


/// <summary>
/// V1 设置工作轮询循环 + 传输回调 — 对齐 TS 端 §7-§10
/// 这是 V1 初始化最复杂的步骤，包含 lambda 回调和事件订阅
/// </summary>
internal sealed partial class V1WorkPollSetupMiddleware : ServiceEntity, IMiddleware<V1BridgeInitContext> {

    /// <summary>
    /// 执行工作轮询设置中间件 — 初始化去重集合、创建轮询循环、订阅工作接收与心跳事件、构造句柄
    /// </summary>
    /// <param name="ctx">V1 Bridge 初始化上下文</param>
    /// <param name="next">管道下一个委托</param>
    /// <param name="ct">取消令牌</param>
    public Task InvokeAsync(V1BridgeInitContext ctx, MiddlewareDelegate<V1BridgeInitContext> next, CancellationToken ct) {
        var parameters = ctx.Parameters;
        var fs = ctx.FileSystem;
        var logger = ctx.Logger;
        var apiClient = ctx.ApiClient ?? throw new InvalidOperationException("ApiClient is not set. Ensure ApiClientMiddleware runs first.");
        var sessionId = ctx.SessionId ?? throw new InvalidOperationException("SessionId is not set. Ensure SessionCreateMiddleware runs first.");
        var environmentId = ctx.EnvironmentId ?? throw new InvalidOperationException("EnvironmentId is not set. Ensure EnvironmentRegisterMiddleware runs first.");
        var environmentSecret = ctx.EnvironmentSecret ?? throw new InvalidOperationException("EnvironmentSecret is not set. Ensure EnvironmentRegisterMiddleware runs first.");
        var sessionIngressUrl = ctx.SessionIngressUrl ?? throw new InvalidOperationException("SessionIngressUrl is not set. Ensure SessionCreateMiddleware runs first.");

        // 初始化去重集合和状态
        var state = CreateBridgeInitState(parameters);
        ctx.State = state;

        // 创建工作轮询循环
        var pollConfig = parameters.GetPollIntervalConfig?.Invoke();
        var pollOptions = new BridgeWorkPollOptions {
            IdlePollIntervalMs = pollConfig?.PollIntervalMsNotAtCapacity ?? 5000,
            AtCapacityPollIntervalMs = pollConfig?.PollIntervalMsAtCapacity ?? 30000,
        };
        var pollLoop = new BridgeWorkPollLoop(apiClient, pollOptions, logger);
        ctx.PollLoop = pollLoop;

        // 订阅工作接收事件与心跳致命错误
        var eventState = new V1WorkPollEventState();
        SubscribeWorkReceived(pollLoop, eventState, state, sessionId, environmentId, sessionIngressUrl,
            parameters, fs, apiClient, ctx.TransportFactory, logger, ct);
        SubscribeHeartbeatFatal(pollLoop, eventState, state, parameters, logger);


        // 启动轮询循环
        if (!pollLoop.StartWithExistingEnvironment(environmentId, environmentSecret, ct)) {
            ctx.Fail("Poll loop start failed");
            return Task.CompletedTask;
        }

        // 创建并返回句柄
        var handle = new V1BridgeHandle(
            new BridgeSessionInfo { SessionId = sessionId, EnvironmentId = environmentId, SessionIngressUrl = sessionIngressUrl },
            new BridgeCoreContext { PollLoop = pollLoop, Parameters = parameters },
            new BridgeTransportContext { HttpClient = ctx.HttpClient, ApiClient = apiClient },
            state, fs, logger);
        BridgeHandle.SetHandle(handle);
        ctx.Handle = handle;

        return next(ctx, ct);
    }

    private sealed class V1WorkPollEventState {
        public IReplBridgeTransport? CurrentTransport;
        public int V2Generation;
    }

    private static BoundedUUIDSet? CreateInitialMessageUuids(BridgeCoreParams parameters) {
        if (parameters.InitialMessages is not { Length: > 0 }) return null;
        var uuids = new BoundedUUIDSet(2000);
        foreach (var msg in parameters.InitialMessages) {
            var uuid = BridgeMessaging.ExtractUuid(msg);
            if (uuid is not null) uuids.Add(uuid);
        }
        return uuids;
    }

    private static BridgeInitState CreateBridgeInitState(BridgeCoreParams parameters) {
        return new BridgeInitState {
            FlushGate = new BridgeFlushGate<string>(),
            RecentPostedUUIDs = new BoundedUUIDSet(2000),
            RecentInboundUUIDs = new BoundedUUIDSet(2000),
            InitialMessageUUIDs = CreateInitialMessageUuids(parameters),
            InitCts = new CancellationTokenSource(),
            UserMessageCallbackDone = parameters.OnUserMessage is null,
        };
    }

    private static void SubscribeWorkReceived(
        BridgeWorkPollLoop pollLoop, V1WorkPollEventState eventState, BridgeInitState state,
        SessionId sessionId, EnvironmentId environmentId, string sessionIngressUrl, BridgeCoreParams parameters,
        IFileSystem fs, BridgeApiClient apiClient, IReplBridgeTransportFactory transportFactory, ILogger? logger, CancellationToken ct) {
        var getOAuthToken = parameters.GetAccessToken;
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // Bridge V1 轮询装配层：事件回调由 BridgeSession 统一管理生命周期，装配阶段一次性注册
        pollLoop.WorkReceived += (_, e) => {
            if (state.TornDown) return;
            if (!IsExpectedSessionWork(e, sessionId, logger)) return;
            var oauthToken = ResolveWorkOAuthToken(e, getOAuthToken, logger);
            if (!e.UseCcrV2 && oauthToken is null) return;

            RefreshPointerBestEffort(parameters, fs, sessionId, environmentId, logger, ct);
            CloseCurrentTransport(pollLoop, eventState, state, logger, "[BridgeRemoteCore] 关闭旧传输失败");
            state.FlushGate.Deactivate();
            eventState.V2Generation++;

            if (e.UseCcrV2) {
                StartCcrV2Work(eventState, pollLoop, transportFactory, parameters, state, apiClient, logger, sessionId, environmentId, e, ct);
            } else {
                StartV1Work(eventState, pollLoop, transportFactory, parameters, state, logger, sessionId, sessionIngressUrl, oauthToken, e, ct);
            }
        };
#pragma warning restore JCC9313
    }

    private static bool IsExpectedSessionWork(BridgeWorkReceivedEventArgs e, SessionId sessionId, ILogger? logger) {
        if (e.SessionId.IsEmpty || e.SessionId == sessionId) return true;
        logger?.LogWarning("Bridge v1: 收到外部会话工作项 (expected={Expected} got={Got})，跳过", sessionId, e.SessionId);
        return false;
    }

    private static string? ResolveWorkOAuthToken(BridgeWorkReceivedEventArgs e, Func<string?> getOAuthToken, ILogger? logger) {
        if (e.UseCcrV2) return null;
        var oauthToken = getOAuthToken();
        if (!string.IsNullOrEmpty(oauthToken)) return oauthToken;
        logger?.LogDebug("Bridge v1: 无 OAuth token，跳过工作");
        return null;
    }

    private static void RefreshPointerBestEffort(
        BridgeCoreParams parameters, IFileSystem fs, SessionId sessionId, EnvironmentId environmentId, ILogger? logger, CancellationToken ct) {
        // 刷新指针 mtime — best-effort
        try {
            var pointerService = new BridgePointerService(fs, logger);
            _ = pointerService.WriteAsync(parameters.Dir.Value, new BridgePointer {
                SessionId = sessionId,
                EnvironmentId = environmentId,
                Source = BridgePointerSource.Repl.ToValue(),
            }, ct);
        } catch (Exception ex) { logger?.LogWarning(ex, "[BridgeRemoteCore] 重连期间写入指针失败"); }
    }

    private static void CloseCurrentTransport(
        BridgeWorkPollLoop pollLoop, V1WorkPollEventState eventState, BridgeInitState state, ILogger? logger, string failureLog) {
        if (eventState.CurrentTransport is not { } oldTransport) return;
        eventState.CurrentTransport = null;
        var oldSeq = oldTransport.GetLastSequenceNum();
        if (oldSeq > state.LastTransportSequenceNum) state.LastTransportSequenceNum = oldSeq;
        try {
            // P1-4: 改用异步关闭+释放，消除事件处理程序中的 sync-over-async 阻塞
            _ = FireAndForgetTask<Unit>.Run(async ct => {
                try { await oldTransport.DisposeAsync().ConfigureAwait(false); } catch (Exception ex2) { logger?.LogWarning(ex2, "{FailureLog}", failureLog); }
            }, "bridge-close-old-transport");
        } catch (Exception ex2) { logger?.LogWarning(ex2, "{FailureLog}", failureLog); }
    }

    private static void StartCcrV2Work(
        V1WorkPollEventState eventState, BridgeWorkPollLoop pollLoop, IReplBridgeTransportFactory transportFactory,
        BridgeCoreParams parameters, BridgeInitState state, BridgeApiClient apiClient, ILogger? logger,
        SessionId sessionId, EnvironmentId environmentId, BridgeWorkReceivedEventArgs e, CancellationToken ct) {
        var sessionUrl = BridgeWorkSecretDecoder.BuildCCRv2SdkUrl(e.ApiBaseUrl ?? parameters.BaseUrl, e.SessionId);
        var thisGen = eventState.V2Generation;
        logger?.LogInformation("Bridge v1: CCR v2 路径: sessionUrl={Url}, session={Session}, gen={Gen}", sessionUrl, e.SessionId, thisGen);
        _ = FireAndForgetTask<Unit>.Run(async _ => {
            try {
                await RunCcrV2HandshakeAsync(eventState, pollLoop, transportFactory, parameters, state, apiClient,
                    sessionId, e, sessionUrl, thisGen, logger, ct).ConfigureAwait(false);
            } catch (Exception ex) {
                logger?.LogError(ex, "Bridge v1: CCR v2 创建传输失败");
                if (thisGen != eventState.V2Generation) return;
                try {
                    await apiClient.StopWorkAsync(environmentId, e.WorkId, ct).ConfigureAwait(false);
                } catch (Exception ex2) { logger?.LogWarning(ex2, "[BridgeRemoteCore] 创建传输后停止工作失败"); }
                pollLoop.Wake();
            }
        }, "bridge-ccr-v2-handshake");
    }

    private static async Task RunCcrV2HandshakeAsync(
        V1WorkPollEventState eventState, BridgeWorkPollLoop pollLoop, IReplBridgeTransportFactory transportFactory,
        BridgeCoreParams parameters, BridgeInitState state, BridgeApiClient apiClient,
        SessionId sessionId, BridgeWorkReceivedEventArgs e, string sessionUrl, int thisGen, ILogger? logger, CancellationToken ct) {
        var epoch = await BridgeWorkSecretDecoder.RegisterWorkerAsync(
            sessionUrl, e.IngressToken ?? "", apiClient.HttpClient, ct).ConfigureAwait(false);
        if (state.TornDown || ct.IsCancellationRequested) {
            logger?.LogDebug("Bridge v1: CCR v2 握手期间拆卸已启动，丢弃传输");
            return;
        }
        if (thisGen != eventState.V2Generation) {
            logger?.LogDebug("Bridge v1: CCR v2 丢弃过时握手 gen={Gen} current={Current}", thisGen, eventState.V2Generation);
            return;
        }
        var v2Transport = transportFactory.CreateV2Transport(new V2TransportOptions {
            SseUrl = $"{sessionUrl}/worker/events/stream",
            ApiBaseUrl = sessionUrl,
            IngressToken = e.IngressToken ?? "",
            SessionId = e.SessionId,
            Epoch = (int)epoch,
            InitialSequenceNum = state.LastTransportSequenceNum,
        }, logger);
        eventState.CurrentTransport = v2Transport;
        pollLoop.SetTransport(v2Transport);
        BridgeRemoteCore.WireV2TransportCallbacks(v2Transport, sessionId, parameters, state, pollLoop, logger, ct);
        v2Transport.SetOnBatchDropped((batchSize, failures) => {
            logger?.LogWarning("Bridge v2: 批次丢弃（{BatchSize}条，{Failures}次失败）— Lost sync", batchSize, failures);
            parameters.OnStateChange?.Invoke(BridgeState.Reconnecting, "Lost sync with Remote Control — events could not be delivered");
            pollLoop.Wake();
        });
        if (!state.InitialFlushDone && parameters.InitialMessages is { Length: > 0 }) {
            state.FlushGate.Start();
        }
        v2Transport.Connect();
    }

    private static void StartV1Work(
        V1WorkPollEventState eventState, BridgeWorkPollLoop pollLoop, IReplBridgeTransportFactory transportFactory,
        BridgeCoreParams parameters, BridgeInitState state, ILogger? logger, SessionId sessionId, string sessionIngressUrl,
        string? oauthToken, BridgeWorkReceivedEventArgs e, CancellationToken ct) {
        var getOAuthToken = parameters.GetAccessToken;
        var wsUrl = BridgeWorkSecretDecoder.BuildSdkUrl(sessionIngressUrl, e.SessionId);
        var postUrl = BridgeRemoteCore.ConvertWsUrlToPostUrl(wsUrl);
        var transport = transportFactory.CreateV1Transport(new V1TransportOptions {
            WebSocketEndpoint = wsUrl,
            PostEndpoint = postUrl,
            AuthHeader = $"Bearer {oauthToken}",
            RefreshHeaders = () => {
                var fresh = getOAuthToken();
                return fresh is not null ? $"Bearer {fresh}" : null;
            },
            MaxConsecutiveFailures = 50,
        }, logger);
        eventState.CurrentTransport = transport;
        pollLoop.SetTransport(transport);
        BridgeRemoteCore.WireV1TransportCallbacks(transport, sessionId, parameters, state, pollLoop, logger, ct);
        transport.SetOnBatchDropped((batchSize, failures) => {
            logger?.LogWarning("Bridge v1: 批次丢弃（{BatchSize}条，{Failures}次失败）— Lost sync", batchSize, failures);
            parameters.OnStateChange?.Invoke(BridgeState.Reconnecting, "Lost sync with Remote Control — events could not be delivered");
            pollLoop.Wake();
        });
        if (!state.InitialFlushDone && parameters.InitialMessages is { Length: > 0 }) {
            state.FlushGate.Start();
        }
        transport.Connect();
    }

    private static void SubscribeHeartbeatFatal(
        BridgeWorkPollLoop pollLoop, V1WorkPollEventState eventState, BridgeInitState state, BridgeCoreParams parameters, ILogger? logger) {
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // Bridge V1 轮询装配层：事件回调由 BridgeSession 统一管理生命周期，装配阶段一次性注册
        pollLoop.HeartbeatFatal += (_, e) => {
            if (state.TornDown) return;
            logger?.LogWarning("Bridge v1: 心跳致命错误 (status={Status})，清理工作状态", e.Exception.Message);
            CloseCurrentTransport(pollLoop, eventState, state, logger, "[BridgeRemoteCore] 拆除期间关闭传输失败");
            state.FlushGate.Drop();
            pollLoop.Wake();
            parameters.OnStateChange?.Invoke(BridgeState.Reconnecting, "Work item lease expired, fetching fresh token");
        };
#pragma warning restore JCC9313
    }
}
