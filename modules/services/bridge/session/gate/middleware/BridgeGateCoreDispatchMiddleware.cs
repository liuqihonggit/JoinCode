namespace Core.Bridge.Gate;

/// <summary>
/// 桥门控核心分发中间件 — 根据配置分发到 V1 或 V2 桥核心初始化路径
/// </summary>
public sealed class BridgeGateCoreDispatchMiddleware : IBridgeInitGateMiddleware {
    private readonly INetworkConnectivityService? _networkService;

    /// <summary>
    /// 构造桥门控核心分发中间件
    /// </summary>
    /// <param name="networkService">网络连通性服务（可选）</param>
    public BridgeGateCoreDispatchMiddleware(INetworkConnectivityService? networkService = null) {
        _networkService = networkService;
    }

    /// <summary>
    /// 执行门控分发 — 派生会话标题、解析 BaseUrl、等待网络就绪，按 CCR V2 开关分发到对应初始化路径
    /// </summary>
    /// <param name="ctx">桥初始化门控上下文</param>
    /// <param name="next">下一中间件委托</param>
    /// <param name="ct">取消令牌</param>
    public async Task InvokeAsync(BridgeInitGateContext ctx, MiddlewareDelegate<BridgeInitGateContext> next, CancellationToken ct) {
        var title = BridgeInit.DeriveSessionTitle(ctx.Options);
        ctx.Title = title;

        var baseUrl = ctx.GetBaseUrl();
        ctx.BaseUrl = baseUrl;

        if (ctx.HttpClient is not { } httpClient || ctx.TransportFactory is not { } transportFactory) {
            ctx.Logger?.LogError("Bridge: httpClient or transportFactory not provided");
            ctx.Fail("httpClient or transportFactory not provided");
            return;
        }

        var orgUUID = ctx.OrgUUID ?? throw new InvalidOperationException("OrgUUID is not set. Ensure OrgUUIDFetchMiddleware runs first.");

        var useCcrV2 = BridgeRuntimeGate.IsCcrV2Enabled();

        await BridgeRuntimeGate.WaitForNetworkAsync(_networkService, ctx.Logger, ct).ConfigureAwait(false);

        if (useCcrV2) {
            var envLessParams = BuildV2Params(ctx, baseUrl, orgUUID, title);
            ctx.Handle = await BridgeRemoteCore.InitV2BridgeCoreAsync(
                envLessParams, httpClient, transportFactory, ctx.V2Pipeline ?? throw new InvalidOperationException("V2Pipeline is not set."), ctx.Logger, ct).ConfigureAwait(false);
        } else {
            var coreParams = BuildCoreParams(ctx, baseUrl, orgUUID, title, httpClient);
            ctx.Handle = await BridgeRemoteCore.InitBridgeCoreAsync(
                coreParams, httpClient, ctx.FileSystem, transportFactory, ctx.V1Pipeline ?? throw new InvalidOperationException("V1Pipeline is not set."), ctx.Logger, ct).ConfigureAwait(false);
        }

        await next(ctx, ct).ConfigureAwait(false);
    }

    private static V2BridgeParams BuildV2Params(BridgeInitGateContext ctx, string baseUrl, string orgUUID, string title) =>
        new() {
            BaseUrl = baseUrl,
            OrgUUID = orgUUID,
            Title = title,
            GetAccessToken = ctx.GetAccessToken,
            OnInboundMessage = ctx.Options.OnInboundMessage,
            OnUserMessage = BridgeInit.CreateOnUserMessage(ctx.Options, baseUrl, ctx.GetAccessToken),
            OnPermissionResponse = ctx.Options.OnPermissionResponse,
            OnInterrupt = ctx.Options.OnInterrupt,
            OnSetModel = ctx.Options.OnSetModel,
            OnSetMaxThinkingTokens = ctx.Options.OnSetMaxThinkingTokens,
            OnSetPermissionMode = ctx.Options.OnSetPermissionMode,
            OnStateChange = ctx.Options.OnStateChange,
            OutboundOnly = ctx.Options.OutboundOnly,
            Tags = ctx.Options.Tags,
            InitialMessages = ctx.Options.InitialMessages,
            InitialHistoryCap = 200,
            GetTrustedDeviceToken = ctx.Options.GetTrustedDeviceToken,
        };

    private static BridgeCoreParams BuildCoreParams(
        BridgeInitGateContext ctx, string baseUrl, string orgUUID, string title, HttpClient httpClient) =>
        new() {
            Dir = DirectoryPath.From(Environment.CurrentDirectory),
            MachineName = Environment.MachineName,
            Branch = "main",
            Title = title,
            BaseUrl = baseUrl,
            SessionIngressUrl = BridgeInit.ResolveSessionIngressUrl(baseUrl),
            WorkerType = "tengu",
            GetAccessToken = ctx.GetAccessToken,
            CreateSession = (EnvironmentId envId, string sessionTitle, string? gitRepoUrl, string token, CancellationToken cts) =>
                BridgeInit.CreateSessionViaApiAsync(baseUrl, token, envId, sessionTitle, httpClient, cts),
            ArchiveSession = (sid, cts) =>
                BridgeSessionApi.ArchiveAsync(SessionId.From(sid), baseUrl, ctx.GetAccessToken() ?? throw new InvalidOperationException("AccessToken is not available."),
                    orgUUID, 30000, httpClient, cts),
            OnInboundMessage = ctx.Options.OnInboundMessage,
            OnUserMessage = BridgeInit.CreateOnUserMessage(ctx.Options, baseUrl, ctx.GetAccessToken),
            OnPermissionResponse = ctx.Options.OnPermissionResponse,
            OnInterrupt = ctx.Options.OnInterrupt,
            OnSetModel = ctx.Options.OnSetModel,
            OnSetMaxThinkingTokens = ctx.Options.OnSetMaxThinkingTokens,
            OnSetPermissionMode = ctx.Options.OnSetPermissionMode,
            OnStateChange = ctx.Options.OnStateChange,
            OutboundOnly = ctx.Options.OutboundOnly,
            Tags = ctx.Options.Tags,
            InitialMessages = ctx.Options.InitialMessages,
            InitialHistoryCap = 200,
            Perpetual = ctx.Options.Perpetual,
            GetTrustedDeviceToken = ctx.Options.GetTrustedDeviceToken,
        };
}