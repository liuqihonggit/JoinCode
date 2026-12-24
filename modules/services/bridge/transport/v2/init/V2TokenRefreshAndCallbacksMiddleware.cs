namespace Core.Bridge.Init.V2;


/// <summary>
/// V2 JWT 刷新调度器 + 传输回调 + 连接 — 对齐 TS 端 §5-§8
/// </summary>
internal sealed partial class V2TokenRefreshAndCallbacksMiddleware : ServiceEntity, IMiddleware<V2BridgeInitContext> {

    /// <summary>
    /// 执行 V2 JWT 刷新调度器装配、传输回调挂接与连接 — 顺序: 装配状态 → 调度刷新 → 挂接回调 → 连接传输 → 设置全局句柄
    /// </summary>
    /// <param name="ctx">V2 Bridge 初始化上下文</param>
    /// <param name="next">下一管道委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步操作的任务</returns>
    public Task InvokeAsync(V2BridgeInitContext ctx, MiddlewareDelegate<V2BridgeInitContext> next, CancellationToken ct) {
        var sessionId = ctx.SessionId ?? throw new InvalidOperationException("SessionId is not set. Ensure TokenValidationMiddleware runs first.");
        var credentials = ctx.Credentials ?? throw new InvalidOperationException("Credentials is not set. Ensure TokenValidationMiddleware runs first.");
        var transport = ctx.Transport ?? throw new InvalidOperationException("Transport is not set. Ensure TransportConnectMiddleware runs first.");

        var config = ctx.Config;
        var parameters = ctx.Parameters;
        var state = CreateInitialState(ctx);
        ctx.State = state;

        // JWT 刷新调度器 — 对齐 TS 端 §5
        var refresh = CreateRefreshScheduler(ctx, state, sessionId, credentials);
        refresh.ScheduleFromExpiresIn(sessionId, credentials.ExpiresIn);
        ctx.Refresh = refresh;

        // 传输回调 — 对齐 TS 端 §6
        BridgeRemoteCore.WireTransportCallbacks(transport, sessionId, parameters, config, ctx.Logger,
            state, ctx.TransportFactory, refresh, ct);

        // 连接传输
        if (parameters.InitialMessages is { Length: > 0 }) {
            state.FlushGate.Start();
        }
        transport.Connect();

        // 设置全局桥句柄
        var handle = CreateBridgeHandle(ctx, sessionId, credentials, transport, state, refresh);
        BridgeHandle.SetHandle(handle);
        ctx.Handle = handle;

        return next(ctx, ct);
    }

    private static BridgeInitState CreateInitialState(V2BridgeInitContext ctx) {
        var config = ctx.Config;
        var parameters = ctx.Parameters;
        var state = new BridgeInitState {
            FlushGate = new BridgeFlushGate<string>(),
            RecentPostedUUIDs = new BoundedUUIDSet(config.UuidDedupBufferSize),
            RecentInboundUUIDs = new BoundedUUIDSet(config.UuidDedupBufferSize),
            InitCts = new CancellationTokenSource(),
            UserMessageCallbackDone = parameters.OnUserMessage is null,
        };

        // 对齐 TS 端: initialMessageUUIDs
        if (parameters.InitialMessages is { Length: > 0 }) {
            state.InitialMessageUUIDs = new BoundedUUIDSet(config.UuidDedupBufferSize);
            foreach (var msg in parameters.InitialMessages) {
                var uuid = BridgeMessaging.ExtractUuid(msg);
                if (uuid is not null) {
                    state.InitialMessageUUIDs.Add(uuid);
                }
            }
        }
        return state;
    }

    private static BridgeTokenRefreshScheduler CreateRefreshScheduler(
        V2BridgeInitContext ctx, BridgeInitState state, SessionId sessionId, BridgeRemoteCredentials credentials) {
        var config = ctx.Config;
        var parameters = ctx.Parameters;
        return new BridgeTokenRefreshScheduler(
            new TokenRefreshOptions {
                GetAccessToken = () => parameters.GetAccessToken(),
                OnRefresh = (sid, oauthToken) => {
                    if (state.AuthRecoveryInFlight || state.TornDown) {
                        ctx.Logger?.LogDebug("Bridge: Recovery already in flight, skipping proactive refresh");
                        return;
                    }

                    ctx.Logger?.LogDebug("Bridge: Token refresh triggered for session {SessionId}", sid);
                    parameters.OnStateChange?.Invoke(BridgeState.Reconnecting, "Proactive token refresh");
                },
                Label = "remote",
                RefreshBufferMs = config.TokenRefreshBufferMs,
                Logger = ctx.Logger,
            });
    }

    private static V2BridgeHandle CreateBridgeHandle(
        V2BridgeInitContext ctx,
        SessionId sessionId,
        BridgeRemoteCredentials credentials,
        IReplBridgeTransport transport,
        BridgeInitState state,
        BridgeTokenRefreshScheduler refresh) =>
        new(
            new V2BridgeSessionContext {
                Session = new BridgeSessionInfo { SessionId = sessionId, EnvironmentId = EnvironmentId.Empty, SessionIngressUrl = credentials.ApiBaseUrl },
                State = state,
                Parameters = ctx.Parameters,
            },
            new V2BridgeTransportContext {
                Transport = transport,
                HttpClient = ctx.HttpClient,
                Config = ctx.Config,
                Refresh = refresh,
            },
            ctx.Logger);
}