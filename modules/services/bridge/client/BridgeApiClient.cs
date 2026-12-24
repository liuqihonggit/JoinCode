namespace Core.Bridge;

/// <summary>
/// Bridge API 客户端 - 远程 Bridge API 通信客户端
/// 使用 JsonSerializer + JsonContext 实现 AOT 兼容的 JSON 序列化
/// </summary>
public sealed partial class BridgeApiClient : ServiceEntity, IDisposable {
    /// <summary>对齐 TS 端 anthropic-beta header — 与 BridgeSessionApi.BetaHeader 一致</summary>
    private const string BetaHeader = "ccr-byoc-2025-07-29";

    private readonly HttpClient _httpClient;
    private readonly BridgeApiOptions _options;
    private readonly ILogger<BridgeApiClient>? _logger;
    private readonly BridgeRequestExecutor _requestExecutor;
    private int _isDisposed;

    /// <summary>
    /// 暴露内部 HttpClient 供 RegisterWorkerAsync 等需要独立 HTTP 调用的场景使用
    /// </summary>
    internal HttpClient HttpClient => _httpClient;

    /// <summary>
    /// 外部 HttpClient 构造函数 — 用于测试和 BridgeMainCommand/BridgeRemoteCore 等需要自定义 HttpClient 的场景
    /// </summary>
    public BridgeApiClient(
        HttpClient httpClient,
        BridgeApiOptions options,
        ILogger<BridgeApiClient>? logger = null) {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger;
        _requestExecutor = new BridgeRequestExecutor(_options, logger);
        InitializeHttpClient();
    }

    /// <summary>
    /// DI 构造函数 — 从 BridgeConfig 自动创建 HttpClient 和 BridgeApiOptions
    /// 这是 DI 容器唯一可见的 public 构造函数（另一个改为 internal 以避免歧义）
    /// </summary>
    public BridgeApiClient(
        BridgeConfig? config = null,
        BridgeApiOptions? options = null,
        ILogger<BridgeApiClient>? logger = null) {
        _options = options ?? new BridgeApiOptions(config ?? new BridgeConfig());
        _httpClient = new HttpClient { Timeout = _options.Timeout };
        _logger = logger;
        _requestExecutor = new BridgeRequestExecutor(_options, logger);
        InitializeHttpClient();
    }

    private void InitializeHttpClient() {
        _httpClient.BaseAddress = new Uri(_options.BaseUrl);
        _httpClient.Timeout = _options.Timeout;

        // OAuth 启用时不设置静态 Authorization header — 每次请求动态获取 token
        // 未启用时保持旧行为：构造时固定 ApiKey
        if (!_options.IsOAuthRetryEnabled && !string.IsNullOrEmpty(_options.ApiKey)) {
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {_options.ApiKey}");
        }
    }

    /// <summary>
    /// 设置 Bridge Session API 请求头 — 认证 + anthropic-version + anthropic-beta + x-organization-uuid
    /// <para>对齐 TS 端 BridgeSessionApi headers,4处方法共用</para>
    /// </summary>
    private void SetBridgeSessionHeaders(HttpRequestMessage request) {
        _requestExecutor.SetAuthHeader(request);
        request.Headers.Add("anthropic-version", "2023-06-01");
        request.Headers.Add("anthropic-beta", BetaHeader);
        if (_options.OrgUUID is not null)
            request.Headers.Add("x-organization-uuid", _options.OrgUUID);
    }

    /// <summary>
    /// 健康检查 - 检查 API 是否可用
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否健康</returns>
    public async Task<bool> HealthCheckAsync(CancellationToken ct = default) {
        try {
            var response = await _httpClient.GetAsync("/health", ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[BridgeApiClient] 健康检查失败");
            return false;
        }
    }

    /// <summary>
    /// 获取会话列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>会话 ID 列表</returns>
    public async Task<IReadOnlyList<string>> GetSessionsAsync(CancellationToken ct = default) {
        return await _requestExecutor.SendWithRetryAsync(async token => {
            var response = await _httpClient.GetAsync("/sessions", token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            var data = RelaxedJsonSerializer.Deserialize(json, BridgeJsonContext.Default.BridgeClientsData);
            return (IReadOnlyList<string>)(data?.Clients ?? new List<string>());
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 创建会话
    /// </summary>
    /// <param name="clientInfo">客户端信息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>连接数据</returns>
    public async Task<BridgeConnectedData?> CreateSessionAsync(
        ClientInfo clientInfo,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(clientInfo);

        return await _requestExecutor.SendWithRetryAsync(async token => {
            var json = JsonSerializer.Serialize(clientInfo, BridgeJsonContext.Default.ClientInfo);
            using var content = new StringContent(json, Encoding.UTF8, HttpContentType.ApplicationJson.ToValue());

            var response = await _httpClient.PostAsync("/sessions", content, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var responseJson = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            return RelaxedJsonSerializer.Deserialize(responseJson, BridgeJsonContext.Default.BridgeConnectedData);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 关闭会话
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="ct">取消令牌</param>
    public async Task CloseSessionAsync(SessionId sessionId, CancellationToken ct = default) {
                await _requestExecutor.SendWithRetryAsync(async token => {
            var response = await _httpClient.DeleteAsync($"/sessions/{sessionId}", token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return true;
        }, ct).ConfigureAwait(false);
    }

    #region CCR 专用 API 方法 — 对齐 TS 端 bridgeApi.ts

    /// <summary>
    /// 注册 Bridge 环境 — 对齐 TS 端 registerBridgeEnvironment
    /// POST /v1/environments/bridge
    /// TS 端使用 withOAuthRetry（accessToken 认证）
    /// </summary>
    public async Task<BridgeEnvironmentRegistrationResponse?> RegisterBridgeEnvironmentAsync(
        BridgeEnvironmentRegistration registration,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(registration);

        return await _requestExecutor.SendWithOAuthAndNetworkRetryAsync(async token => {
            var json = JsonSerializer.Serialize(registration, BridgeJsonContext.Default.BridgeEnvironmentRegistration);
            using var content = new StringContent(json, Encoding.UTF8, HttpContentType.ApplicationJson.ToValue());

            using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/environments/bridge") { Content = content };
            _requestExecutor.SetAuthHeader(request);

            var response = await _httpClient.SendAsync(request, token).ConfigureAwait(false);

            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) {
                throw new BridgeFatalError("Authentication failed", (int)response.StatusCode, "auth_error");
            }

            response.EnsureSuccessStatusCode();

            var responseJson = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            return RelaxedJsonSerializer.Deserialize(responseJson, BridgeJsonContext.Default.BridgeEnvironmentRegistrationResponse);
        }, useOAuthRetry: true, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 轮询工作 — 对齐 TS 端 pollForWork
    /// GET /v1/environments/bridge/{environmentId}/work/poll
    /// 长轮询：服务器在有工作可用时才返回，否则保持连接直到超时
    /// </summary>
    public async Task<BridgeWorkItem?> PollForWorkAsync(
        EnvironmentId environmentId,
        CancellationToken ct = default,
        int? reclaimOlderThanMs = null) {
        ArgumentNullException.ThrowIfNull(environmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentId.Value);

        if (!BridgeApiErrors.ValidateBridgeId(environmentId.Value)) {
            throw new ArgumentException("bridgeId must match pattern: ^[a-zA-Z0-9_-]+$");
        }

        try {
            // 对齐 TS 端: reclaim_older_than_ms 作为 URL 查询参数
            var url = $"/v1/environments/bridge/{environmentId}/work/poll";
            if (reclaimOlderThanMs.HasValue) {
                url += $"?reclaim_older_than_ms={reclaimOlderThanMs.Value}";
            }

            var response = await _httpClient.GetAsync(
                url,
                HttpCompletionOption.ResponseHeadersRead,
                ct).ConfigureAwait(false);

            // 对齐 TS 端: validateStatus: s < 500 — 4xx 由 HandleErrorStatus 处理，5xx 重试
            if ((int)response.StatusCode >= 500) {
                response.EnsureSuccessStatusCode();
            }

            // 对齐 TS 端: handleErrorStatus — 401/403/404/410/429 分层处理
            if ((int)response.StatusCode is >= 400 and < 500) {
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                BridgeApiErrors.HandleErrorStatus((int)response.StatusCode, body, "Poll", _logger);
            }

            // 204 No Content 表示没有可用工作
            if (response.StatusCode == System.Net.HttpStatusCode.NoContent) {
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return RelaxedJsonSerializer.Deserialize(json, BridgeJsonContext.Default.BridgeWorkItem);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            // 正常取消，返回 null
            return null;
        }
    }

    /// <summary>
    /// 确认工作 — 对齐 TS 端 acknowledgeWork
    /// POST /v1/environments/bridge/{environmentId}/work/{workId}/ack
    /// TS 端使用 session_ingress_token 作为 Bearer 认证
    /// </summary>
    public async Task AcknowledgeWorkAsync(
        EnvironmentId environmentId,
        WorkId workId,
        string? sessionToken = null,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(environmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(workId.Value);

        if (!BridgeApiErrors.ValidateBridgeId(environmentId.Value) || !BridgeApiErrors.ValidateBridgeId(workId.Value)) {
            throw new ArgumentException("bridgeId and workId must match pattern: ^[a-zA-Z0-9_-]+$");
        }

        await _requestExecutor.SendWithRetryAsync(async token => {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"/v1/environments/bridge/{environmentId}/work/{workId.Value}/ack");

            // 对齐 TS 端: sessionToken 作为 Authorization Bearer header
            if (!string.IsNullOrEmpty(sessionToken)) {
                request.Headers.Add("Authorization", $"Bearer {sessionToken}");
            }

            var response = await _httpClient.SendAsync(request, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return true;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 停止工作 — 对齐 TS 端 stopWork
    /// POST /v1/environments/bridge/{environmentId}/work/{workId}/stop
    /// TS 端使用 withOAuthRetry（accessToken 认证）
    /// </summary>
    public async Task StopWorkAsync(
        EnvironmentId environmentId,
        WorkId workId,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(environmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(workId.Value);

        if (!BridgeApiErrors.ValidateBridgeId(environmentId.Value) || !BridgeApiErrors.ValidateBridgeId(workId.Value)) {
            throw new ArgumentException("bridgeId and workId must match pattern: ^[a-zA-Z0-9_-]+$");
        }

        await _requestExecutor.SendWithOAuthAndNetworkRetryAsync(async token => {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"/v1/environments/bridge/{environmentId}/work/{workId.Value}/stop");
            _requestExecutor.SetAuthHeader(request);

            var response = await _httpClient.SendAsync(request, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return true;
        }, useOAuthRetry: true, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 注销 Bridge 环境 — 对齐 TS 端 deregisterEnvironment
    /// DELETE /v1/environments/bridge/{environmentId}
    /// TS 端使用 withOAuthRetry（accessToken 认证）
    /// </summary>
    public async Task DeregisterEnvironmentAsync(
        EnvironmentId environmentId,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(environmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentId.Value);

        if (!BridgeApiErrors.ValidateBridgeId(environmentId.Value)) {
            throw new ArgumentException("bridgeId must match pattern: ^[a-zA-Z0-9_-]+$");
        }

        await _requestExecutor.SendWithOAuthAndNetworkRetryAsync(async token => {
            using var request = new HttpRequestMessage(HttpMethod.Delete,
                $"/v1/environments/bridge/{environmentId}");
            _requestExecutor.SetAuthHeader(request);

            var response = await _httpClient.SendAsync(request, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return true;
        }, useOAuthRetry: true, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 归档会话 — 对齐 TS 端 archiveSession
    /// POST /v1/sessions/{sessionId}/archive
    /// TS 端使用 withOAuthRetry（accessToken 认证）
    /// 对齐 TS 端 headers: anthropic-version + anthropic-beta + x-organization-uuid
    /// </summary>
    public async Task ArchiveSessionAsync(
        SessionId sessionId,
        CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId.Value);

        if (!BridgeApiErrors.ValidateBridgeId(sessionId.Value)) {
            throw new ArgumentException("sessionId must match pattern: ^[a-zA-Z0-9_-]+$");
        }

        await _requestExecutor.SendWithOAuthAndNetworkRetryAsync(async token => {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"/v1/sessions/{sessionId}/archive");
            SetBridgeSessionHeaders(request);

            var response = await _httpClient.SendAsync(request, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return true;
        }, useOAuthRetry: true, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 重连会话 — 对齐 TS 端 reconnectSession
    /// POST /v1/environments/bridge/{environmentId}/sessions/{sessionId}/bridge/reconnect
    /// TS 端使用 withOAuthRetry（accessToken 认证）
    /// </summary>
    public async Task<BridgeReconnectResponse?> ReconnectSessionAsync(
        EnvironmentId environmentId,
        SessionId sessionId,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(environmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId.Value);

        if (!BridgeApiErrors.ValidateBridgeId(environmentId.Value) || !BridgeApiErrors.ValidateBridgeId(sessionId.Value)) {
            throw new ArgumentException("environmentId and sessionId must match pattern: ^[a-zA-Z0-9_-]+$");
        }

        return await _requestExecutor.SendWithOAuthAndNetworkRetryAsync(async token => {
            var request = new BridgeReconnectRequest {
                EnvironmentId = environmentId,
                SessionId = sessionId
            };

            var json = JsonSerializer.Serialize(request, BridgeJsonContext.Default.BridgeReconnectRequest);
            using var content = new StringContent(json, Encoding.UTF8, HttpContentType.ApplicationJson.ToValue());

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post,
                $"/v1/environments/bridge/{environmentId}/sessions/{sessionId}/bridge/reconnect") { Content = content };
            _requestExecutor.SetAuthHeader(httpRequest);

            var response = await _httpClient.SendAsync(httpRequest, token).ConfigureAwait(false);

            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) {
                throw new BridgeFatalError("Authentication failed during reconnect", (int)response.StatusCode, "auth_error");
            }

            response.EnsureSuccessStatusCode();

            var responseJson = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            return RelaxedJsonSerializer.Deserialize(responseJson, BridgeJsonContext.Default.BridgeReconnectResponse);
        }, useOAuthRetry: true, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 工作心跳 — 对齐 TS 端 heartbeatWork
    /// POST /v1/environments/bridge/{environmentId}/work/{workId}/heartbeat
    /// 延长工作租约，防止超时
    /// TS 端使用 session_ingress_token 作为 Bearer 认证
    /// </summary>
    public async Task<BridgeHeartbeatResponse?> HeartbeatWorkAsync(
        EnvironmentId environmentId,
        WorkId workId,
        string? sessionToken = null,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(environmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(workId.Value);

        if (!BridgeApiErrors.ValidateBridgeId(environmentId.Value) || !BridgeApiErrors.ValidateBridgeId(workId.Value)) {
            throw new ArgumentException("bridgeId and workId must match pattern: ^[a-zA-Z0-9_-]+$");
        }

        try {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"/v1/environments/bridge/{environmentId}/work/{workId.Value}/heartbeat");

            // 对齐 TS 端: sessionToken 作为 Authorization Bearer header
            if (!string.IsNullOrEmpty(sessionToken)) {
                request.Headers.Add("Authorization", $"Bearer {sessionToken}");
            }

            var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);

            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) {
                throw new BridgeFatalError("Authentication failed during heartbeat", (int)response.StatusCode, "auth_error");
            }

            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return RelaxedJsonSerializer.Deserialize(json, BridgeJsonContext.Default.BridgeHeartbeatResponse);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return null;
        }
    }

    /// <summary>
    /// 发送权限响应事件 — 对齐 TS 端 sendPermissionResponseEvent
    /// POST /v1/sessions/{sessionId}/events
    /// </summary>
    public async Task SendPermissionResponseEventAsync(
        SessionId sessionId,
        BridgePermissionResponseEvent permissionEvent,
        CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId.Value);
        ArgumentNullException.ThrowIfNull(permissionEvent);

        if (!BridgeApiErrors.ValidateBridgeId(sessionId.Value)) {
            throw new ArgumentException("sessionId must match pattern: ^[a-zA-Z0-9_-]+$");
        }

        await _requestExecutor.SendWithRetryAsync(async token => {
            var json = JsonSerializer.Serialize(permissionEvent, BridgeJsonContext.Default.BridgePermissionResponseEvent);
            using var content = new StringContent(json, Encoding.UTF8, HttpContentType.ApplicationJson.ToValue());

            var response = await _httpClient.PostAsync(
                $"/v1/sessions/{sessionId}/events",
                content, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return true;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 验证 Bridge ID 格式 — 对齐 TS 端 validateBridgeId
    /// 防止路径遍历攻击
    /// </summary>
    /// <summary>
    /// 获取会话标题 — 对齐 TS 端 fetchSessionTitle → getBridgeSession
    /// GET /v1/sessions/{sessionId} → 提取 title 字段
    /// </summary>
    public async Task<string?> GetSessionTitleAsync(
        SessionId sessionId,
        CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId.Value);

        if (!BridgeApiErrors.ValidateBridgeId(sessionId.Value)) {
            return null;
        }

        try {
            return await _requestExecutor.SendWithOAuthAndNetworkRetryAsync(async token => {
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    $"/v1/sessions/{sessionId}");
                SetBridgeSessionHeaders(request);

                var response = await _httpClient.SendAsync(request, token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode) {
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                var data = RelaxedJsonSerializer.Deserialize(json, BridgeJsonContext.Default.DictionaryStringJsonElement);
                if (data is not null && data.TryGetValue("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String) {
                    return titleEl.GetString();
                }

                return null;
            }, useOAuthRetry: true, ct).ConfigureAwait(false);
        } catch {
            return null;
        }
    }

    /// <summary>
    /// 获取会话详情 — 对齐 TS 端 getBridgeSession
    /// GET /v1/sessions/{sessionId} → 返回 environment_id 等字段
    /// 用于 resume 流程获取 reuseEnvironmentId
    /// </summary>
    public async Task<EnvironmentId?> GetBridgeSessionEnvironmentIdAsync(
        SessionId sessionId,
        CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId.Value);

        if (!BridgeApiErrors.ValidateBridgeId(sessionId.Value)) {
            return null;
        }

        try {
            return await _requestExecutor.SendWithOAuthAndNetworkRetryAsync(async token => {
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    $"/v1/sessions/{sessionId}");
                SetBridgeSessionHeaders(request);

                var response = await _httpClient.SendAsync(request, token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode) {
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                var data = RelaxedJsonSerializer.Deserialize(json, BridgeJsonContext.Default.DictionaryStringJsonElement);
                if (data is not null && data.TryGetValue("environment_id", out var envIdEl) && envIdEl.ValueKind == JsonValueKind.String) {
                    return EnvironmentId.From(envIdEl.GetString());
                }

                return null;
            }, useOAuthRetry: true, ct).ConfigureAwait(false);
        } catch {
            return null;
        }
    }

    /// <summary>
    /// 更新会话标题 — 对齐 TS 端 updateBridgeSessionTitle
    /// PATCH /v1/sessions/{sessionId} body={title}
    /// 错误静默处理（best-effort）
    /// </summary>
    public async Task UpdateSessionTitleAsync(
        SessionId sessionId,
        string title,
        CancellationToken ct = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId.Value);

        if (string.IsNullOrWhiteSpace(title)) return;

        if (!BridgeApiErrors.ValidateBridgeId(sessionId.Value)) {
            return;
        }

        try {
            await _requestExecutor.SendWithOAuthAndNetworkRetryAsync(async token => {
                var body = new Dictionary<string, string> { ["title"] = title };
                var json = JsonSerializer.Serialize(body, BridgeJsonContext.Default.DictionaryStringString);
                using var content = new StringContent(json, Encoding.UTF8, HttpContentType.ApplicationJson.ToValue());

                using var request = new HttpRequestMessage(HttpMethod.Patch,
                    $"/v1/sessions/{sessionId}") { Content = content };
                SetBridgeSessionHeaders(request);

                var response = await _httpClient.SendAsync(request, token).ConfigureAwait(false);

                // 对齐 TS 端: validateStatus: s < 500 — 4xx 静默，5xx 重试
                if ((int)response.StatusCode >= 500) {
                    response.EnsureSuccessStatusCode();
                }

                return true;
            }, useOAuthRetry: true, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            // 对齐 TS 端: 错误静默吞掉 — 标题同步是 best-effort，但保留日志可见性
            _logger?.LogDebug(ex, "[BridgeApiClient] 会话标题同步失败");
        }
    }

    #endregion

    #region 错误处理转发 — 委托给 BridgeApiErrors

    /// <summary>
    /// 判断 errorType 是否为过期类型 — 委托给 BridgeApiErrors
    /// </summary>
    public static bool IsExpiredErrorType(string? errorType)
        => BridgeApiErrors.IsExpiredErrorType(errorType);

    /// <summary>
    /// 判断 403 是否可抑制 — 委托给 BridgeApiErrors
    /// </summary>
    public static bool IsSuppressible403(BridgeFatalError err)
        => BridgeApiErrors.IsSuppressible403(err);

    #endregion

    /// <summary>
    /// 释放资源 — 释放内部 HttpClient
    /// </summary>
    public override void Dispose() {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) {
            return;
        }

        _httpClient.Dispose();
        base.Dispose();
    }
}
