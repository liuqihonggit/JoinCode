namespace IO.ProcessService;

public sealed partial class GitHubApiClient {
    private static string EnsureTrailingSlash(string url) => url.EndsWith('/') ? url : url + "/";

    private static string NormalizePath(string path) => path.StartsWith('/') ? path[1..] : path;

    private static HttpRequestMessage BuildRequest(
        HttpMethod method,
        string pathOrUrl,
        string? body,
        IReadOnlyDictionary<string, string>? query,
        string token,
        Uri baseUri) {
        var request = new HttpRequestMessage(method, ResolveRequestUri(pathOrUrl, baseUri, query));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 日志/API 传输压缩: 跨境裸带宽 ~27KB/s,gzip 压缩率 5-10x(响应侧 OpenContentStreamAsync 手动解压,
        // handler 的 AutomaticDecompression 未启用时 .NET 保留原始 gzip 流由我们解压)
        if (!request.Headers.AcceptEncoding.Any()) {
            request.Headers.AcceptEncoding.ParseAdd("gzip");
        }

        if (!string.IsNullOrEmpty(body)) {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }
        return request;
    }

    /// <summary>
    /// 打开响应内容流 — Content-Encoding: gzip 时包 GZipStream 解压(手动协商压缩的响应侧配对)
    /// <para>请求侧 BuildRequest 已声明 Accept-Encoding: gzip;服务器不支持时无该头,原文直读(向后兼容)</para>
    /// <para>gzip 解压后是原始字节流(zip 魔数检测/纯文本逐行由 ReadLogStreamLinesAsync 处理,双层解压天然支持)</para>
    /// </summary>
    private static async ValueTask<Stream> OpenContentStreamAsync(HttpResponseMessage resp, CancellationToken ct) {
        var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        foreach (var encoding in resp.Content.Headers.ContentEncoding) {
            if (string.Equals(encoding, "gzip", StringComparison.OrdinalIgnoreCase)) {
                return new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionMode.Decompress);
            }
        }
        return stream;
    }

    /// <summary>
    /// 解析请求 URI — 相对路径拼到当前路由基地址；Link header 返回的绝对 next 若仍指向旧路由，
    /// 重绑到当前路由（保留 base 路径前缀，动态路由切换后分页不回落旧地址）
    /// </summary>
    private static Uri ResolveRequestUri(string pathOrUrl, Uri baseUri, IReadOnlyDictionary<string, string>? query) {
        if (pathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)) {
            var absolute = new Uri(pathOrUrl);
            if (string.Equals(absolute.Scheme, baseUri.Scheme, StringComparison.OrdinalIgnoreCase)
                && string.Equals(absolute.Authority, baseUri.Authority, StringComparison.OrdinalIgnoreCase)) {
                return absolute;
            }
            return new Uri(baseUri, absolute.PathAndQuery.TrimStart('/'));
        }
        return new Uri(baseUri, BuildUri(pathOrUrl, query));
    }

    private static Uri BuildUri(string path, IReadOnlyDictionary<string, string>? query) {
        if (query is null || query.Count == 0) return new Uri(path, UriKind.Relative);

        var sb = new StringBuilder(path);
        sb.Append(path.Contains('?') ? '&' : '?');
        var first = true;
        foreach (var kvp in query) {
            if (!first) sb.Append('&');
            sb.Append(Uri.EscapeDataString(kvp.Key));
            sb.Append('=');
            sb.Append(Uri.EscapeDataString(kvp.Value));
            first = false;
        }
        return new Uri(sb.ToString(), UriKind.Relative);
    }

    /// <summary>
    /// 读取响应体并把传输层读取失败映射为 StatusCode=0 响应；调用方取消继续抛出
    /// <para>ResponseHeadersRead 只覆盖响应头阶段，断连/截断可能发生在后续 body 读取</para>
    /// </summary>
    private async Task<(string Body, GitHubApiResponse? Failure)> ReadBodyOrFailureAsync(HttpResponseMessage response, CancellationToken ct) {
        try {
            return (await ReadBodyAsync(response, ct).ConfigureAwait(false), null);
        } catch (Exception ex) {
            ct.ThrowIfCancellationRequested();
            _logger?.LogError(ex, "GitHub API 响应体读取失败: {Uri}", response.RequestMessage?.RequestUri);
            var friendlyError = await BuildNetworkErrorMessageAsync(ex, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return (string.Empty, new GitHubApiResponse { Success = false, StatusCode = 0, Error = friendlyError });
        }
    }

    /// <summary>
    /// 读取响应体文本 — Content-Encoding: gzip 时先解压(与 OpenContentStreamAsync 同语义,JSON API 路径配对)
    /// <para>BuildRequest 已全局声明 Accept-Encoding: gzip,所有响应读取点都必须配对解压,否则 gzip 字节被当 UTF-8 文本产生乱码</para>
    /// </summary>
    private static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken ct) {
        await using var stream = await OpenContentStreamAsync(response, ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
    }

    private static string? ParseLinkHeaderNext(System.Net.Http.Headers.HttpResponseHeaders headers) {
        if (!headers.Contains("Link")) return null;
        var linkHeader = headers.GetValues("Link").FirstOrDefault();
        if (string.IsNullOrEmpty(linkHeader)) return null;

        var parts = linkHeader.Split(',');
        foreach (var part in parts) {
            var trimmed = part.Trim();
            if (!trimmed.Contains("rel=\"next\"", StringComparison.OrdinalIgnoreCase)) continue;
            var start = trimmed.IndexOf('<');
            var end = trimmed.IndexOf('>');
            if (start >= 0 && end > start) return trimmed[(start + 1)..end];
        }
        return null;
    }

    private string? ExtractErrorMessage(string body) {
        if (string.IsNullOrEmpty(body)) return null;
        if (body[0] != '{') return body.Length > 500 ? body[..500] : body;
        try {
            var dto = JsonSerializer.Deserialize(body, GitHubApiJsonContext.Default.GitHubErrorMessageDto);
            if (dto is null) return body.Length > 500 ? body[..500] : body;
            var parts = new List<string>(1 + dto.Errors.Count);
            if (dto.Message is { } msg) parts.Add(msg);
            foreach (var e in dto.Errors) {
                if (string.IsNullOrEmpty(e.Message)) continue;
                var detail = e.Message ?? string.Empty;
                if (!string.IsNullOrEmpty(e.Field)) detail = $"{e.Field}: {detail}";
                if (!string.IsNullOrEmpty(e.Code)) detail = $"{detail} (code: {e.Code})";
                parts.Add(detail);
            }
            return parts.Count > 0 ? string.Join("; ", parts) : (body.Length > 500 ? body[..500] : body);
        }
        catch (Exception ex) {
            _logger?.LogWarning(ex, "GitHub 错误响应解析失败，回退为截断原文");
        }
        return body.Length > 500 ? body[..500] : body;
    }

    internal string MergeJsonArrays(IReadOnlyList<string> bodies) {
        // 探测第一页结构: 顶层数组(arrayKey=null) 或 对象包裹键(如 jobs/check_runs/items/workflow_runs)
        string? arrayKey = null;
        try {
            using var probe = JsonDocument.Parse(bodies[0]);
            if (probe.RootElement.ValueKind == JsonValueKind.Array) {
                arrayKey = null;
            } else if (probe.RootElement.ValueKind == JsonValueKind.Object) {
                foreach (var prop in probe.RootElement.EnumerateObject()) {
                    if (prop.Value.ValueKind == JsonValueKind.Array) { arrayKey = prop.Name; break; }
                }
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "MergeJsonArrays 探测第一页结构失败,退化为返回第一页");
            return bodies[0];
        }

        // 合并所有页的目标数组,同时计数(用于更新 total_count)
        var sb = new StringBuilder("[");
        var first = true;
        var totalCount = 0;
        var skippedPages = 0;
        for (var i = 0; i < bodies.Count; i++) {
            var body = bodies[i];
            if (string.IsNullOrEmpty(body)) continue;
            try {
                using var doc = JsonDocument.Parse(body);
                JsonElement.ArrayEnumerator enumerator;
                if (arrayKey is null && doc.RootElement.ValueKind == JsonValueKind.Array) {
                    enumerator = doc.RootElement.EnumerateArray();
                } else if (arrayKey is not null
                           && doc.RootElement.ValueKind == JsonValueKind.Object
                           // arrayKey 为运行时探测的动态键名，无法用固定 [JsonPropertyName] DTO 表达，
                           // 属动态字段过滤场景（AGENTS.md 规则3豁免），保留 TryGetProperty。
                           && doc.RootElement.TryGetProperty(arrayKey, out var arr)
                           && arr.ValueKind == JsonValueKind.Array) {
                    enumerator = arr.EnumerateArray();
                } else {
                    continue;
                }
                foreach (var item in enumerator) {
                    if (!first) sb.Append(',');
                    sb.Append(item.GetRawText());
                    first = false;
                    totalCount++;
                }
            } catch (Exception ex) {
                skippedPages++;
                _logger?.LogWarning(ex, "MergeJsonArrays 第 {Index} 页 JSON 解析失败,跳过该页继续合并(已跳过 {Skipped} 页)", i, skippedPages);
            }
        }
        sb.Append(']');
        var mergedArray = sb.ToString();

        // 顶层数组直接返回合并结果
        if (arrayKey is null) return mergedArray;

        // 对象结构: 重建为 {第一页非数组属性..., arrayKey:合并数组}, total_count 更新为实际总数
        return RebuildPaginatedObject(bodies[0], arrayKey, mergedArray, totalCount);
    }

    /// <summary>
    /// 重建分页对象: 保留第一页所有属性,替换数组属性为合并后数组,更新 total_count 为实际元素总数
    /// </summary>
    private static string RebuildPaginatedObject(string firstBody, string arrayKey, string mergedArray, int totalCount) {
        var sb = new StringBuilder("{");
        var firstProp = true;
        try {
            using var doc = JsonDocument.Parse(firstBody);
            foreach (var prop in doc.RootElement.EnumerateObject()) {
                if (!firstProp) sb.Append(',');
                firstProp = false;
                sb.Append('"').Append(prop.Name).Append("\":");
                if (prop.Name == arrayKey) {
                    sb.Append(mergedArray);
                } else if (prop.Name == "total_count" && prop.Value.ValueKind == JsonValueKind.Number) {
                    sb.Append(totalCount);
                } else {
                    sb.Append(prop.Value.GetRawText());
                }
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[GH-API] pagination rebuild degraded op=rebuild_paginated_object error={ex.GetType().Name} reason={ex.Message}");
            return mergedArray;
        }
        sb.Append('}');
        return sb.ToString();
    }
}
