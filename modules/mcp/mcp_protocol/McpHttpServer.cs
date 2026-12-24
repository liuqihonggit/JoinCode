namespace McpProtocol;

/// <summary>
/// MCP Streamable HTTP 服务端 — 对齐 2025-11-25 规范:单端点 POST/GET/DELETE,
/// 支持无状态(不分配 session)和有状态(分配 MCP-Session-Id + session 存储)双模式。
/// 复用 McpServer.ProcessMessageAsync 处理 JSON-RPC 消息。使用 HttpListener(无需 AspNetCore 依赖)。
/// </summary>
public sealed class McpHttpServer : ServiceEntity {
    private readonly McpServer _server;
    private readonly HttpListener _listener;
    private readonly McpSessionRegistry _sessions = new();
    private readonly bool _statelessMode;
    private readonly FrozenSet<string> _allowedOrigins;
    private readonly McpAuthToken _authToken;
    private volatile CancellationTokenSource? _cts;

    /// <summary>鉴权令牌 — 客户端必须携带（Authorization: Bearer 或 Mcp-Token 头），serve 启动时打印给调用方</summary>
    public McpAuthToken AuthToken => _authToken;

    /// <summary>
    /// 请求体最大字节数 — C3 DoS 防护:超限返回 413 + 引导文案。默认 10MB。
    /// </summary>
    public long MaxRequestBodyBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>
    /// 创建 MCP HTTP 服务端
    /// </summary>
    /// <param name="server">底层 MCP 服务器(提供工具/资源/提示处理)</param>
    /// <param name="prefix">监听前缀,如 http://localhost:8080/mcp/</param>
    /// <param name="statelessMode">无状态模式(默认 true):不分配 MCP-Session-Id,每个请求自包含</param>
    /// <param name="allowedOrigins">允许的 Origin 列表(Origin 校验防 DNS rebinding);null/空则允许所有</param>
    /// <param name="authToken">鉴权令牌;null 则自动生成(暴露在 <see cref="AuthToken"/>);空串抛异常(禁止关闭鉴权)</param>
    public McpHttpServer(McpServer server, string prefix, bool statelessMode = true, IEnumerable<string>? allowedOrigins = null, string? authToken = null)
        : base(nameof(McpHttpServer)) {
        _server = server ?? throw new ArgumentNullException(nameof(server));
        if (string.IsNullOrWhiteSpace(prefix)) throw new ArgumentException("监听前缀不能为空", nameof(prefix));
        _statelessMode = statelessMode;
        _allowedOrigins = (allowedOrigins ?? []).ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        _authToken = authToken is null ? McpAuthToken.New() : McpAuthToken.For(authToken);
        _listener = new HttpListener();
        _listener.Prefixes.Add(prefix);
    }

    /// <summary>启动监听(不进入循环)— 用于探测 HttpListener 是否可用</summary>
    public void Start() {
        _listener.Start();
    }

    /// <summary>运行服务端,直到 cancellationToken 取消</summary>
    public async Task RunAsync(CancellationToken cancellationToken = default) {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Interlocked.Exchange(ref _cts, cts)?.Dispose();
        if (!_listener.IsListening) _listener.Start();

        while (!cts.Token.IsCancellationRequested) {
            HttpListenerContext? context;
            try {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            } catch (HttpListenerException) when (cts.Token.IsCancellationRequested) {
                break;
            }

            _ = HandleRequestAsync(context, cts.Token);
        }
    }

    /// <summary>停止服务端</summary>
    public void Stop() {
        _cts?.Cancel();
        if (_listener.IsListening) _listener.Stop();
    }

    /// <summary>当前活跃会话数(有状态模式)</summary>
    public int ActiveSessionCount => _sessions.ActiveSessionCount;

    /// <summary>是否无状态模式</summary>
    public bool IsStatelessMode => _statelessMode;

    private async Task HandleRequestAsync(HttpListenerContext ctx, CancellationToken ct) {
        try {
            if (!ValidateAuth(ctx)) {
                WriteUnauthorized(ctx);
                return;
            }

            if (!ValidateOrigin(ctx)) {
                ctx.Response.StatusCode = 403;
                ctx.Response.Close();
                return;
            }

            var method = ctx.Request.HttpMethod.ToUpperInvariant();
            switch (method) {
                case "POST":
                await HandlePostAsync(ctx, ct).ConfigureAwait(false);
                break;
                case "GET":
                await HandleGetAsync(ctx, ct).ConfigureAwait(false);
                break;
                case "DELETE":
                HandleDelete(ctx);
                break;
                default:
                ctx.Response.StatusCode = 405;
                ctx.Response.Close();
                break;
            }
        } catch (OperationCanceledException) {
        } catch (ObjectDisposedException) {
            Console.WriteLine("McpHttpServer: 取消令牌已释放,请求中断");
        } catch (Exception) {
            Console.WriteLine("McpHttpServer: 处理请求异常,尝试返回 500");
            try {
                ctx.Response.StatusCode = 500;
                ctx.Response.Close();
            } catch (Exception) {
                Console.WriteLine("McpHttpServer: 响应关闭失败已忽略");
            }
        }
    }

    private async Task HandlePostAsync(HttpListenerContext ctx, CancellationToken ct) {
        var sessionId = global::JoinCode.Abstractions.Ids.SessionId.From(ctx.Request.Headers["Mcp-Session-Id"]);

        // 有状态模式:带 session 但不存在 → 404(会话过期)
        if (!_statelessMode && !sessionId.IsEmpty && !_sessions.Contains(sessionId)) {
            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
            return;
        }

        // C3 DoS 防护: Content-Length 超限 → 413 + 引导文案
        var contentLength = ctx.Request.ContentLength64;
        if (contentLength > 0 && contentLength > MaxRequestBodyBytes) {
            WritePayloadTooLarge(ctx);
            return;
        }

        var body = await ReadRequestBodyAsync(ctx.Request, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(body)) {
            ctx.Response.StatusCode = 400;
            ctx.Response.Close();
            return;
        }

        var response = await _server.ProcessMessageAsync(body, ct).ConfigureAwait(false);

        if (response == null) {
            ctx.Response.StatusCode = 202;
            ctx.Response.Close();
            return;
        }

        // 有状态模式:initialize 请求响应分配新 session
        if (!_statelessMode && IsInitializeRequest(body)) {
            var newSessionId = GenerateSessionId();
            _sessions.Register(global::JoinCode.Abstractions.Ids.SessionId.From(newSessionId));
            ctx.Response.Headers["Mcp-Session-Id"] = newSessionId;
        }

        var json = McpJsonSerializer.Serialize(response);
        var bytes = Encoding.UTF8.GetBytes(json);
        ctx.Response.ContentType = "application/json";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
        ctx.Response.Close();
    }

    private async Task HandleGetAsync(HttpListenerContext ctx, CancellationToken ct) {
        // 无状态模式或无 session → 不支持 GET SSE 推送
        var sessionId = global::JoinCode.Abstractions.Ids.SessionId.From(ctx.Request.Headers["Mcp-Session-Id"]);
        if (_statelessMode || sessionId.IsEmpty) {
            ctx.Response.StatusCode = 405;
            ctx.Response.Close();
            return;
        }

        if (!_sessions.Contains(sessionId)) {
            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
            return;
        }

        // 开 SSE 流推送服务端通知 — 对齐 2025-11-25 规范
        ctx.Response.ContentType = "text/event-stream";
        ctx.Response.Headers["Cache-Control"] = "no-cache";
        ctx.Response.SendChunked = true;

        var eventQueue = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var eventId = 0;
        void OnNotification(object? s, McpServerNotificationEventArgs e) {
            var notification = new JsonRpcNotification { Method = e.Method };
            eventQueue.Enqueue(McpJsonSerializer.Serialize(notification));
        }

        using var notificationSubscription = _server.SubscribeNotificationReceived(OnNotification);
        try {
            await using var writer = ctx.Response.OutputStream.AsUtf8Writer();
            writer.AutoFlush = true;
            await writer.WriteLineAsync("retry: 3000").ConfigureAwait(false);
            await writer.FlushAsync(ct).ConfigureAwait(false);

            while (!ct.IsCancellationRequested) {
                if (eventQueue.TryDequeue(out var json)) {
                    eventId++;
                    await writer.WriteLineAsync($"id: {eventId}").ConfigureAwait(false);
                    await writer.WriteLineAsync($"data: {json}").ConfigureAwait(false);
                    await writer.WriteLineAsync().ConfigureAwait(false);
                    await writer.FlushAsync(ct).ConfigureAwait(false);
                } else {
                    await Task.Delay(FeatureFlagCatalog.GetTimeSpan("McpHttpServer.DelayMs"), ct).ConfigureAwait(false);
                }
            }
        } catch (OperationCanceledException) { }
        ctx.Response.Close();
    }

    private void HandleDelete(HttpListenerContext ctx) {
        var sessionId = global::JoinCode.Abstractions.Ids.SessionId.From(ctx.Request.Headers["Mcp-Session-Id"]);
        if (!sessionId.IsEmpty) {
            _sessions.Remove(sessionId);
        }
        ctx.Response.StatusCode = 204;
        ctx.Response.Close();
    }

    /// <summary>token 鉴权校验 — 所有 method 全覆盖（ADR 0138: 默认 token 鉴权，无豁免）</summary>
    private bool ValidateAuth(HttpListenerContext ctx) {
        var headers = new List<KeyValuePair<string, string>>(ctx.Request.Headers.Count);
        foreach (var key in ctx.Request.Headers.AllKeys) {
            var value = ctx.Request.Headers[key];
            if (key is not null && value is not null)
                headers.Add(new KeyValuePair<string, string>(key, value));
        }
        return McpAuthToken.TryValidate(headers, _authToken.Value, out _);
    }

    /// <summary>401 响应 — 带 WWW-Authenticate 与引导文案（AGENTS.md 规则9: 拒绝必须带怎么做）</summary>
    private void WriteUnauthorized(HttpListenerContext ctx) {
        const string reason =
            "MCP serve token 鉴权失败: 客户端未携带或携带了错误 token。"
            + "在请求头加 'Authorization: Bearer <token>' 或 'Mcp-Token: <token>'，token 见 serve 启动输出的 Mcp-Token 行";
        var body = Encoding.UTF8.GetBytes(reason);
        ctx.Response.StatusCode = 401;
        ctx.Response.Headers["WWW-Authenticate"] = "Bearer realm=\"mcp\"";
        ctx.Response.ContentType = "application/json";
        ctx.Response.ContentLength64 = body.Length;
        ctx.Response.OutputStream.Write(body, 0, body.Length);
        ctx.Response.Close();
    }

    /// <summary>413 响应 — 请求体超限 + 引导文案（C3 DoS 防护, AGENTS.md 规则9）</summary>
    private void WritePayloadTooLarge(HttpListenerContext ctx) {
        var reason = $"MCP 请求体过大: Content-Length {ctx.Request.ContentLength64} 超过上限 {MaxRequestBodyBytes} 字节。"
            + "请减小请求体体积(如分批传输或压缩),或联系管理员调整 MaxRequestBodyBytes 上限";
        var body = Encoding.UTF8.GetBytes(reason);
        ctx.Response.StatusCode = 413;
        ctx.Response.ContentType = "application/json";
        ctx.Response.ContentLength64 = body.Length;
        ctx.Response.OutputStream.Write(body, 0, body.Length);
        ctx.Response.Close();
    }

    private bool ValidateOrigin(HttpListenerContext ctx) {
        if (_allowedOrigins.Count == 0) return true;
        var origin = ctx.Request.Headers["Origin"];
        if (string.IsNullOrEmpty(origin)) return true;
        return _allowedOrigins.Contains(origin);
    }

    internal static bool IsInitializeRequest(string body) {
        return body.Contains("\"method\"", StringComparison.Ordinal)
            && body.Contains("\"initialize\"", StringComparison.Ordinal);
    }

    private static string GenerateSessionId() {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    }

    private static async Task<string> ReadRequestBodyAsync(HttpListenerRequest request, CancellationToken ct) {
        using var reader = request.InputStream.AsUtf8Reader();
        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
    }

    /// <summary>释放资源 — 停止监听器、释放取消令牌并关闭 HttpListener。</summary>
    public override void Dispose() {
        var cts = Interlocked.Exchange(ref _cts, null);
        cts?.Cancel();
        if (_listener.IsListening) _listener.Stop();
        _listener.Close();
        cts?.Dispose();
        base.Dispose();
    }
}