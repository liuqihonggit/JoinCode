namespace MockServer.Core;

public sealed class HttpListenerMockServer : IHttpMockServer {
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts;
    private readonly List<CapturedRequest> _capturedRequests = [];
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Task? _listenTask;
    private int _requestIndex;
    private string _url = string.Empty;
    private readonly int _port;
    private readonly IResponseStrategy _responseStrategy;
    private readonly ICacheSimulator _cacheSimulator;
    private readonly ILogger? _logger;

    /// <summary>获取服务器 URL。</summary>
    public string Url => _url;
    /// <summary>获取服务器统计信息。</summary>
    public MockServerStats Stats { get; } = new();
    public event Action? ShutdownRequested;

    /// <summary>构造 HttpListener Mock 服务器。</summary>
    /// <param name="responseStrategy">响应策略。</param>
    /// <param name="cacheSimulator">缓存模拟器。</param>
    /// <param name="port">监听端口（0 表示自动分配）。</param>
    /// <param name="logger">可选的日志记录器。</param>
    public HttpListenerMockServer(
        IResponseStrategy responseStrategy,
        ICacheSimulator cacheSimulator,
        int port = 0,
        ILogger? logger = null) {
        ArgumentNullException.ThrowIfNull(responseStrategy);
        ArgumentNullException.ThrowIfNull(cacheSimulator);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);

        _responseStrategy = responseStrategy;
        _cacheSimulator = cacheSimulator;
        _cts = new CancellationTokenSource();
        _listener = new HttpListener();
        _logger = logger;

        _port = port == 0 ? GetAvailablePort() : port;
        _listener.Prefixes.Add($"http://localhost:{_port}/");
    }

    private static int GetAvailablePort() {
        using var tcpListener = new TcpListener(IPAddress.Loopback, 0);
        tcpListener.Start();
        var port = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
        tcpListener.Stop();
        return port;
    }

    /// <summary>启动 Mock 服务器。</summary>
    public Task StartAsync(int port = 0) {
        try {
            _listener.Start();
        } catch (HttpListenerException ex) {
            throw new InvalidOperationException(
                $"HttpListener.Start() failed on port {_port}. " +
                $"This may be a .NET runtime compatibility issue. " +
                $"Error: {ex.Message}", ex);
        }
        _url = $"http://localhost:{_port}/";
        _listenTask = ListenLoop(_cts.Token);
        return Task.CompletedTask;
    }

    /// <summary>停止 Mock 服务器。</summary>
    public Task StopAsync() {
        _cts.Cancel();
        _listener.Stop();
        return Task.CompletedTask;
    }

    private async Task ListenLoop(CancellationToken ct) {
        while (!ct.IsCancellationRequested) {
            try {
                var ctx = await _listener.GetContextAsync().ConfigureAwait(true);
                if (ct.IsCancellationRequested) break;
                var path = ctx.Request.Url?.AbsolutePath ?? "";
                if (await HandleGetRequestAsync(ctx, path, ct).ConfigureAwait(true)) break;
                await HandlePostRequestAsync(ctx, path, ct).ConfigureAwait(true);
            } catch (HttpListenerException) when (ct.IsCancellationRequested) { break; } catch (ObjectDisposedException) { break; }
        }
    }

    private async Task<bool> HandleGetRequestAsync(HttpListenerContext ctx, string path, CancellationToken ct) {
        if (ctx.Request.HttpMethod == "GET" && path == "/shutdown") {
            await WriteJsonResponseAsync(ctx, 200, "{\"status\":\"shutting_down\"}", ct).ConfigureAwait(true);
            ShutdownRequested?.Invoke();
            return true;
        }
        if (ctx.Request.HttpMethod == "GET") {
            await WriteJsonResponseAsync(ctx, 200, "{\"status\":\"ok\"}", ct).ConfigureAwait(true);
            return false;
        }
        return false;
    }

    private async Task HandlePostRequestAsync(HttpListenerContext ctx, string path, CancellationToken ct) {
        using var reader = ctx.Request.InputStream.AsUtf8Reader();
        var body = await reader.ReadToEndAsync(ct).ConfigureAwait(true);
        var captured = CaptureRequest(ctx, path, body);
        using var requestJson = JsonDocument.Parse(body);
        var cacheStats = _cacheSimulator.ComputeCacheStats(requestJson.RootElement);
        await RecordCapturedRequestAsync(captured, cacheStats, ct).ConfigureAwait(true);
        var statusCode = _responseStrategy.GetHttpStatusCode(requestJson.RootElement);
        if (statusCode != 200) {
            var errorBody = _responseStrategy.BuildResponse(requestJson.RootElement, cacheStats);
            await WriteJsonResponseAsync(ctx, statusCode, errorBody, ct).ConfigureAwait(true);
            return;
        }
        var isStream = requestJson.RootElement.TryGetProperty("stream", out var streamProp) && streamProp.ValueKind == JsonValueKind.True;
        if (isStream && _responseStrategy.SupportsStreaming) {
            await SendStreamResponseAsync(ctx, ct).ConfigureAwait(true);
        } else {
            var responseBody = _responseStrategy.BuildResponse(requestJson.RootElement, cacheStats);
            await WriteJsonResponseAsync(ctx, 200, responseBody, ct).ConfigureAwait(true);
        }
    }

    private CapturedRequest CaptureRequest(HttpListenerContext ctx, string path, string body) {
        var capturedHeaders = new Dictionary<string, string>();
        foreach (var key in ctx.Request.Headers.AllKeys) {
            if (key is null) continue;
            capturedHeaders[key] = ctx.Request.Headers[key] ?? "";
        }
        return new CapturedRequest {
            Method = ctx.Request.HttpMethod, Path = path, Body = body, Headers = capturedHeaders,
            Index = Interlocked.Increment(ref _requestIndex) - 1
        };
    }

    private async Task RecordCapturedRequestAsync(CapturedRequest captured, CacheStats cacheStats, CancellationToken ct) {
        await _lock.WaitAsync(ct).ConfigureAwait(true);
        try {
            _capturedRequests.Add(captured);
            Stats.TotalRequests++;
            if (cacheStats.CacheReadTokens > 0) Stats.CacheHits++;
            else Stats.CacheMisses++;
        } finally {
            _lock.Release();
        }
    }

    private async Task WriteJsonResponseAsync(HttpListenerContext ctx, int statusCode, string body, CancellationToken ct) {
        ctx.Response.StatusCode = statusCode;
        ctx.Response.ContentType = "application/json";
        var bytes = Encoding.UTF8.GetBytes(body);
        await ctx.Response.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(true);
        ctx.Response.Close();
    }

    private async Task SendStreamResponseAsync(HttpListenerContext ctx, CancellationToken ct) {
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "text/event-stream";
        ctx.Response.SendChunked = true;
        var id = $"chatcmpl-{Guid.NewGuid():N}";
        var preamble = _responseStrategy.BuildStreamPreamble(id);
        if (!string.IsNullOrEmpty(preamble)) {
            var preambleBytes = Encoding.UTF8.GetBytes(preamble);
            await ctx.Response.OutputStream.WriteAsync(preambleBytes, ct).ConfigureAwait(true);
            await ctx.Response.OutputStream.FlushAsync(ct).ConfigureAwait(true);
        }
        foreach (var word in _responseStrategy.GetContentChunks()) {
            var chunkBytes = Encoding.UTF8.GetBytes(_responseStrategy.BuildStreamChunk(id, word, false));
            await ctx.Response.OutputStream.WriteAsync(chunkBytes, ct).ConfigureAwait(true);
            await ctx.Response.OutputStream.FlushAsync(ct).ConfigureAwait(true);
            await Task.Delay(20, ct).ConfigureAwait(true);
        }
        var lastBytes = Encoding.UTF8.GetBytes(_responseStrategy.BuildStreamChunk(id, "", true));
        await ctx.Response.OutputStream.WriteAsync(lastBytes, ct).ConfigureAwait(true);
        ctx.Response.Close();
    }

    /// <summary>按索引获取捕获的请求。</summary>
    public CapturedRequest GetRequest(int index) {
        if (!_lock.Wait(5000))
            throw new TimeoutException("[GEN012] [E2E001] 获取请求超时：锁被 ListenLoop 持有");
        try { return _capturedRequests[index]; } finally { _lock.Release(); }
    }

    /// <summary>获取所有捕获的请求列表。</summary>
    public IReadOnlyList<CapturedRequest> GetAllRequests() {
        if (!_lock.Wait(5000))
            throw new TimeoutException("[GEN013] [E2E002] 获取请求列表超时：锁被 ListenLoop 持有");
        try { return _capturedRequests.ToList(); } finally { _lock.Release(); }
    }

    /// <summary>清除所有捕获的请求和统计。</summary>
    public void Clear() {
        if (!_lock.Wait(5000))
            throw new TimeoutException("[GEN014] [E2E003] 清除请求超时：锁被 ListenLoop 持有");
        try {
            _capturedRequests.Clear();
            _requestIndex = 0;
            Stats.TotalRequests = 0;
            Stats.CacheHits = 0;
            Stats.CacheMisses = 0;
        } finally {
            _lock.Release();
        }
        _cacheSimulator.ResetCache();
    }

    /// <summary>异步释放资源。</summary>
    public ValueTask DisposeAsync() {
        _cts.Cancel();
        try { _listener.Stop(); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"Listener stop failed: {ex.Message}"); }
        try { _listener.Close(); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"Listener close failed: {ex.Message}"); }

        if (_listenTask is not null) {
            var listenTask = _listenTask;
            return new ValueTask(listenTask.ContinueWith(t => {
                if (t.IsFaulted) System.Diagnostics.Trace.WriteLine($"Listen task failed during disposal: {t.Exception?.Message ?? "(无异常对象)"}");
                _cts.Dispose();
                _lock.Dispose();
            }, TaskContinuationOptions.ExecuteSynchronously));
        }

        _cts.Dispose();
        _lock.Dispose();
        return ValueTask.CompletedTask;
    }
}