namespace JoinCode.PerceptionDaemon;

/// <summary>感知独立进程 HTTP 服务 — localhost 路由：健康/快照/watch 投递/列表/删除。</summary>
internal sealed class PerceptionDaemonHttpServer : IAsyncDisposable {
    private readonly HttpListener _listener = new();
    private readonly PerceptionDaemonHost _host;
    private readonly PerceptionDaemonOptions _options;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;
    private int _disposed;

    /// <summary>注入进程核心与选项。</summary>
    /// <param name="host">感知核心。</param>
    /// <param name="options">运行参数。</param>
    internal PerceptionDaemonHttpServer(PerceptionDaemonHost host, PerceptionDaemonOptions options) {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(options);
        _host = host;
        _options = options;
        _listener.Prefixes.Add($"http://{PerceptionDaemonRoutes.LoopbackHost}:{_options.Port.Value}/");
    }

    /// <summary>启动监听循环。</summary>
    internal void Start() {
        _listener.Start();
        _loop = ListenLoopAsync(_cts.Token);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _cts.Cancel();
        StopListener(_listener);
        if (_loop is not null) {
            try {
                await _loop.ConfigureAwait(false);
            } catch (OperationCanceledException) {
                // 正常停止
            }
        }
        try { _listener.Close(); } catch (ObjectDisposedException ex) {
            PerceptionDaemonLog.Write($"listener close: {ex.GetType().Name}");
        }
        _cts.Dispose();
    }

    private async Task ListenLoopAsync(CancellationToken cancellationToken) {
        using var registration = cancellationToken.Register(() => StopListener(_listener));
        while (!cancellationToken.IsCancellationRequested) {
            HttpListenerContext context;
            try {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            } catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException) {
                if (cancellationToken.IsCancellationRequested) break;
                PerceptionDaemonLog.Write($"listen error: {ex.GetType().Name}: {ex.Message}");
                continue;
            }
            try {
                await HandleAsync(context, cancellationToken).ConfigureAwait(false);
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                PerceptionDaemonLog.Write($"request error: {ex.GetType().Name}: {ex.Message}");
                try { context.Response.Abort(); } catch (ObjectDisposedException abortEx) {
                    PerceptionDaemonLog.Write($"response abort: {abortEx.GetType().Name}");
                }
            }
        }
    }

    private static void StopListener(HttpListener listener) {
        try {
            listener.Stop();
        } catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException) {
            PerceptionDaemonLog.Write($"listener stop: {ex.GetType().Name}");
        }
    }

    private async Task HandleAsync(HttpListenerContext context, CancellationToken cancellationToken) {
        var request = context.Request;
        var path = request.Url?.AbsolutePath ?? "/";
        var method = request.HttpMethod;

        if (IsMethodPath(method, "GET", path, PerceptionDaemonRoutes.Health)) {
            var health = await _host.InvokeAsync(_host.BuildHealth, cancellationToken).ConfigureAwait(false);
            await WriteJsonAsync(context, 200, health, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (IsMethodPath(method, "GET", path, PerceptionDaemonRoutes.Snapshot)) {
            var sessionId = request.QueryString["session_id"];
            var since = ParseLong(request.QueryString["since"]);
            var snapshot = await _host.InvokeAsync(() => _host.BuildSnapshot(SessionId.From(sessionId), since), cancellationToken).ConfigureAwait(false);
            await WriteJsonAsync(context, 200, snapshot, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (IsMethodPath(method, "POST", path, PerceptionDaemonRoutes.Watch)) {
            await HandleCreateWatchAsync(context, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (IsMethodPath(method, "GET", path, PerceptionDaemonRoutes.Watches)) {
            var sessionId = request.QueryString["session_id"];
            var list = await _host.InvokeAsync(() => _host.ListWatches(SessionId.From(sessionId)), cancellationToken).ConfigureAwait(false);
            await WriteJsonAsync(context, 200, list, cancellationToken).ConfigureAwait(false);
            return;
        }

        const string deletePrefix = "/v1/watch/";
        if (string.Equals(method, "DELETE", StringComparison.OrdinalIgnoreCase) && path.StartsWith(deletePrefix, StringComparison.Ordinal)) {
            var watchId = Uri.UnescapeDataString(path[deletePrefix.Length..]).Trim('/');
            var removed = await _host.InvokeAsync(() => _host.RemoveWatch(WatchId.From(watchId)), cancellationToken).ConfigureAwait(false);
            await WriteJsonAsync(context, removed.Removed ? 200 : 404, removed, cancellationToken).ConfigureAwait(false);
            return;
        }

        await WriteJsonAsync(context, 404, new PerceptionDaemonErrorResponse { Error = $"not-found:{method} {path}" }, cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleCreateWatchAsync(HttpListenerContext context, CancellationToken cancellationToken) {
        var request = context.Request;
        if (request.ContentLength64 > _options.MaxContentBytes) {
            await WriteJsonAsync(context, 413, new PerceptionDaemonErrorResponse { Error = "request-too-large" }, cancellationToken).ConfigureAwait(false);
            return;
        }
        var body = await ReadBodyAsync(request.InputStream, cancellationToken).ConfigureAwait(false);
        var watchRequest = RelaxedJsonSerializer.Deserialize<PerceptionDaemonWatchRequest>(body, PerceptionDaemonJsonContext.Default);
        if (watchRequest is null) {
            await WriteJsonAsync(context, 400, new PerceptionDaemonErrorResponse { Error = "invalid-json" }, cancellationToken).ConfigureAwait(false);
            return;
        }
        var result = await _host.InvokeAsync(() => _host.CreateWatch(watchRequest), cancellationToken).ConfigureAwait(false);
        var status = string.IsNullOrEmpty(result.Error)
            ? 200
            : result.Error.StartsWith("watch-limit", StringComparison.Ordinal) ? 429 : 400;
        await WriteJsonAsync(context, status, result, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsMethodPath(string method, string expectedMethod, string path, string expectedPath) =>
        string.Equals(method, expectedMethod, StringComparison.OrdinalIgnoreCase)
        && string.Equals(path, expectedPath, StringComparison.Ordinal);

    private async Task<string> ReadBodyAsync(Stream stream, CancellationToken cancellationToken) {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
        var buffer = new char[_options.MaxContentBytes + 1];
        var read = await reader.ReadBlockAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
        return new string(buffer, 0, read);
    }

    private static long ParseLong(string? raw) =>
        long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static async Task WriteJsonAsync<T>(HttpListenerContext context, int statusCode, T value, CancellationToken cancellationToken) {
        var json = RelaxedJsonSerializer.Serialize(value, PerceptionDaemonJsonContext.Default);
        var bytes = Encoding.UTF8.GetBytes(json);
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.ContentEncoding = Encoding.UTF8;
        context.Response.ContentLength64 = bytes.Length;
        try {
            await context.Response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        } finally {
            context.Response.Close();
        }
    }
}