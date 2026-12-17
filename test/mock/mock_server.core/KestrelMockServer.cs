namespace MockServer.Core;

public sealed class KestrelMockServer : IHttpMockServer {
    private readonly IResponseStrategy _responseStrategy;
    private readonly ICacheSimulator _cacheSimulator;
    private readonly int _port;
    private readonly ILogger? _logger;
    private readonly string _serverName;
    private ImmutableList<CapturedRequest> _capturedRequests = ImmutableList<CapturedRequest>.Empty;
    private int _requestIndex;
    private WebApplication? _app;
    private Task? _runTask;
    private readonly CancellationTokenSource _cts = new();
    private IHostApplicationLifetime? _appLifetime;
    private string _dumpDir = string.Empty;
    private readonly MockServerController _controller = new();
    private HttpClient? _recordingClient;

    /// <summary>获取服务器 URL。</summary>
    public string Url { get; private set; } = string.Empty;
    /// <summary>获取服务器统计信息。</summary>
    public MockServerStats Stats { get; } = new();

    /// <summary>
    /// 模型清单端点返回的模型 ID — 非空时注册 GET /models 与 GET /v1/models（OpenAI 兼容格式）。
    /// <para>必须在 <see cref="StartAsync"/> 之前赋值；空列表保持未注册（请求仍落到 POST 通配 → 405）。</para>
    /// </summary>
    public IReadOnlyList<string> Models { get; set; } = [];

    /// <summary>获取控制面控制器 — 运行时注入响应、录制回放、状态查询。</summary>
    public MockServerController Controller => _controller;
    public event Action? ShutdownRequested;

    /// <summary>构造 Kestrel 模拟服务器。</summary>
    /// <param name="responseStrategy">响应策略。</param>
    /// <param name="cacheSimulator">缓存模拟器。</param>
    /// <param name="port">监听端口,0 表示自动分配。</param>
    /// <param name="logger">日志记录器。</param>
    /// <param name="serverName">服务器名称。</param>
    public KestrelMockServer(
        IResponseStrategy responseStrategy,
        ICacheSimulator cacheSimulator,
        int port = 0,
        ILogger? logger = null,
        string serverName = "MockServer") {
        ArgumentNullException.ThrowIfNull(responseStrategy);
        ArgumentNullException.ThrowIfNull(cacheSimulator);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);

        _responseStrategy = responseStrategy;
        _cacheSimulator = cacheSimulator;
        _port = port == 0 ? GetAvailablePort() : port;
        _logger = logger;
        _serverName = serverName;
    }

    private static int GetAvailablePort() {
        using var tcpListener = new TcpListener(IPAddress.Loopback, 0);
        tcpListener.Start();
        var port = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
        tcpListener.Stop();
        return port;
    }

    /// <summary>异步启动服务器。</summary>
    /// <param name="port">监听端口,0 表示使用构造时指定的端口。</param>
    public Task StartAsync(int port = 0) {
        _dumpDir = Path.Combine(Environment.CurrentDirectory, "tests", "MockServers", "MockServer.Core", "dumps", _serverName);
        Directory.CreateDirectory(_dumpDir);

        void Log(string msg) {
            Console.WriteLine(msg);
            System.Diagnostics.Trace.WriteLine(msg);
        }

        Log($"[{_serverName}] StartAsync called, port={_port}");

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls($"http://localhost:{_port}/");
        builder.Logging.ClearProviders();
        if (_logger is not null) {
            builder.Services.AddSingleton(_logger);
        }

        Log($"[{_serverName}] Building WebApplication...");
        var app = builder.Build();
        _app = app;
        _appLifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
        Log($"[{_serverName}] WebApplication built, mapping endpoints...");

        MapCoreAndModelEndpoints(app);
        MapPostCatchAllEndpoint(app);

        Url = $"http://localhost:{_port}/";

        var tcs = new TaskCompletionSource();
        _appLifetime.ApplicationStarted.Register(() => {
            Log($"[{_serverName}] ApplicationStarted fired!");
            tcs.TrySetResult();
        });

        _runTask = Task.Run(async () => {
            try {
                Log($"[{_serverName}] Calling _app.RunAsync()...");
                await _app.RunAsync().ConfigureAwait(true);
                Log($"[{_serverName}] _app.RunAsync() completed normally");
            } catch (Exception ex) {
                Log($"[{_serverName}] FATAL: Kestrel failed: {ex.GetType().Name}: {ex.Message}");
                tcs.TrySetException(ex);
            }
        });

        LogStartupBanner(Log);
        return tcs.Task;
    }

    private void LogStartupBanner(Action<string> log) {
        log($"[{_serverName}] ========================================");
        log($"[{_serverName}]   Server:    {_serverName}");
        log($"[{_serverName}]   URL:       {Url}");
        log($"[{_serverName}]   Port:      {_port}");
        log($"[{_serverName}]   Control:   {Url}__control__/dashboard|state|requests|inject|clear|script|record|replay");
        log($"[{_serverName}]   Dump Dir:  {_dumpDir}");
        log($"[{_serverName}] ========================================");
    }

    private void MapCoreAndModelEndpoints(WebApplication app) {
        app.MapGet("/shutdown", async (HttpContext ctx) => {
            Console.WriteLine($"[{_serverName}] Shutdown requested from {ctx.Connection.RemoteIpAddress}");
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"status\":\"shutting_down\"}");
            ShutdownRequested?.Invoke();
            _appLifetime?.StopApplication();
        });

        app.MapGet("/", async (HttpContext ctx) => {
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"status\":\"ok\"}");
        });

        RegisterControlEndpoints(app);

        // 模型清单端点（客户端启动拉取 /models 用）— 未配置模型时不注册，保持既有 405 行为
        if (Models.Count > 0) {
            async Task ServeModelsAsync(HttpContext ctx) {
                var payload = new MockModelsResponse { Data = [.. Models.Select(id => new MockModelItem { Id = id })] };
                Console.WriteLine($"[{_serverName}]   GET {ctx.Request.Path} → {Models.Count} models (mock catalog)");
                ctx.Response.ContentType = "application/json";
                await ctx.Response.Body.WriteAsync(
                    JsonSerializer.SerializeToUtf8Bytes(payload, MockServerJsonContext.Default.MockModelsResponse),
                    ctx.RequestAborted);
            }

            app.MapGet("/models", ServeModelsAsync);
            app.MapGet("/v1/models", ServeModelsAsync);
        }
    }

    private void MapPostCatchAllEndpoint(WebApplication app) {
        app.MapPost("{**path}", HandlePostRequestAsync);
    }

    private async Task HandlePostRequestAsync(HttpContext ctx) {
        using var reader = ctx.Request.Body.AsUtf8Reader();
        var body = await reader.ReadToEndAsync(ctx.RequestAborted);

        var path = ctx.Request.Path.Value ?? "";
        var requestIndex = Interlocked.Increment(ref _requestIndex) - 1;
        var captured = new CapturedRequest {
            Method = ctx.Request.Method,
            Path = path,
            Body = body,
            Headers = ctx.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString()),
            Index = requestIndex
        };

        using var requestJson = JsonDocument.Parse(body);
        var root = requestJson.RootElement;
        var cacheStats = _cacheSimulator.ComputeCacheStats(root);
        LogRequestDetails(ctx, path, body, requestIndex, root, cacheStats);

        await DumpConversationToFileAsync(requestIndex, body, cacheStats);
        RecordCapturedRequest(captured, cacheStats);
        ctx.Response.OnCompleted(() => {
            captured.ResponseStatusCode = ctx.Response.StatusCode;
            return Task.CompletedTask;
        });

        if (await HandleInjectionOrDirectModeAsync(ctx, path, body, root, requestIndex, captured)) {
            return;
        }

        _responseStrategy.OnRequestStarted(root);
        var responseDelayMs = _responseStrategy.GetResponseDelayMs(root);
        if (responseDelayMs > 0) {
            Console.WriteLine($"[{_serverName}]   Delay: {responseDelayMs}ms before response");
            await Task.Delay(responseDelayMs, ctx.RequestAborted);
        }

        // 两阶段工具加载: 首次请求只有 tool_groups(分组),没有 tool_descriptions(完整描述)
        if (await TryHandleToolDescriptionRequestAsync(ctx, root, requestIndex)) {
            return;
        }

        var statusCode = _responseStrategy.GetHttpStatusCode(root);
        if (statusCode != 200) {
            ctx.Response.StatusCode = statusCode;
            ctx.Response.ContentType = "application/json";
            var errorBody = _responseStrategy.BuildResponse(root, cacheStats);
            await ctx.Response.WriteAsync(errorBody, ctx.RequestAborted);
            return;
        }

        var isStream = root.TryGetProperty("stream", out var streamProp) && streamProp.ValueKind == JsonValueKind.True;
        if (isStream && _responseStrategy.SupportsStreaming) {
            await WriteStreamingResponseAsync(ctx, cacheStats);
        } else {
            await WriteNonStreamingResponseAsync(ctx, root, cacheStats);
        }
        Console.WriteLine($"[{_serverName}] === Request #{requestIndex} complete ===");
    }

    private void LogRequestDetails(HttpContext ctx, string path, string body, int requestIndex, JsonElement root, CacheStats cacheStats) {
        Console.WriteLine($"[{_serverName}] === Request #{requestIndex} ===");
        Console.WriteLine($"[{_serverName}]   Path: {path}");
        Console.WriteLine($"[{_serverName}]   Client: {ctx.Connection.RemoteIpAddress}:{ctx.Connection.RemotePort}");
        Console.WriteLine($"[{_serverName}]   Body Length: {body.Length} chars");
        Console.WriteLine($"[{_serverName}]   Cache: {(cacheStats.CacheReadTokens > 0 ? "HIT" : "MISS")} (creation={cacheStats.CacheCreationTokens}, read={cacheStats.CacheReadTokens}, input={cacheStats.InputTokens})");

        var prefixForLog = TokenEstimator.ExtractConversationPrefix(root);
        var protocol = root.TryGetProperty("input", out _) ? "responses"
                     : root.TryGetProperty("system", out _) ? "anthropic"
                     : "openai";
        Console.WriteLine($"[{_serverName}]   Protocol: {protocol}, Prefix length: {prefixForLog.Length} chars");
        var prefixReadable = prefixForLog.Replace('\x00', '|').Replace('\x01', ':');
        var prefixPreview = prefixReadable.Length > 500 ? prefixReadable[..500] + "..." : prefixReadable;
        Console.WriteLine($"[{_serverName}]   Prefix content: {prefixPreview}");

        var messagesPreview = ExtractMessagesPreview(root);
        if (messagesPreview.Count > 0) {
            Console.WriteLine($"[{_serverName}]   Messages:");
            foreach (var line in messagesPreview) {
                Console.WriteLine($"[{_serverName}]     {line}");
            }
        }
    }

    private void RecordCapturedRequest(CapturedRequest captured, CacheStats cacheStats) {
        ImmutableInterlocked.Update(ref _capturedRequests, (list, item) => list.Add(item), captured);
        Stats.TotalRequests++;
        if (cacheStats.CacheReadTokens > 0) Stats.CacheHits++;
        else Stats.CacheMisses++;
    }

    private async Task<bool> HandleInjectionOrDirectModeAsync(
        HttpContext ctx, string path, string body, JsonElement root, int requestIndex, CapturedRequest captured) {
        var injection = _controller.ConsumeInjection();
        if (injection is not null) {
            await HandleInjectedResponseAsync(ctx, injection, requestIndex, captured);
            return true;
        }
        if (_controller.Mode == MockServerMode.Recording) {
            await HandleRecordingPassthroughAsync(ctx, path, body, requestIndex);
            return true;
        }
        if (_controller.Mode == MockServerMode.Interactive) {
            Console.WriteLine($"[{_serverName}]   Interactive: waiting for inject (30s timeout)...");
            injection = await _controller.WaitForInjectionAsync(ctx.RequestAborted, TimeSpan.FromSeconds(30));
            if (injection is not null) {
                await HandleInjectedResponseAsync(ctx, injection, requestIndex, captured);
                return true;
            }
            Console.WriteLine($"[{_serverName}]   Interactive: inject timeout, falling back to script");
        }
        return false;
    }

    private async Task<bool> TryHandleToolDescriptionRequestAsync(HttpContext ctx, JsonElement root, int requestIndex) {
        // 两阶段工具加载: tool_groups 存在但没有 tool_descriptions → 请求工具描述
        // 流式请求包装成 SSE，非流式直接返回 JSON
        if (root.TryGetProperty("tool_groups", out _) && !root.TryGetProperty("tool_descriptions", out _)) {
            var descRequest = _responseStrategy.BuildToolDescriptionRequest(root);
            if (descRequest is not null) {
                await HandleToolDescriptionRequestAsync(ctx, root, descRequest, requestIndex);
                return true;
            }
        }
        return false;
    }

    private async Task WriteStreamingResponseAsync(HttpContext ctx, CacheStats cacheStats) {
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "text/event-stream";
        var id = $"chatcmpl-{Guid.NewGuid():N}";
        var preamble = _responseStrategy.BuildStreamPreamble(id);
        if (!string.IsNullOrEmpty(preamble)) {
            await ctx.Response.WriteAsync(preamble, ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        }
        if (_responseStrategy.HasThinkingContent()) {
            Console.WriteLine($"[{_serverName}]   Response: thinking content stream");
            var thinkingStream = _responseStrategy.BuildStreamThinkingResponse(id);
            await ctx.Response.WriteAsync(thinkingStream, ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        }
        if (_responseStrategy.HasToolCalls()) {
            Console.WriteLine($"[{_serverName}]   Response: tool call stream");
            var toolCallStream = _responseStrategy.BuildStreamToolCallResponse(id, cacheStats);
            await ctx.Response.WriteAsync(toolCallStream, ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        } else {
            var words = _responseStrategy.GetContentChunks();
            Console.WriteLine($"[{_serverName}]   Response: text stream ({words.Length} chunks)");
            foreach (var word in words) {
                var chunk = _responseStrategy.BuildStreamChunk(id, word, false);
                await ctx.Response.WriteAsync(chunk, ctx.RequestAborted);
                await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                await Task.Delay(20, ctx.RequestAborted);
            }
            var lastChunk = _responseStrategy.BuildStreamFinalChunk(id, cacheStats);
            await ctx.Response.WriteAsync(lastChunk, ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        }
    }

    private async Task WriteNonStreamingResponseAsync(HttpContext ctx, JsonElement root, CacheStats cacheStats) {
        if (_responseStrategy.HasToolCalls()) {
            Console.WriteLine($"[{_serverName}]   Response: tool call (non-stream)");
            var toolCallBody = _responseStrategy.BuildToolCallResponse(root, cacheStats);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(toolCallBody, ctx.RequestAborted);
        } else {
            Console.WriteLine($"[{_serverName}]   Response: text (non-stream)");
            var responseBody = _responseStrategy.BuildResponse(root, cacheStats);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(responseBody, ctx.RequestAborted);
        }
    }

    /// <summary>异步停止服务器。</summary>
    public Task StopAsync() {
        // 优先触发 ASP.NET Core 优雅关闭；同时取消 _cts 以唤醒其它等待者
        _appLifetime?.StopApplication();
        _cts.Cancel();
        return Task.CompletedTask;
    }

    /// <summary>根据索引获取请求。</summary>
    /// <param name="index">请求索引。</param>
    public CapturedRequest GetRequest(int index) => Volatile.Read(ref _capturedRequests)[index];

    /// <summary>获取所有请求。</summary>
    public IReadOnlyList<CapturedRequest> GetAllRequests() => Volatile.Read(ref _capturedRequests);

    /// <summary>获取 index 大于 <paramref name="since"/> 的请求（增量查询，避免全量传输）。</summary>
    /// <param name="since">上次已处理的最大 index，返回 index > since 的请求。</param>
    public IReadOnlyList<CapturedRequest> GetRequestsSince(int since) {
        var snapshot = Volatile.Read(ref _capturedRequests);
        return [.. snapshot.Where(r => r.Index > since)];
    }

    /// <summary>清除所有请求。</summary>
    public void Clear() {
        Volatile.Write(ref _capturedRequests, ImmutableList<CapturedRequest>.Empty);
        Interlocked.Exchange(ref _requestIndex, 0);
        Stats.TotalRequests = 0;
        Stats.CacheHits = 0;
        Stats.CacheMisses = 0;
        _cacheSimulator.ResetCache();
    }

    /// <summary>异步释放资源。</summary>
    public ValueTask DisposeAsync() {
        _cts.Cancel();
        return new ValueTask(DisposeCoreAsync());
    }

    /// <summary>
    /// 处理工具描述请求（两阶段加载，提取以扁平化嵌套）
    /// </summary>
    private async Task HandleToolDescriptionRequestAsync(HttpContext ctx, JsonElement requestRoot, string descRequest, int requestIndex) {
        Console.WriteLine($"[{_serverName}]   Response: tool_description_request (two-phase loading)");
        var isDescStream = requestRoot.TryGetProperty("stream", out var descStreamProp)
            && descStreamProp.ValueKind == JsonValueKind.True;

        if (isDescStream) {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "text/event-stream";
            var descId = $"chatcmpl-{Guid.NewGuid():N}";
            var preamble = _responseStrategy.BuildStreamPreamble(descId);
            if (preamble is not null)
                await ctx.Response.WriteAsync(preamble, ctx.RequestAborted);
            await ctx.Response.WriteAsync(_responseStrategy.BuildStreamChunk(descId, descRequest, false), ctx.RequestAborted);
            var emptyStats = new CacheStats { CacheCreationTokens = 0, CacheReadTokens = 0, InputTokens = 0, OutputTokens = 0 };
            await ctx.Response.WriteAsync(_responseStrategy.BuildStreamFinalChunk(descId, emptyStats), ctx.RequestAborted);
            await ctx.Response.WriteAsync("data: [DONE]\n\n", ctx.RequestAborted);
        } else {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(descRequest, ctx.RequestAborted);
        }
        Console.WriteLine($"[{_serverName}] === Request #{requestIndex} complete ===");
    }

    private async Task DisposeCoreAsync() {
        if (_app is not null) {
            await _app.DisposeSafeAsync();
            _app = null;
        }
        _recordingClient?.DisposeSafe();
        _recordingClient = null;

        if (_runTask is not null) {
            try { await _runTask; } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"Run task failed during disposal: {ex.Message}"); }
        }

        _cts.Dispose();
    }

    private async Task DumpConversationToFileAsync(int requestIndex, string body, CacheStats cacheStats) {
        try {
            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
            var fileName = $"req_{requestIndex:D4}_{timestamp}.txt";
            var filePath = Path.Combine(_dumpDir, fileName);

            var sb = new StringBuilder();
            sb.AppendLine($"# {_serverName} Request #{requestIndex}");
            sb.AppendLine($"Timestamp: {DateTime.UtcNow:O}");
            sb.AppendLine($"Cache: {(cacheStats.CacheReadTokens > 0 ? "HIT" : "MISS")}");
            sb.AppendLine($"CacheCreationTokens: {cacheStats.CacheCreationTokens}");
            sb.AppendLine($"CacheReadTokens: {cacheStats.CacheReadTokens}");
            sb.AppendLine($"InputTokens: {cacheStats.InputTokens}");
            sb.AppendLine($"OutputTokens: {cacheStats.OutputTokens}");
            sb.AppendLine();

            using var requestJson = JsonDocument.Parse(body);
            AppendPrefixSection(sb, requestJson.RootElement, requestIndex);
            AppendInstructionsSection(sb, requestJson.RootElement, requestIndex);
            AppendMessagesSection(sb, requestJson.RootElement, requestIndex);

            sb.AppendLine();
            sb.AppendLine($"## Raw Request Body — turn {requestIndex}");
            sb.AppendLine($"<raw-body turn=\"{requestIndex}\">");
            sb.AppendLine(body);
            sb.AppendLine("</raw-body>");

            await IO.FileSystem.SafeFileIO.WriteAllText(filePath, sb.ToString());
            Console.WriteLine($"[{_serverName}]   Dumped: {filePath}");
        } catch (Exception ex) {
            Console.WriteLine($"[{_serverName}]   Dump failed: {ex.Message}");
        }
    }

    private static void AppendPrefixSection(StringBuilder sb, JsonElement root, int requestIndex) {
        sb.AppendLine($"## Conversation Prefix (full) — turn {requestIndex}");
        var prefix = TokenEstimator.ExtractConversationPrefix(root);
        var prefixReadable = prefix.Replace('\x00', '\n').Replace('\x01', ':');
        sb.AppendLine($"<prefix turn=\"{requestIndex}\" length=\"{prefix.Length}\">");
        sb.AppendLine(prefixReadable);
        sb.AppendLine("</prefix>");
        sb.AppendLine($"(prefix length: {prefix.Length} chars)");
        sb.AppendLine();
    }

    private static void AppendInstructionsSection(StringBuilder sb, JsonElement root, int requestIndex) {
        if (!root.TryGetProperty("instructions", out var instructions) ||
            instructions.ValueKind != JsonValueKind.String) {
            return;
        }
        sb.AppendLine($"## Instructions (full) — turn {requestIndex}");
        sb.AppendLine($"<instructions turn=\"{requestIndex}\">");
        var instrText = instructions.GetString() ?? "";
        sb.AppendLine(instrText);
        sb.AppendLine("</instructions>");
        sb.AppendLine($"  (length: {instrText.Length} chars)");
        sb.AppendLine();
    }

    private static void AppendMessagesSection(StringBuilder sb, JsonElement root, int requestIndex) {
        sb.AppendLine($"## Messages — turn {requestIndex}");
        sb.AppendLine($"<messages turn=\"{requestIndex}\">");
        if (root.TryGetProperty("messages", out var messages)) {
            AppendMessageEntries(sb, messages);
        }
        if (root.TryGetProperty("input", out var input)) {
            AppendMessageEntries(sb, input);
        }
        sb.AppendLine("</messages>");
        sb.AppendLine();
    }

    private static void AppendMessageEntries(StringBuilder sb, JsonElement entries) {
        foreach (var msg in entries.EnumerateArray()) {
            var role = msg.TryGetProperty("role", out var r) ? r.GetString() ?? "?" : "?";
            var content = msg.TryGetProperty("content", out var c)
                ? c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : c.GetRawText()
                : "";
            var preview = content.Length > 300 ? content[..300] + "..." : content;
            sb.AppendLine($"[{role}] {preview}");
            sb.AppendLine($"  (content length: {content.Length} chars)");
        }
    }

    private static List<string> ExtractMessagesPreview(JsonElement request) {
        var lines = new List<string>();

        if (request.TryGetProperty("instructions", out var instructions) &&
            instructions.ValueKind == JsonValueKind.String) {
            var text = instructions.GetString() ?? "";
            var preview = text.Length > 100 ? text[..100] + "..." : text;
            lines.Add($"[instructions] {preview} ({text.Length} chars)");
        }

        if (request.TryGetProperty("messages", out var messages)) {
            foreach (var msg in messages.EnumerateArray()) {
                var role = msg.TryGetProperty("role", out var r) ? r.GetString() ?? "?" : "?";
                var content = msg.TryGetProperty("content", out var c)
                    ? c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : c.GetRawText()
                    : "";
                var preview = content.Length > 100 ? content[..100] + "..." : content;
                lines.Add($"[{role}] {preview} ({content.Length} chars)");
            }
        }

        if (request.TryGetProperty("input", out var input)) {
            foreach (var msg in input.EnumerateArray()) {
                var role = msg.TryGetProperty("role", out var r) ? r.GetString() ?? "?" : "?";
                var content = msg.TryGetProperty("content", out var c)
                    ? c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : c.GetRawText()
                    : "";
                var preview = content.Length > 100 ? content[..100] + "..." : content;
                lines.Add($"[{role}] {preview} ({content.Length} chars)");
            }
        }

        return lines;
    }

    private void RegisterControlEndpoints(WebApplication app) {
        MapRequestControlEndpoints(app);
        MapScriptControlEndpoints(app);
        MapRecordingControlEndpoints(app);
    }

    private void MapRequestControlEndpoints(WebApplication app) {
        app.MapGet("/__control__/dashboard", (HttpContext ctx) => {
            ctx.Response.ContentType = "text/html; charset=utf-8";
            return ctx.Response.WriteAsync(BuildDashboardHtml());
        });

        app.MapGet("/__control__/state", async (HttpContext ctx) => {
            var state = _controller.GetState(Stats.TotalRequests);
            var json = JsonSerializer.SerializeToUtf8Bytes(state, MockServerJsonContext.Default.ControlState);
            ctx.Response.ContentType = "application/json";
            await ctx.Response.Body.WriteAsync(json, ctx.RequestAborted);
        });

        app.MapGet("/__control__/requests", async (HttpContext ctx) => {
            var since = ctx.Request.Query.TryGetValue("since", out var sinceVal) && int.TryParse(sinceVal, out var s) ? s : -1;
            var requests = since < 0 ? GetAllRequests() : GetRequestsSince(since);
            // 快照底层是 ImmutableList，必须物化为 List<CapturedRequest> 才与源生成上下文元数据匹配；
            // 直接按 typeof(List<>) 序列化 ImmutableList 会抛异常 → Dashboard 拿不到数据
            var captured = new List<CapturedRequest>(requests);
            var json = JsonSerializer.SerializeToUtf8Bytes(captured, MockServerJsonContext.Default.ListCapturedRequest);
            ctx.Response.ContentType = "application/json";
            await ctx.Response.Body.WriteAsync(json, ctx.RequestAborted);
        });

        app.MapPost("/__control__/inject", async (HttpContext ctx) => {
            var response = await ReadJsonAsync<InjectedResponse>(ctx, MockServerJsonContext.Default.InjectedResponse);
            _controller.Inject(response);
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"status\":\"injected\"}");
        });

        app.MapPost("/__control__/clear", async (HttpContext ctx) => {
            Clear();
            _controller.ClearInjections();
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"status\":\"cleared\"}");
        });
    }

    private void MapScriptControlEndpoints(WebApplication app) {
        app.MapPost("/__control__/script", async (HttpContext ctx) => {
            var responses = await ReadJsonAsync<List<InjectedResponse>>(ctx, typeof(List<InjectedResponse>));
            _controller.ClearInjections();
            foreach (var r in responses) {
                _controller.Inject(r);
            }
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"status\":\"script_loaded\"}");
        });

        app.MapPost("/__control__/replace_script", async (HttpContext ctx) => {
            if (_responseStrategy is not ScriptedResponseStrategyBase baseStrategy) {
                ctx.Response.StatusCode = 400;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.WriteAsync("{\"error\":\"response strategy does not support script replacement\"}");
                return;
            }
            var config = await ReadJsonAsync<MockServerConfig>(ctx, MockServerJsonContext.Default.MockServerConfig);
            baseStrategy.ReplaceScript(config.ScriptedTurns, config.DefaultResponse);
            _controller.ClearInjections();
            Console.WriteLine($"[{_serverName}] Script replaced: {config.ScriptedTurns.Count} turns, default=\"{config.DefaultResponse}\"");
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"status\":\"script_replaced\"}");
        });
    }

    private void MapRecordingControlEndpoints(WebApplication app) {
        app.MapPost("/__control__/record/start", async (HttpContext ctx) => {
            var request = await ReadJsonAsync<RecordStartRequest>(ctx, MockServerJsonContext.Default.RecordStartRequest);
            _recordingClient?.DisposeSafe();
            _recordingClient = new HttpClient();
            _controller.StartRecording(request);
            Console.WriteLine($"[{_serverName}] Recording started -> {request.Upstream}");
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"status\":\"recording\"}");
        });

        app.MapPost("/__control__/record/stop", async (HttpContext ctx) => {
            var result = _controller.StopRecording();
            _recordingClient?.DisposeSafe();
            _recordingClient = null;
            Console.WriteLine($"[{_serverName}] Recording stopped, {result.InteractionCount} interactions");
            var json = JsonSerializer.SerializeToUtf8Bytes(result, MockServerJsonContext.Default.RecordingResult);
            ctx.Response.ContentType = "application/json";
            await ctx.Response.Body.WriteAsync(json, ctx.RequestAborted);
        });

        app.MapPost("/__control__/replay/load", async (HttpContext ctx) => {
            var file = await ReadJsonAsync<RecordingFile>(ctx, MockServerJsonContext.Default.RecordingFile);
            _controller.LoadReplay(file);
            Console.WriteLine($"[{_serverName}] Replay loaded, {file.Interactions.Count} interactions");
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"status\":\"replay_loaded\"}");
        });

        app.MapPost("/__control__/mode/interactive", async (HttpContext ctx) => {
            _controller.SetInteractiveMode();
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"status\":\"interactive\"}");
        });
    }

    /// <summary>
    /// 构建 Dashboard HTML 页面 — 展示所有请求/响应历史，支持自动刷新、JSON 格式化高亮、消息展开。
    /// 纯内联 CSS+JS，无外部依赖。
    /// </summary>
    private static string BuildDashboardHtml() => """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>MockServer Dashboard</title>
<style>
* { margin:0; padding:0; box-sizing:border-box; }
body { font-family: 'Segoe UI',system-ui,sans-serif; background:#1e1e2e; color:#cdd6f4; }
.header { background:#181825; padding:12px 20px; display:flex; align-items:center; gap:16px; border-bottom:1px solid #313244; }
.header h1 { font-size:18px; color:#89b4fa; }
.header .stats { color:#a6adc8; font-size:13px; }
.header .auto-refresh { margin-left:auto; display:flex; align-items:center; gap:8px; }
.header button { background:#313244; color:#cdd6f4; border:none; padding:6px 14px; border-radius:6px; cursor:pointer; font-size:13px; }
.header button:hover { background:#45475a; }
.header button.active { background:#89b4fa; color:#1e1e2e; }
.header input[type=checkbox] { accent-color:#89b4fa; }
.main { display:flex; height:calc(100vh - 55px); }
.sidebar { width:320px; overflow-y:auto; border-right:1px solid #313244; background:#181825; }
.sidebar .req-item { padding:10px 16px; border-bottom:1px solid #313244; cursor:pointer; }
.sidebar .req-item:hover { background:#313244; }
.sidebar .req-item.selected { background:#45475a; border-left:3px solid #89b4fa; }
.sidebar .req-method { display:inline-block; padding:2px 8px; border-radius:4px; font-size:11px; font-weight:bold; margin-right:8px; }
.sidebar .req-method.GET { background:#a6e3a1; color:#1e1e2e; }
.sidebar .req-method.POST { background:#f38ba8; color:#1e1e2e; }
.sidebar .req-path { font-size:12px; color:#a6adc8; word-break:break-all; }
.sidebar .req-index { font-size:11px; color:#6c7086; margin-right:6px; }
.detail { flex:1; overflow-y:auto; padding:20px; }
.detail .section { margin-bottom:20px; }
.detail .section-title { font-size:14px; color:#89b4fa; margin-bottom:8px; border-bottom:1px solid #313244; padding-bottom:4px; }
.detail .headers-table { width:100%; border-collapse:collapse; font-size:12px; }
.detail .headers-table td { padding:4px 8px; border-bottom:1px solid #313244; }
.detail .headers-table td:first-child { color:#fab387; width:200px; }
.detail .body-json { background:#11111b; padding:12px; border-radius:8px; font-family:'Cascadia Code',Consolas,monospace; font-size:12px; overflow-x:auto; white-space:pre-wrap; word-break:break-all; max-height:600px; overflow-y:auto; }
.detail .messages { display:flex; flex-direction:column; gap:8px; }
.detail .msg { padding:8px 12px; border-radius:6px; font-size:13px; }
.detail .msg.system { background:#1e1e2e; border-left:3px solid #f9e2af; }
.detail .msg.user { background:#1e1e2e; border-left:3px solid #a6e3a1; }
.detail .msg.assistant { background:#1e1e2e; border-left:3px solid #89b4fa; }
.detail .msg.tool { background:#1e1e2e; border-left:3px solid #fab387; }
.detail .msg-role { font-size:11px; font-weight:bold; margin-bottom:4px; }
.detail .msg-role.system { color:#f9e2af; }
.detail .msg-role.user { color:#a6e3a1; }
.detail .msg-role.assistant { color:#89b4fa; }
.detail .msg-role.tool { color:#fab387; }
.detail .msg-content { color:#cdd6f4; white-space:pre-wrap; word-break:break-all; max-height:300px; overflow-y:auto; }
.detail .empty { color:#6c7086; text-align:center; padding:40px; }
</style>
</head>
<body>
<div class="header">
  <h1>MockServer Dashboard</h1>
  <span class="stats" id="stats">Loading...</span>
  <div class="auto-refresh">
    <input type="checkbox" id="autoRefresh" checked>
    <label for="autoRefresh" style="font-size:13px;color:#a6adc8">Auto refresh (2s)</label>
    <button onclick="loadRequests()">Refresh</button>
    <button id="clearBtn" onclick="clearRequests()">Clear</button>
  </div>
</div>
<div class="main">
  <div class="sidebar" id="sidebar"></div>
  <div class="detail" id="detail"><div class="empty">Select a request to view details</div></div>
</div>
<script>
let selectedIdx = -1;
let allRequests = [];
let lastCount = 0;

async function loadRequests() {
  try {
    const resp = await fetch('/__control__/requests');
    allRequests = await resp.json();
    document.getElementById('stats').textContent = allRequests.length + ' requests';
    // Diff: 只在请求数量变化时更新列表，避免滚动条重置
    if (allRequests.length !== lastCount) {
      appendNewRequests();
      lastCount = allRequests.length;
    }
  } catch(e) {
    // 测试进程结束/端口回收后标签页仍在：给出可操作说明，而不是只显示 Failed to fetch
    document.getElementById('stats').textContent = 'MockServer 已停止或不可达: ' + e.message + ' — 重启 MockServer 后点 Refresh';
  }
}

function appendNewRequests() {
  const sb = document.getElementById('sidebar');
  // 只追加新请求项，不重新渲染已有项
  for (let i = lastCount; i < allRequests.length; i++) {
    const r = allRequests[i];
    const cls = i === selectedIdx ? 'req-item selected' : 'req-item';
    const div = document.createElement('div');
    div.className = cls;
    div.onclick = () => selectReq(i);
    div.innerHTML = `<span class="req-index">#${r.index}</span><span class="req-method ${r.method}">${r.method}</span><span class="req-path">${r.path}</span>`;
    sb.appendChild(div);
  }
}

function selectReq(i) {
  selectedIdx = i;
  // 只更新选中状态，不重新渲染整个列表
  document.querySelectorAll('.req-item').forEach((el, idx) => {
    el.classList.toggle('selected', idx === i);
  });
  renderDetail(allRequests[i]);
}

function renderDetail(r) {
  const d = document.getElementById('detail');
  let html = '<div class="section"><div class="section-title">Headers</div><table class="headers-table">';
  for (const [k,v] of Object.entries(r.headers || {}))
    html += `<tr><td>${k}</td><td>${v}</td></tr>`;
  html += '</table></div>';

  // Parse body as JSON
  let bodyJson = null;
  try { bodyJson = JSON.parse(r.body); } catch {}

  // Show messages array specially
  if (bodyJson && bodyJson.messages && Array.isArray(bodyJson.messages)) {
    html += '<div class="section"><div class="section-title">Messages (' + bodyJson.messages.length + ')</div><div class="messages">';
    for (const m of bodyJson.messages) {
      const role = m.role || 'unknown';
      let content = m.content;
      if (typeof content === 'object') content = JSON.stringify(content, null, 2);
      // Show tool_calls if present (assistant message with tool calls has null content)
      let toolCallsHtml = '';
      if (m.tool_calls && Array.isArray(m.tool_calls)) {
        toolCallsHtml = '<div style="margin-top:4px;color:#fab387;font-size:11px;">tool_calls:</div>';
        for (const tc of m.tool_calls) {
          const fn = tc.function || {};
          toolCallsHtml += `<div style="margin-left:12px;color:#f9e2af;font-size:11px;">${fn.name || '(unknown)'}(${(fn.arguments || '').substring(0, 200)})</div>`;
        }
      }
      const contentDisplay = content || (toolCallsHtml ? '(tool call, no text)' : '(null/empty)');
      html += `<div class="msg ${role}"><div class="msg-role ${role}">${role}</div><div class="msg-content">${escapeHtml(contentDisplay)}</div>${toolCallsHtml}</div>`;
    }
    html += '</div></div>';
  }

  // Show model and other top-level fields
  if (bodyJson) {
    const meta = {...bodyJson};
    delete meta.messages;
    html += '<div class="section"><div class="section-title">Request Meta</div><div class="body-json">' + escapeHtml(JSON.stringify(meta, null, 2)) + '</div></div>';
  }

  // Raw body
  html += '<div class="section"><div class="section-title">Raw Body</div><div class="body-json">' + escapeHtml(r.body || '(empty)') + '</div></div>';

  // Response
  if (r.response_status_code || r.response_body) {
    html += '<div class="section"><div class="section-title">Response' + (r.response_status_code ? ' (HTTP ' + r.response_status_code + ')' : '') + '</div><div class="body-json">' + escapeHtml(r.response_body || '(no body captured)') + '</div></div>';
  }
  d.innerHTML = html;
}

function escapeHtml(s) {
  return s.replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;');
}

async function clearRequests() {
  try {
    await fetch('/__control__/clear', {method:'POST'});
    selectedIdx = -1;
    lastCount = 0;
    document.getElementById('sidebar').innerHTML = '';
    document.getElementById('detail').innerHTML = '<div class="empty">Select a request to view details</div>';
    loadRequests();
  } catch(e) { alert('Clear failed: ' + e.message); }
}

loadRequests();
setInterval(() => {
  if (document.getElementById('autoRefresh').checked) loadRequests();
}, 2000);
</script>
</body>
</html>
""";

    private static async Task<T> ReadJsonAsync<T>(HttpContext ctx, JsonTypeInfo<T> typeInfo) {
        using var reader = new StreamReader(ctx.Request.Body);
        var body = await reader.ReadToEndAsync(ctx.RequestAborted);
        return JsonSerializer.Deserialize(body, typeInfo)
            ?? throw new InvalidOperationException($"反序列化 {typeof(T).Name} 失败");
    }

    private static async Task<T> ReadJsonAsync<T>(HttpContext ctx, Type type) {
        using var reader = new StreamReader(ctx.Request.Body);
        var body = await reader.ReadToEndAsync(ctx.RequestAborted);
        return (T)(JsonSerializer.Deserialize(body, type, MockServerJsonContext.Default)
            ?? throw new InvalidOperationException($"反序列化 {type.Name} 失败"));
    }

    private async Task HandleInjectedResponseAsync(HttpContext ctx, InjectedResponse injection, int requestIndex, CapturedRequest? captured = null) {
        Console.WriteLine($"[{_serverName}]   Response: injected (queue), status={injection.StatusCode}, stream={injection.IsStream}, delay={injection.DelayMs}ms");
        ctx.Response.StatusCode = injection.StatusCode;
        ctx.Response.ContentType = injection.ContentType;

        if (injection.Headers.Count > 0) {
            foreach (var (key, value) in injection.Headers) {
                ctx.Response.Headers[key] = value;
            }
        }

        if (injection.DelayMs > 0)
            await Task.Delay(injection.DelayMs, ctx.RequestAborted);

        if (injection.IsStream && injection.StreamChunks is { Count: > 0 }) {
            var sb = new StringBuilder();
            foreach (var chunk in injection.StreamChunks) {
                await ctx.Response.WriteAsync(chunk, ctx.RequestAborted);
                await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                await Task.Delay(20, ctx.RequestAborted);
                sb.Append(chunk);
            }
            if (captured is not null)
                captured.ResponseBody = sb.ToString();
        } else {
            await ctx.Response.WriteAsync(injection.Body, ctx.RequestAborted);
            if (captured is not null)
                captured.ResponseBody = injection.Body;
        }
        Console.WriteLine($"[{_serverName}] === Request #{requestIndex} complete (injected) ===");
    }

    private async Task HandleRecordingPassthroughAsync(HttpContext ctx, string path, string requestBody, int requestIndex) {
        var (upstream, apiKey, vendor) = _controller.GetRecordingConfig();
        if (string.IsNullOrEmpty(upstream) || _recordingClient is null) {
            ctx.Response.StatusCode = 500;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("""{"error":"recording not initialized"}""", ctx.RequestAborted);
            return;
        }

        var upstreamUrl = upstream.TrimEnd('/') + path;
        Console.WriteLine($"[{_serverName}]   Recording: passthrough → {upstreamUrl}");

        using var upstreamRequest = new HttpRequestMessage(HttpMethod.Post, upstreamUrl) {
            Content = new StringContent(requestBody, Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrEmpty(apiKey)) {
            if (vendor == "anthropic")
                upstreamRequest.Headers.Add("x-api-key", apiKey);
            else
                upstreamRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        }

        using var upstreamResponse = await _recordingClient.SendAsync(upstreamRequest, ctx.RequestAborted);
        var responseBytes = await upstreamResponse.Content.ReadAsByteArrayAsync(ctx.RequestAborted);
        var responseBody = Encoding.UTF8.GetString(responseBytes);
        var responseContentType = upstreamResponse.Content.Headers.ContentType?.MediaType ?? "application/json";

        ctx.Response.StatusCode = (int)upstreamResponse.StatusCode;
        ctx.Response.ContentType = responseContentType;
        await ctx.Response.Body.WriteAsync(responseBytes, ctx.RequestAborted);

        _controller.RecordInteraction(new RecordedInteraction {
            Index = requestIndex,
            Method = "POST",
            Path = path,
            RequestBody = requestBody,
            StatusCode = (int)upstreamResponse.StatusCode,
            ResponseBody = responseBody,
            ResponseContentType = responseContentType
        });

        Console.WriteLine($"[{_serverName}]   Recording: captured {responseBody.Length} chars, status={upstreamResponse.StatusCode}");
        Console.WriteLine($"[{_serverName}] === Request #{requestIndex} complete (recorded) ===");
    }
}
