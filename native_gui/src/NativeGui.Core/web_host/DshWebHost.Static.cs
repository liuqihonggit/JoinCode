namespace JoinCode.Gui.WebHost;

internal sealed partial class DshWebHost {
    /// <summary>combo 路由：<c>/plugins/??a,b&amp;rev=x</c> 按序拼接（保留 DSH 原始 URL 形态）</summary>
    private async Task ServeComboAsync(HttpListenerContext context, string raw) {
        var list = raw[ComboPrefix.Length..];
        var end = list.IndexOf('&');
        if (end >= 0) {
            list = list[..end];
        }
        var response = context.Response;
        response.StatusCode = 200;
        response.ContentType = "text/javascript; charset=utf-8";
        response.Headers["Cache-Control"] = "no-store";
        foreach (var item in list.Split(',', StringSplitOptions.RemoveEmptyEntries)) {
            var file = ResolveUnderRoot(Path.Combine("plugins", item));
            if (file is null || !File.Exists(file)) {
                GuiDiag.Log($"[DSH-WEB] combo item missing: {item}");
                continue;
            }
            await using var stream = File.OpenRead(file);
            await stream.CopyToAsync(response.OutputStream);
            await response.OutputStream.WriteAsync("\n;"u8.ToArray());
        }
        TryClose(response, 200);
    }

    /// <summary>静态文件（index.html 不缓存并注入待确认收件箱脚本；资产短缓存）</summary>
    private async Task ServeFileAsync(HttpListenerContext context, string relative) {
        var response = context.Response;
        var file = ResolveUnderRoot(relative);
        if (file is null || !File.Exists(file)) {
            GuiDiag.Log($"[DSH-WEB] 404 {relative}");
            TryClose(response, 404);
            return;
        }
        var extension = Path.GetExtension(file);
        response.StatusCode = 200;
        response.ContentType = ContentTypes.TryGetValue(extension, out var contentType) ? contentType : "application/octet-stream";
        response.Headers["Cache-Control"] = "no-store";
        byte[] content;
        if (string.Equals(relative, "index.html", StringComparison.OrdinalIgnoreCase)) {
            var html = InjectPendingConfirmationUi(await File.ReadAllTextAsync(file, Encoding.UTF8));
            if (JccFeatureFlags.LoginGuideEnabled) html = InjectLoginGuideUi(html);
            content = JccFeatureFlags.UnifiedConfigCenterEnabled ? InjectConfigCenterUi(html) : html;
        } else {
            content = await File.ReadAllBytesAsync(file);
        }
        response.ContentLength64 = content.Length;
        await response.OutputStream.WriteAsync(content);
        TryClose(response, 200);
    }

    /// <summary>
    /// 在 DSH index.html 的 <c>&lt;/body&gt;</c> 前注入收件箱脚本；已含标记时原样返回（幂等）。
    /// 资产由第三方构建产物提供，不直接改写缓存目录，避免升级资产覆盖。
    /// </summary>
    /// <param name="html">原始 index.html 文本。</param>
    /// <returns>注入后的 UTF-8 字节。</returns>
    internal static byte[] InjectPendingConfirmationUi(string html) {
        if (html.Contains(DshPendingConfirmationUi.InjectionMarker, StringComparison.Ordinal)) {
            return Encoding.UTF8.GetBytes(html);
        }
        var tag = DshPendingConfirmationUi.ScriptTag;
        var closeBody = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        var injected = closeBody >= 0
            ? string.Concat(html.AsSpan(0, closeBody), tag, html.AsSpan(closeBody))
            : string.Concat(html, tag);
        return Encoding.UTF8.GetBytes(injected);
    }

    /// <summary>在 DSH index.html 的 <c>&lt;/body&gt;</c> 前注入登录引导脚本；已含标记时原样返回（幂等）。</summary>
    internal static byte[] InjectLoginGuideUi(byte[] html) {
        var text = Encoding.UTF8.GetString(html);
        if (text.Contains(DshLoginGuideUi.InjectionMarker, StringComparison.Ordinal)) {
            return html;
        }
        var tag = DshLoginGuideUi.ScriptTag;
        var closeBody = text.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        var injected = closeBody >= 0
            ? string.Concat(text.AsSpan(0, closeBody), tag, text.AsSpan(closeBody))
            : string.Concat(text, tag);
        return Encoding.UTF8.GetBytes(injected);
    }

    /// <summary>在 DSH index.html 的 <c>&lt;/body&gt;</c> 前注入配置中心脚本；已含标记时原样返回（幂等）。</summary>
    internal static byte[] InjectConfigCenterUi(byte[] html) {
        var text = Encoding.UTF8.GetString(html);
        if (text.Contains(DshConfigCenterUi.InjectionMarker, StringComparison.Ordinal)) {
            return html;
        }
        var tag = DshConfigCenterUi.ScriptTag;
        var closeBody = text.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        var injected = closeBody >= 0
            ? string.Concat(text.AsSpan(0, closeBody), tag, text.AsSpan(closeBody))
            : string.Concat(text, tag);
        return Encoding.UTF8.GetBytes(injected);
    }

    /// <summary>待确认收件箱脚本（只读静态资产；非 GET 返回 405，避免被误用为 RPC 路径）。</summary>
    private async Task ServePendingUiAsync(HttpListenerContext context) {
        await ServeInjectedScriptAsync(context, DshPendingConfirmationUi.Script);
    }

    /// <summary>登录引导脚本（只读静态资产；总开关关闭时 404，避免页面加载已关闭功能的脚本；非 GET 返回 405）。</summary>
    private async Task ServeLoginGuideUiAsync(HttpListenerContext context) {
        if (!JccFeatureFlags.LoginGuideEnabled) {
            TryClose(context.Response, 404);
            return;
        }
        await ServeInjectedScriptAsync(context, DshLoginGuideUi.Script);
    }

    /// <summary>配置中心脚本（只读静态资产；总开关关闭时 404，非 GET 返回 405）。</summary>
    private async Task ServeConfigUiAsync(HttpListenerContext context) {
        if (!JccFeatureFlags.UnifiedConfigCenterEnabled) {
            TryClose(context.Response, 404);
            return;
        }
        await ServeInjectedScriptAsync(context, DshConfigCenterUi.Script);
    }

    /// <summary>注入型只读脚本的公共服务逻辑（GET 200 / 非 GET 405）。</summary>
    private static async Task ServeInjectedScriptAsync(HttpListenerContext context, string script) {
        var response = context.Response;
        if (!string.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase)) {
            TryClose(response, 405);
            return;
        }
        var payload = Encoding.UTF8.GetBytes(script);
        response.StatusCode = 200;
        response.ContentType = "text/javascript; charset=utf-8";
        response.Headers["Cache-Control"] = "no-store";
        response.ContentLength64 = payload.Length;
        await response.OutputStream.WriteAsync(payload);
        TryClose(response, 200);
    }

    /// <summary>拼接并把路径限制在资产根内（防目录穿越）</summary>
    private string? ResolveUnderRoot(string relative) {
        var root = Path.GetFullPath(_root) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    /// <summary>尽力关闭响应（连接已被对端断开时忽略）</summary>
    private static void TryClose(HttpListenerResponse response, int statusCode) {
        try {
            response.StatusCode = statusCode;
            response.Close();
        } catch (Exception ex) {
            GuiDiag.Log($"[DSH-WEB] close {statusCode} skipped: {ex.GetType().Name}");
        }
    }

    /// <summary>让操作系统分配一个空闲回环端口</summary>
    private static int FindFreePort() {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

}
