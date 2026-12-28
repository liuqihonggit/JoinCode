namespace JoinCode.Gui.WebHost;

/// <summary>
/// DSH 前端宿主（ADR 0143）：在本机回环端口托管 dsh-web-frontend 资产，并实现其 HTTP/WS 协议。
/// 路由：
/// <list type="bullet">
/// <item><c>GET /</c> → 宿主注入后的 index.html</item>
/// <item><c>GET /plugins/??a,b&amp;rev=x</c> → combo 拼接（DSH 的按包脚本合并约定）</item>
/// <item><c>POST /api/{method}</c> → 一元 RPC 信封（见 <see cref="DshRpcDispatcher"/>)</item>
/// <item><c>WS /api/remote.mux</c> → 流式端点（$events / workspace/follow / session/control）</item>
/// <item>其余 → 静态文件（assets/favicon/manifest）</item>
/// </list>
/// 页面与宿主同源，故不需要 token/cookie 交换（DSH 设计用于外部浏览器，这里是内嵌私有页面）。
/// </summary>
internal sealed partial class DshWebHost : IAsyncDisposable {
    private const string StreamPath = "/api/remote.mux";
    private const string ApiPrefix = "/api/";
    private const string ComboPrefix = "/plugins/??";
    private const string BinaryUploadPath = "/api/session/uploadFileBinary";
    private const string ChangesSummaryPath = "/api/changes.summary";
    private const string ChangesDiffPath = "/api/changes.diff";
    private const string ChangesOpenPath = "/api/changes.open";
    private const string PresentHostPath = "/api/present.host";
    private const string PresentOpenPath = "/api/present.open";
    private const string PendingUiPath = "/api/pendingConfirmations/ui.js";
    private const string LoginGuideUiPath = "/api/loginGuide/ui.js";
    private const string ConfigUiPath = "/api/config/ui.js";

    private static readonly FrozenDictionary<string, string> ContentTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            [".js"] = "text/javascript; charset=utf-8",
            [".css"] = "text/css; charset=utf-8",
            [".html"] = "text/html; charset=utf-8",
            [".json"] = "application/json; charset=utf-8",
            [".webmanifest"] = "application/manifest+json; charset=utf-8",
            [".svg"] = "image/svg+xml",
            [".png"] = "image/png",
            [".woff"] = "font/woff",
            [".woff2"] = "font/woff2",
            [".ttf"] = "font/ttf",
            [".txt"] = "text/plain; charset=utf-8",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly HttpListener _listener = new();
    private readonly string _root;
    private readonly DshRpcDispatcher _dispatcher;
    private readonly DshHostServices _services;
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _acceptLoop;
    private int _disposed;

    private DshWebHost(string root, int port, DshHostServices services) {
        _root = root;
        _services = services;
        _dispatcher = new DshRpcDispatcher(services);
        Port = port;
        BaseUrl = $"http://127.0.0.1:{port}/";
    }

    /// <summary>监听端口</summary>
    internal int Port { get; }

    /// <summary>页面根地址（含结尾斜杠）</summary>
    internal string BaseUrl { get; }

    /// <summary>解包资产 + 选空闲端口 + 启动监听</summary>
    internal static DshWebHost Start(DshHostServices? services = null) {
        var fileSystem = new PhysicalFileSystem();
        var root = DshWebAssets.EnsureExtracted(fileSystem);
        var host = new DshWebHost(root, FindFreePort(), services ?? new DshHostServices(fileSystem));
        host._listener.Prefixes.Add(host.BaseUrl);
        host._listener.Start();
        host._acceptLoop = host.AcceptLoopAsync();
        GuiDiag.Log($"[DSH-WEB] listening {host.BaseUrl} root={root}");
        return host;
    }

    /// <summary>请求受理循环（每个请求独立任务，不阻塞后续连接）</summary>
    private async Task AcceptLoopAsync() {
        while (!_lifetime.IsCancellationRequested) {
            HttpListenerContext context;
            try {
                context = await _listener.GetContextAsync();
            } catch (Exception) when (_lifetime.IsCancellationRequested) {
                return;
            }
            _ = HandleAsync(context);
        }
    }

    /// <summary>单请求处理（异常只记录，不打断监听）</summary>
    private async Task HandleAsync(HttpListenerContext context) {
        try {
            await RouteAsync(context);
        } catch (Exception ex) {
            Console.Error.WriteLine($"[DSH-WEB] request failed {context.Request.RawUrl}: {ex}");
            GuiDiag.Log($"[DSH-WEB] request failed {context.Request.RawUrl}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            TryClose(context.Response, 500);
        }
    }

    /// <summary>路由分发</summary>
    private async Task RouteAsync(HttpListenerContext context) {
        var request = context.Request;
        var raw = request.RawUrl ?? "/";
        if (request.IsWebSocketRequest && raw.StartsWith(StreamPath, StringComparison.Ordinal)) {
            await HandleStreamAsync(context);
            return;
        }
        if (raw.StartsWith(ComboPrefix, StringComparison.Ordinal)) {
            await ServeComboAsync(context, raw);
            return;
        }
        var path = request.Url?.AbsolutePath ?? "/";
        if (path.StartsWith(ApiPrefix, StringComparison.Ordinal) || path == "/api") {
            // 待确认收件箱脚本（独立注入资产，避免修改第三方 DSH 构建产物）
            if (string.Equals(path, PendingUiPath, StringComparison.Ordinal)) {
                await ServePendingUiAsync(context);
                return;
            }
            // 登录引导脚本（独立注入资产，避免修改第三方 DSH 构建产物）
            if (string.Equals(path, LoginGuideUiPath, StringComparison.Ordinal)) {
                await ServeLoginGuideUiAsync(context);
                return;
            }
            // 配置中心脚本（独立注入资产，避免修改第三方 DSH 构建产物）
            if (string.Equals(path, ConfigUiPath, StringComparison.Ordinal)) {
                await ServeConfigUiAsync(context);
                return;
            }
            // deliverables 文档路由（TASK066 C7）：改动摘要/对比/原生打开 + 桌面能力
            if (await TryHandleDeliverablesAsync(context, path)) {
                return;
            }
            // 附件直传（TASK058 P2-B2）：POST /api/session/uploadFileBinary?sessionId=&name=，body 为 octet-stream
            if (string.Equals(path, BinaryUploadPath, StringComparison.Ordinal)) {
                await HandleBinaryUploadAsync(context);
                return;
            }
            await HandleRpcAsync(context);
            return;
        }
        if (path is "/" or "") {
            await ServeFileAsync(context, "index.html");
            return;
        }
        await ServeFileAsync(context, path.TrimStart('/'));
    }

    /// <summary>
    /// 附件二进制直传：body 原样字节（Blob/流式大文件免 base64 膨胀），魔数校验与落盘复用
    /// <see cref="DshAttachmentStore"/>；响应与 RPC 同信封（前端 parseFileUploadResult 统一解析）。
    /// </summary>
    private async Task HandleBinaryUploadAsync(HttpListenerContext context) {
        var response = context.Response;
        try {
            var query = context.Request.Url?.Query ?? "";
            var sessionId = QueryValue(query, "sessionId");
            var name = QueryValue(query, "name");
            DshRpcResult result;
            if (string.IsNullOrWhiteSpace(sessionId)) {
                result = DshRpcResults.Fail("fileUploads/rejected", "uploadFileBinary 需要 sessionId 与 name 查询参数");
            } else {
                using var buffer = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(buffer);
                result = await _services.Attachments.UploadAsync(sessionId, Convert.ToBase64String(buffer.ToArray()), name, _lifetime.Token);
            }
            var reply = new DshRpcResponse { RpcId = "upload", Result = result };
            var payload = JsonSerializer.SerializeToUtf8Bytes(reply, DshJsonContext.Default.DshRpcResponse);
            response.StatusCode = 200;
            response.ContentType = "application/json; charset=utf-8";
            response.Headers["Cache-Control"] = "no-store";
            response.ContentLength64 = payload.Length;
            await response.OutputStream.WriteAsync(payload);
        } catch (Exception ex) {
            GuiDiag.Log($"[DSH-WEB] binary upload failed: {ex.Message}");
            TryClose(response, 500);
        } finally {
            TryClose(response, 200);
        }
    }

    /// <summary>deliverables 文档路由分发（未命中返回 false，交回一元 RPC）</summary>
    /// <param name="context">请求上下文</param>
    /// <param name="path">绝对路径</param>
    /// <returns>是否已处理</returns>
    private async Task<bool> TryHandleDeliverablesAsync(HttpListenerContext context, string path) {
        switch (path) {
            case ChangesSummaryPath:
                await HandleChangesSummaryAsync(context);
                return true;
            case ChangesDiffPath:
                await HandleChangesDiffAsync(context);
                return true;
            case ChangesOpenPath:
                await HandleChangesOpenAsync(context);
                return true;
            case PresentHostPath:
                await HandlePresentHostAsync(context);
                return true;
            case PresentOpenPath:
                await HandlePresentOpenAsync(context);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// 一轮改动摘要（<c>GET /api/changes.summary?sessionId&amp;seq</c>）：坐标未知或宿主重启后丢失 → 404
    /// （前端按 missing 处理，卡片不渲染）。
    /// </summary>
    private async Task HandleChangesSummaryAsync(HttpListenerContext context) {
        var summary = LookupChanges(context, out _, out _);
        if (summary is null) {
            TryClose(context.Response, 404);
            return;
        }
        await WriteJsonAsync(
            context.Response,
            200,
            JsonSerializer.SerializeToUtf8Bytes(summary, DshJsonContext.Default.DshChangesSummary));
    }

    /// <summary>
    /// 单文件对比（<c>GET /api/changes.diff?sessionId&amp;seq&amp;index</c>）：坐标/下标越界 → 404，
    /// 其余异常由请求级兜底回 500（前端按 error 允许重试）。
    /// </summary>
    private async Task HandleChangesDiffAsync(HttpListenerContext context) {
        var query = context.Request.Url?.Query ?? "";
        var sessionId = QueryValue(query, "sessionId");
        var diff = sessionId is not null
            && long.TryParse(QueryValue(query, "seq"), out var seq)
            && int.TryParse(QueryValue(query, "index"), out var index)
                ? _services.Changes.Diff(sessionId, seq, index)
                : null;
        if (diff is null) {
            TryClose(context.Response, 404);
            return;
        }
        await WriteJsonAsync(
            context.Response,
            200,
            JsonSerializer.SerializeToUtf8Bytes(diff, DshJsonContext.Default.DshChangesDiff));
    }

    /// <summary>
    /// 在宿主桌面打开/选中改动文件（<c>POST /api/changes.open?sessionId&amp;seq&amp;index[&amp;action=reveal]</c>）：
    /// 坐标未知 404；宿主无法交给桌面应用（非 Windows / 文件已删除）→ 422（前端显示 nativeUnavailable）。
    /// </summary>
    private async Task HandleChangesOpenAsync(HttpListenerContext context) {
        var response = context.Response;
        if (!string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase)) {
            TryClose(response, 405);
            return;
        }
        var summary = LookupChanges(context, out _, out var index);
        var file = summary is not null && index >= 0 && index < summary.Files.Count ? summary.Files[index] : null;
        if (file is null) {
            TryClose(response, 404);
            return;
        }
        var query = context.Request.Url?.Query ?? "";
        var (opened, error) = DshWorkspacePathService.Open(
            _services.FileSystem, file.Path, QueryValue(query, "action"), QueryValue(query, "application"));
        if (!opened) {
            GuiDiag.Log($"[DSH-WEB] changes.open rejected path={file.Path}: {error}");
            TryClose(response, 422);
            return;
        }
        TryClose(response, 204);
    }

    /// <summary>宿主桌面能力（<c>GET /api/present.host</c>）：前端据此决定交付卡片是否显示打开动作。</summary>
    private async Task HandlePresentHostAsync(HttpListenerContext context) {
        var host = new DshPresentHost {
            Name = "JCC Desktop",
            Available = DshWorkspacePathService.IsSupported,
            FileManager = OperatingSystem.IsWindows() ? "explorer" : OperatingSystem.IsMacOS() ? "finder" : "directory",
        };
        await WriteJsonAsync(
            context.Response,
            200,
            JsonSerializer.SerializeToUtf8Bytes(host, DshJsonContext.Default.DshPresentHost));
    }

    /// <summary>
    /// 打开 <c>deliverables/presented</c> 声明的文件（<c>POST /api/present.open?sessionId&amp;seq&amp;index</c>）：
    /// 事件不存在/下标越界 404；宿主无法交给桌面应用 → 422。引擎没有 present 工具时不会产生该事件（与 Claude Code 对齐）。
    /// </summary>
    private async Task HandlePresentOpenAsync(HttpListenerContext context) {
        var response = context.Response;
        if (!string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase)) {
            TryClose(response, 405);
            return;
        }
        var query = context.Request.Url?.Query ?? "";
        var sessionId = QueryValue(query, "sessionId");
        if (string.IsNullOrWhiteSpace(sessionId)
            || !long.TryParse(QueryValue(query, "seq"), out var seq)
            || !int.TryParse(QueryValue(query, "index"), out var index)
            || index < 0) {
            TryClose(response, 404);
            return;
        }
        var path = await FindPresentedPathAsync(sessionId, seq, index);
        if (path is null) {
            TryClose(response, 404);
            return;
        }
        var resolved = path;
        if (!Path.IsPathRooted(resolved)
            && await _services.Sessions.GetSessionCwdAsync(sessionId, CancellationToken.None) is { Length: > 0 } cwd) {
            resolved = Path.Combine(cwd, resolved);
        }
        var (opened, error) = DshWorkspacePathService.Open(
            _services.FileSystem, resolved, QueryValue(query, "action"), QueryValue(query, "application"));
        if (!opened) {
            GuiDiag.Log($"[DSH-WEB] present.open rejected path={resolved}: {error}");
            TryClose(response, 422);
            return;
        }
        TryClose(response, 204);
    }

    /// <summary>按坐标读改动摘要并解出下标（sessionId/seq/index 任一非法时 summary 为 null）</summary>
    private DshChangesSummary? LookupChanges(HttpListenerContext context, out string? sessionId, out int index) {
        var query = context.Request.Url?.Query ?? "";
        sessionId = QueryValue(query, "sessionId");
        index = int.TryParse(QueryValue(query, "index"), out var parsedIndex) ? parsedIndex : -1;
        return sessionId is not null && long.TryParse(QueryValue(query, "seq"), out var seq)
            ? _services.Changes.Summary(sessionId, seq)
            : null;
    }

    /// <summary>从会话日志里取 <c>deliverables/presented</c> 事件第 index 个文件的声明路径</summary>
    private async Task<string?> FindPresentedPathAsync(string sessionId, long seq, int index) {
        var events = await _services.Journal.LoadAsync(sessionId, CancellationToken.None);
        var presented = events.LastOrDefault(sessionEvent =>
            sessionEvent.Seq == seq && sessionEvent.Type == "deliverables/presented");
        if (presented is null
            || !presented.Data.TryGetProperty("files", out var files)
            || files.ValueKind != JsonValueKind.Array
            || index >= files.GetArrayLength()) {
            return null;
        }
        var file = files[index];
        return file.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String
            ? path.GetString()
            : null;
    }

    /// <summary>回写 JSON 文档（deliverables 路由不使用一元 RPC 信封）</summary>
    private static async Task WriteJsonAsync(HttpListenerResponse response, int statusCode, byte[] payload) {
        response.StatusCode = statusCode;
        response.ContentType = "application/json; charset=utf-8";
        response.Headers["Cache-Control"] = "no-store";
        response.ContentLength64 = payload.Length;
        await response.OutputStream.WriteAsync(payload);
    }

    /// <summary>解析查询串单值（无解码需求：sessionId/name 均为简单 ASCII）</summary>
    private static string? QueryValue(string query, string key) {
        foreach (var pair in query.TrimStart('?').Split('&')) {
            var equals = pair.IndexOf('=');
            if (equals > 0 && string.Equals(pair[..equals], key, StringComparison.OrdinalIgnoreCase)) {
                return pair[(equals + 1)..];
            }
        }
        return null;
    }

    /// <summary>一元 RPC：解析信封 → 分发 → 回写信封（失败也回 200，错误在 result.error）</summary>
    private async Task HandleRpcAsync(HttpListenerContext context) {
        var response = context.Response;
        DshRpcRequest? envelope;
        try {
            envelope = await JsonSerializer.DeserializeAsync(context.Request.InputStream, DshJsonContext.Default.DshRpcRequest)
                ;
        } catch (JsonException ex) {
            GuiDiag.Log($"[DSH-WEB] rpc parse failed {context.Request.Url}: {ex.Message}");
            TryClose(response, 400);
            return;
        }
        if (envelope is null || envelope.Type != "client-request" || string.IsNullOrEmpty(envelope.RpcId)) {
            GuiDiag.Log($"[DSH-WEB] rpc invalid envelope {context.Request.Url}");
            TryClose(response, 400);
            return;
        }
        var args = envelope.Payload?.Args;
        DshRpcResult result;
        try {
            result = await _dispatcher.HandleAsync(envelope.Method, args ?? default, _lifetime.Token);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            GuiDiag.Log($"[DSH-WEB] rpc {envelope.Method} threw {ex.GetType().Name}: {ex.Message}");
            result = DshRpcResults.Fail("rpc/exception", $"处理 {envelope.Method} 失败：{ex.Message}");
        }
        if (!result.Ok) {
            GuiDiag.Log($"[DSH-WEB] rpc {envelope.Method} -> {result.Error?.Code}: {result.Error?.Message}");
        }
        try {
            if (result.Ok && result.Binary is { } binary) {
                await WriteMultipartReplyAsync(response, envelope.RpcId, result, binary);
                return;
            }
            var reply = new DshRpcResponse { RpcId = envelope.RpcId, Result = result };
            var payload = JsonSerializer.SerializeToUtf8Bytes(reply, DshJsonContext.Default.DshRpcResponse);
            response.StatusCode = 200;
            response.ContentType = "application/json; charset=utf-8";
            response.Headers["Cache-Control"] = "no-store";
            response.ContentLength64 = payload.Length;
            await response.OutputStream.WriteAsync(payload);
        } finally {
            TryClose(response, 200);
        }
    }

    /// <summary>
    /// 二进制一元响应：按 DSH gateway 的 multipart 契约回写 —— metadata 字段为 JSON 信封
    /// （value 内保留 null 占位 + attachments 清单），bytes-0 字段为原始字节 Blob。
    /// 前端 parseBinaryResponse 仅在 Content-Type 基类型为 multipart/form-data 时启用。
    /// </summary>
    private static async Task WriteMultipartReplyAsync(HttpListenerResponse response, string rpcId, DshRpcResult result, DshRpcBinaryAttachment binary) {
        const string partName = "bytes-0";
        var boundary = $"dsh-{Guid.NewGuid():N}";
        var metadata = new DshRpcMultipartMetadata {
            RpcId = rpcId,
            Result = result,
            Attachments = [new DshRpcAttachmentRef { Path = binary.Path, Part = partName }],
        };
        var payload = BuildMultipartPayload(boundary, partName, metadata, binary.Bytes);
        response.StatusCode = 200;
        response.ContentType = $"multipart/form-data; boundary={boundary}";
        response.Headers["Cache-Control"] = "no-store";
        response.ContentLength64 = payload.Length;
        await response.OutputStream.WriteAsync(payload);
    }

    /// <summary>
    /// 组装 multipart 响应体（metadata JSON + 原始字节 Blob）。
    /// 一次成型返回完整数组，避免「流写完后指针在末尾再 CopyTo 复制 0 字节」导致 Content-Length 不符、
    /// 客户端无限等待（真机已踩）。
    /// </summary>
    internal static byte[] BuildMultipartPayload(string boundary, string partName, DshRpcMultipartMetadata metadata, byte[] bytes) {
        using var payload = new MemoryStream();
        WriteAscii(payload, $"--{boundary}\r\nContent-Disposition: form-data; name=\"metadata\"\r\n\r\n");
        payload.Write(JsonSerializer.SerializeToUtf8Bytes(metadata, DshJsonContext.Default.DshRpcMultipartMetadata));
        WriteAscii(payload, $"\r\n--{boundary}\r\nContent-Disposition: form-data; name=\"{partName}\"; filename=\"bytes.bin\"\r\nContent-Type: application/octet-stream\r\n\r\n");
        payload.Write(bytes);
        WriteAscii(payload, $"\r\n--{boundary}--\r\n");
        return payload.ToArray();
    }

    /// <summary>写入 multipart 分隔符（ASCII，无 BOM）</summary>
    private static void WriteAscii(Stream stream, string text) {
        var bytes = Encoding.ASCII.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) {
            return;
        }
        _lifetime.Cancel();
        try {
            _listener.Stop();
            _listener.Close();
        } catch (Exception ex) {
            GuiDiag.Log($"[DSH-WEB] listener stop skipped: {ex.GetType().Name}");
        }
        if (_acceptLoop is not null) {
            await _acceptLoop;
        }
        _lifetime.Dispose();
        GuiDiag.Log($"[DSH-WEB] stopped {BaseUrl}");
    }
}
