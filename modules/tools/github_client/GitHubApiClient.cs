namespace IO.ProcessService;

/// <summary>
/// GitHub REST API 客户端实现 — HttpClient 直调 https://api.github.com，摆脱系统 gh CLI 依赖
/// <para>ADR: 0073 — 替代 GitHubCommandRunner 起子进程方案</para>
/// <para>Token: JCC_GITHUB_TOKEN → GITHUB_TOKEN → gh CLI 存储位置(Credential Manager/hosts.yml) → 抛 ConfigurationException</para>
/// <para>Base URL: JCC_GITHUB_API_URL 默认 https://api.github.com（支持 Enterprise）</para>
/// <para>Rate limit: 403 + X-RateLimit-Remaining:0 → Retry-After → 重试（最多 3 次）</para>
/// <para>SendAsync 取消: 调用方取消继续抛出；HttpClient 自身超时映射为 StatusCode=0 的网络失败</para>
/// <para>分页: Link header rel=next，paginate=true 时自动跟随合并 JSON 数组</para>
/// </summary>
public sealed partial class GitHubApiClient : ServiceEntity, IGitHubApiClient {
    private readonly HttpClient _httpClient;
    private readonly IFileSystem _fs;
    private readonly Func<string?>? _ghTokenResolver;
    private readonly IDownloader? _downloader;
    private readonly ILogger<GitHubApiClient>? _logger;

    private const string DefaultBaseUrl = JccEndpoints.GitHubApiBase + "/";
    private const string AcceptHeader = "application/vnd.github+json";
    private const string UserAgent = "jcc/1.0";
    private const int MaxRateLimitRetries = 3;
    private const int Max5xxRetries = 3;

    private static bool Is5xxRetryable(int statusCode) => statusCode is >= 500 and < 600;

    private static TimeSpan Compute5xxBackoff(int retry) => TimeSpan.FromSeconds(Math.Pow(2, retry));

    /// <summary>
    /// 构造 GitHub REST API 客户端
    /// </summary>
    /// <param name="httpClient">HTTP 客户端实例</param>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="ghTokenResolver">可选自定义 token 解析器</param>
    /// <param name="downloader">多线程分片下载器(artifact 下载用,可选,未注入时回退单线程流式)</param>
    public GitHubApiClient(
        HttpClient httpClient,
        IFileSystem fs,
        ILogger<GitHubApiClient>? logger = null,
        Func<string?>? ghTokenResolver = null,
        IDownloader? downloader = null) {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _ghTokenResolver = ghTokenResolver;
        _downloader = downloader;
        _logger = logger;

        if (_httpClient.BaseAddress is null) {
            var baseUrl = Environment.GetEnvironmentVariable(JccEnvVar.GithubApiUrl.ToValue());
            _httpClient.BaseAddress = new Uri(string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : EnsureTrailingSlash(baseUrl));
        }

        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0) {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        }

        if (!_httpClient.DefaultRequestHeaders.Accept.Any(a => a.MediaType == AcceptHeader)) {
            _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(AcceptHeader));
        }
    }

    /// <summary>
    /// 通用 REST API 调用 — 构造请求 → 发送 → 处理 rate limit → 解析响应 → 分页合并
    /// </summary>
    public async Task<GitHubApiResponse> SendAsync(
        HttpMethod method,
        string path,
        string? body = null,
        IReadOnlyDictionary<string, string>? query = null,
        bool paginate = false,
        CancellationToken ct = default) {
        var token = ResolveToken();
        var effectivePath = NormalizePath(path);
        var allBodies = new List<string>();
        string? nextUrl = null;
        var lastStatusCode = 0;
        var isFirstPage = true;
        var routeSwitched = false;
        var retry5xx = 0;

        while (true) {
            using var request = BuildRequest(method, isFirstPage ? effectivePath : (nextUrl ?? effectivePath), body, query, token, isFirstPage);
            HttpResponseMessage response;
            try {
                response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            } catch (Exception ex) {
                ct.ThrowIfCancellationRequested();
                _logger?.LogError(ex, "GitHub API 请求失败: {Method} {Path}", method, path);
                if (!routeSwitched && await TrySwitchToFallbackRouteAsync(ct).ConfigureAwait(false)) {
                    routeSwitched = true;
                    isFirstPage = true;
                    nextUrl = null;
                    allBodies.Clear();
                    continue;
                }
                var friendlyError = await BuildNetworkErrorMessageAsync(ex, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                return new GitHubApiResponse { Success = false, StatusCode = 0, Error = friendlyError };
            }

            using (response) {
                lastStatusCode = (int)response.StatusCode;
                var (responseBody, readFailure) = await ReadBodyOrFailureAsync(response, ct).ConfigureAwait(false);
                if (readFailure is not null) return readFailure;

                if (IsRateLimited(response)) {
                    var retryAfter = ParseRetryAfter(response);
                    if (retryAfter is null || retryAfter.Value > TimeSpan.FromMinutes(1)) {
                        return new GitHubApiResponse { Success = false, StatusCode = 429, Error = $"GitHub rate limit exceeded. {responseBody}" };
                    }
                    _logger?.LogWarning("GitHub rate limit 命中，{Delay}s 后重试", retryAfter.Value.TotalSeconds);
                    await Task.Delay(retryAfter.Value, ct).ConfigureAwait(false);
                    continue;
                }

                if (!response.IsSuccessStatusCode) {
                    if (Is5xxRetryable(lastStatusCode) && retry5xx < Max5xxRetries) {
                        retry5xx++;
                        var backoff = Compute5xxBackoff(retry5xx);
                        _logger?.LogWarning("GitHub API 5xx({Code}), 第{Retry}次重试,{Backoff:F0}s 后重试: {Method} {Path}", lastStatusCode, retry5xx, backoff.TotalSeconds, method, path);
                        await Task.Delay(backoff, ct).ConfigureAwait(false);
                        continue;
                    }
                    var errorMsg = ExtractErrorMessage(responseBody) ?? $"HTTP {lastStatusCode}";
                    return new GitHubApiResponse { Success = false, StatusCode = lastStatusCode, Error = errorMsg, Body = responseBody };
                }

                allBodies.Add(responseBody);
                retry5xx = 0;
                nextUrl = ParseLinkHeaderNext(response.Headers);

                if (!paginate || string.IsNullOrEmpty(nextUrl)) {
                    break;
                }
            }

            isFirstPage = false;
            body = null;
            query = null;
        }

        var merged = paginate && allBodies.Count > 1 ? MergeJsonArrays(allBodies) : allBodies[0];
        return new GitHubApiResponse { Success = true, StatusCode = lastStatusCode, Body = merged, NextPageUrl = nextUrl };
    }

    /// <summary>
    /// 获取 Actions Run 日志 — GET /repos/{owner}/{repo}/actions/runs/{runId}/logs
    /// <para>自动检测响应格式: zip(多文件,逐 entry 逐行) 或纯文本(逐行),无法识别时友好报错</para>
    /// </summary>
    public async IAsyncEnumerable<string> GetRunLogsAsync(
        string owner,
        string repo,
        long runId,
        [EnumeratorCancellation] CancellationToken ct = default) {
        var path = $"repos/{owner}/{repo}/actions/runs/{runId}/logs";
        if (_downloader is not null) {
            var shard = await TryShardDownloadLogFileAsync(_downloader, path, ct).ConfigureAwait(false);
            if (shard is not null) {
                await foreach (var line in ReadShardedLogLinesAsync(shard, $"run {runId}", ct).ConfigureAwait(false)) {
                    yield return line;
                }
                yield break;
            }
        }
        var token = ResolveToken();
        HttpResponseMessage? response = null;
        var retry5xx = 0;
        while (true) {
            using var request = BuildRequest(HttpMethod.Get, path, null, null, token, true);
            string? fetchError = null;
            var canceled = false;
            try {
                response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) { canceled = true; } catch (Exception ex) {
                _logger?.LogError(ex, "获取 Run 日志失败: runId={RunId}", runId);
                fetchError = $"[ERROR] 获取 Run 日志失败: {ex.Message}";
            }

            if (canceled) yield break;
            if (fetchError is not null) {
                yield return fetchError;
                yield break;
            }

            var resp = response ?? throw new InvalidOperationException("GitHub API response was null");
            if (!resp.IsSuccessStatusCode) {
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) {
                    resp.Dispose();
                    yield return $"[ERROR] 日志不存在(run {runId} 可能被取消或未产生日志)。提示: 用 gh run view {runId} 查看 run 状态";
                    yield break;
                }
                if (Is5xxRetryable((int)resp.StatusCode) && retry5xx < Max5xxRetries) {
                    retry5xx++;
                    var backoff = Compute5xxBackoff(retry5xx);
                    _logger?.LogWarning("GitHub 日志 API 5xx({Code}), 第{Retry}次重试,{Backoff:F0}s 后重试: run {RunId}", (int)resp.StatusCode, retry5xx, backoff.TotalSeconds, runId);
                    resp.Dispose();
                    await Task.Delay(backoff, ct).ConfigureAwait(false);
                    continue;
                }
                var errBody = await ReadBodyAsync(resp, ct).ConfigureAwait(false);
                resp.Dispose();
                yield return $"[ERROR] HTTP {(int)resp.StatusCode}: {ExtractErrorMessage(errBody)}";
                yield break;
            }
            break;
        }

        var runResp = response ?? throw new InvalidOperationException("GitHub API response was null");
        using (runResp) {
            await using var stream = await OpenContentStreamAsync(runResp, ct).ConfigureAwait(false);
            await foreach (var line in ReadLogStreamLinesAsync(stream, $"run {runId}", ct).ConfigureAwait(false)) {
                yield return line;
            }
        }
    }

    /// <summary>
    /// 获取 Actions Job 日志 — GET /repos/{owner}/{repo}/actions/jobs/{jobId}/logs
    /// <para>自动检测响应格式: zip(多文件,逐 entry 逐行) 或纯文本(逐行),无法识别时友好报错</para>
    /// <para>GitHub job logs API 通常返回纯文本(重定向到下载 URL)，run logs API 返回 zip</para>
    /// </summary>
    public async IAsyncEnumerable<string> GetJobLogsAsync(
        string owner,
        string repo,
        long jobId,
        [EnumeratorCancellation] CancellationToken ct = default) {
        var path = $"repos/{owner}/{repo}/actions/jobs/{jobId}/logs";
        if (_downloader is not null) {
            var shard = await TryShardDownloadLogFileAsync(_downloader, path, ct).ConfigureAwait(false);
            if (shard is not null) {
                await foreach (var line in ReadShardedLogLinesAsync(shard, $"job {jobId}", ct).ConfigureAwait(false)) {
                    yield return line;
                }
                yield break;
            }
        }
        var token = ResolveToken();
        HttpResponseMessage? response = null;
        var retry5xx = 0;
        while (true) {
            using var request = BuildRequest(HttpMethod.Get, path, null, null, token, true);
            string? fetchError = null;
            var canceled = false;
            try {
                response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) { canceled = true; } catch (Exception ex) {
                _logger?.LogError(ex, "获取 Job 日志失败: jobId={JobId}", jobId);
                fetchError = $"[ERROR] 获取 Job 日志失败: {ex.Message}";
            }

            if (canceled) yield break;
            if (fetchError is not null) {
                yield return fetchError;
                yield break;
            }

            var resp = response ?? throw new InvalidOperationException("GitHub API response was null");
            if (!resp.IsSuccessStatusCode) {
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) {
                    resp.Dispose();
                    yield return $"[ERROR] 日志不存在(job {jobId} 可能被取消或未产生日志)。提示: 用 gh run view 查看 job 状态";
                    yield break;
                }
                if (Is5xxRetryable((int)resp.StatusCode) && retry5xx < Max5xxRetries) {
                    retry5xx++;
                    var backoff = Compute5xxBackoff(retry5xx);
                    _logger?.LogWarning("GitHub 日志 API 5xx({Code}), 第{Retry}次重试,{Backoff:F0}s 后重试: job {JobId}", (int)resp.StatusCode, retry5xx, backoff.TotalSeconds, jobId);
                    resp.Dispose();
                    await Task.Delay(backoff, ct).ConfigureAwait(false);
                    continue;
                }
                var errBody = await ReadBodyAsync(resp, ct).ConfigureAwait(false);
                resp.Dispose();
                yield return $"[ERROR] HTTP {(int)resp.StatusCode}: {ExtractErrorMessage(errBody)}";
                yield break;
            }
            break;
        }

        var jobResp = response ?? throw new InvalidOperationException("GitHub API response was null");
        using (jobResp) {
            await using var stream = await OpenContentStreamAsync(jobResp, ct).ConfigureAwait(false);
            await foreach (var line in ReadLogStreamLinesAsync(stream, $"job {jobId}", ct).ConfigureAwait(false)) {
                yield return line;
            }
        }
    }

    /// <summary>
    /// 自动检测日志流格式并逐行 yield — zip(PK 魔数)解压逐 entry 逐行,否则当纯文本逐行
    /// <para>分叉处理: zip 全量缓冲(ZipArchive 需要 seek);纯文本真正流式(不缓冲,调用方 break 即停止下载)</para>
    /// <para>scope 用于错误信息标识来源(run N / job N)</para>
    /// </summary>
    private async IAsyncEnumerable<string> ReadLogStreamLinesAsync(
        Stream stream, string scope,
        [EnumeratorCancellation] CancellationToken ct) {
        // 先读前 2 字节检测格式(zip 魔数 PK = 0x50 0x4B)
        var prefix = new byte[2];
        var prefixRead = 0;
        while (prefixRead < 2) {
            var n = await stream.ReadAsync(prefix.AsMemory(prefixRead), ct).ConfigureAwait(false);
            if (n == 0) break;
            prefixRead += n;
        }

        if (prefixRead == 0) {
            yield return BuildEmptyResponseError(scope);
            yield break;
        }

        var isZip = IsZipPrefix(prefix, prefixRead);

        if (isZip) {
            // ZIP: 需要全量缓冲(ZipArchive 需要 seek)
            await using var memStream = new MemoryStream();
            memStream.Write(prefix, 0, prefixRead);
            await stream.CopyToAsync(memStream, ct).ConfigureAwait(false);
            memStream.Position = 0;

            // 收集到 List 再 yield(CS1626: yield 不能在带 catch 的 try 块中)
            List<string>? zipLines = null;
            string? zipErrorMsg = null;
            var buffer = memStream.GetBuffer();
            try {
                await using var archive = new System.IO.Compression.ZipArchive(memStream, System.IO.Compression.ZipArchiveMode.Read);
                zipLines = new List<string>();
                foreach (var entry in archive.Entries) {
                    if (entry.Length == 0) continue;
                    await using var entryStream = entry.Open();
                    // GitHub 归档通常 UTF-8；显式启用 BOM 检测以兼容 UTF-16 条目
                    using var reader = new StreamReader(entryStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    string? line;
                    while ((line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) is not null) {
                        zipLines.Add(AnsiStripper.Strip(FormatZipEntryLine(entry.Name, line)));
                    }
                }
            } catch (Exception ex) {
                // 友好错误: 包含 scope、响应大小、前 4 字节 hex、原始异常
                zipErrorMsg = BuildZipDecompressionError(scope, ex, buffer, memStream.Length);
            }

            if (zipErrorMsg is not null) {
                yield return zipErrorMsg;
                yield break;
            }
            if (zipLines is not null) {
                foreach (var l in zipLines) yield return l;
            }
            yield break;
        }

        // 纯文本: 真正流式,不缓冲到 MemoryStream
        // PrefixStream 拼接已读的前缀字节 + 剩余网络流,StreamReader 逐行读
        // 调用方 break 时,ReadLineAsync 不再调用,底层立即停止下载
        var prefixBytes = prefixRead == 2 ? prefix : prefix.AsSpan(0, prefixRead).ToArray();
        await using var concatStream = new PrefixStream(prefixBytes, stream);
        using var textReader = new StreamReader(concatStream);
        string? textLine;
        while ((textLine = await textReader.ReadLineAsync(ct).ConfigureAwait(false)) is not null) {
            yield return AnsiStripper.Strip(textLine);
        }
    }

    /// <summary>
    /// 检测前缀字节是否为 ZIP 魔数(PK = 0x50 0x4B)。
    /// <para>纯计算:prefixRead ≥ 2 且前两字节为 PK 时返回 true。</para>
    /// </summary>
    /// <param name="prefix">前缀字节缓冲(至少 2 字节)。</param>
    /// <param name="prefixRead">实际读取的字节数。</param>
    /// <returns>true 表示是 ZIP 流。</returns>
    internal static bool IsZipPrefix(byte[] prefix, int prefixRead) {
        return prefixRead >= 2 && prefix[0] == 0x50 && prefix[1] == 0x4B;
    }

    /// <summary>
    /// 构造空响应错误消息。
    /// <para>纯计算:scope 标识来源(run N / job N)。</para>
    /// </summary>
    /// <param name="scope">来源标识(如 "run 123" 或 "job 456")。</param>
    /// <returns>空响应错误消息字符串。</returns>
    internal static string BuildEmptyResponseError(string scope) {
        return $"[ERROR] {scope} 日志响应为空(0 字节)，可能是日志已过期或权限不足";
    }

    /// <summary>
    /// 格式化 ZIP entry 行:[entryName] line。
    /// <para>纯计算:为 ZIP 解压后的每行添加 entry 名前缀,便于区分来源文件。</para>
    /// </summary>
    /// <param name="entryName">ZIP entry 文件名。</param>
    /// <param name="line">entry 内的一行内容。</param>
    /// <returns>格式化后的行字符串。</returns>
    internal static string FormatZipEntryLine(string entryName, string line) {
        return $"[{entryName}] {line}";
    }

    /// <summary>
    /// 构造 ZIP 解压失败错误消息:包含 scope、响应大小、前 4 字节 hex、原始异常。
    /// <para>纯计算:友好错误,建议用 gh run view --log 系统命令验证。</para>
    /// </summary>
    /// <param name="scope">来源标识。</param>
    /// <param name="ex">解压异常。</param>
    /// <param name="buffer">响应字节缓冲(用于提取前 4 字节 hex)。</param>
    /// <param name="length">响应总长度。</param>
    /// <returns>ZIP 解压失败错误消息字符串。</returns>
    internal static string BuildZipDecompressionError(string scope, Exception ex, byte[] buffer, long length) {
        var hexPrefix = Convert.ToHexString(buffer, 0, (int)Math.Min(4, length));
        return $"[ERROR] {scope} 日志 ZIP 解压失败: {ex.Message}\n  响应大小={length} 字节, 前4字节={hexPrefix}\n  可能原因: 日志格式变更、响应被截断或损坏。建议用 gh run view --log 系统命令验证";
    }

    /// <summary>
    /// 拼接流 — 已读的前缀字节 + 剩余网络流,用于纯文本日志流式读取(避免全量缓冲)
    /// <para>前缀字节先读,读完后透传到底层流;不支持 seek(网络流不可 seek)</para>
    /// </summary>
    private sealed class PrefixStream : Stream {
        private readonly byte[] _prefix;
        private readonly Stream _rest;
        private int _prefixPos;
        private bool _restEof;

        /// <summary>构造拼接流,注入前缀字节和剩余流</summary>
        public PrefixStream(byte[] prefix, Stream rest) {
            _prefix = prefix;
            _rest = rest;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) {
            var total = 0;
            if (_prefixPos < _prefix.Length) {
                var n = Math.Min(count, _prefix.Length - _prefixPos);
                Buffer.BlockCopy(_prefix, _prefixPos, buffer, offset, n);
                _prefixPos += n;
                total += n;
                offset += n;
                count -= n;
            }
            if (count > 0 && !_restEof) {
                var n = _rest.Read(buffer, offset, count);
                if (n == 0) _restEof = true;
                total += n;
            }
            return total;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) {
            var total = 0;
            if (_prefixPos < _prefix.Length) {
                var n = Math.Min(buffer.Length, _prefix.Length - _prefixPos);
                _prefix.AsSpan(_prefixPos, n).CopyTo(buffer.Span);
                _prefixPos += n;
                total += n;
                buffer = buffer[n..];
            }
            if (buffer.Length > 0 && !_restEof) {
                var n = await _rest.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (n == 0) _restEof = true;
                total += n;
            }
            return total;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// 上传 Release asset — 二进制上传到 uploads.github.com
    /// </summary>
    public async Task<GitHubApiResponse> UploadAssetAsync(
        string owner,
        string repo,
        long releaseId,
        string fileName,
        Stream fileStream,
        CancellationToken ct = default) {
        var token = ResolveToken();
        var uploadsBase = Environment.GetEnvironmentVariable("JCC_GITHUB_UPLOADS_URL") ?? "https://uploads.github.com/";
        uploadsBase = EnsureTrailingSlash(uploadsBase);
        var uploadUrl = $"{uploadsBase}repos/{owner}/{repo}/releases/{releaseId}/assets?name={Uri.EscapeDataString(fileName)}";

        using var request = new HttpRequestMessage(HttpMethod.Post, uploadUrl);
        request.Headers.Add("Authorization", $"Bearer {token}");
        request.Headers.Add("Accept", AcceptHeader);
        request.Headers.Add("User-Agent", UserAgent);
        request.Content = new StreamContent(fileStream);
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");

        try {
            using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            var body = await ReadBodyAsync(response, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return new GitHubApiResponse { Success = true, StatusCode = (int)response.StatusCode, Body = body };
            return new GitHubApiResponse { Success = false, StatusCode = (int)response.StatusCode, Error = ExtractErrorMessage(body) ?? $"HTTP {(int)response.StatusCode}" };
        } catch (Exception ex) {
            _logger?.LogError(ex, "上传 Release asset 失败: {FileName}", fileName);
            return new GitHubApiResponse { Success = false, StatusCode = 0, Error = ex.Message };
        }
    }

    // === 私有辅助方法 ===

    /// <summary>
    /// 上传 Issue/PR 附件 — 二进制上传到 github.com/user-attachments/assets
    /// </summary>
    public async Task<GitHubApiResponse> UploadAttachmentAsync(
        long repositoryId,
        string fileName,
        Stream fileStream,
        CancellationToken ct = default) {
        var token = ResolveToken();
        var host = Environment.GetEnvironmentVariable("JCC_GITHUB_HOST") ?? "https://github.com";
        var uploadUrl = $"{host}/user-attachments/assets?name={Uri.EscapeDataString(fileName)}&content_type=application/octet-stream&repository_id={repositoryId}";

        using var request = new HttpRequestMessage(HttpMethod.Post, uploadUrl);
        request.Headers.Add("Authorization", $"Bearer {token}");
        request.Headers.Add("Accept", "application/vnd.github+json");
        request.Headers.Add("User-Agent", UserAgent);
        request.Content = new StreamContent(fileStream);
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");

        try {
            using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            var body = await ReadBodyAsync(response, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return new GitHubApiResponse { Success = true, StatusCode = (int)response.StatusCode, Body = body };
            return new GitHubApiResponse { Success = false, StatusCode = (int)response.StatusCode, Error = ExtractErrorMessage(body) ?? $"HTTP {(int)response.StatusCode}" };
        } catch (Exception ex) {
            _logger?.LogError(ex, "上传附件失败: {FileName}", fileName);
            return new GitHubApiResponse { Success = false, StatusCode = 0, Error = ex.Message };
        }
    }

    // === 私有辅助方法 ===

    /// <summary>
    /// 分片下载落盘文件 — 持有临时目录作用域,消费方 Dispose 时递归清理
    /// </summary>
    private sealed record ShardDownloadedFile(TempDirScope Scope, string FilePath);

    /// <summary>
    /// 日志分片并发度 — 单个日志文件切几片并发拉
    /// <para>注意: 只有配合 <see cref="LogShardMinChunkSize"/> 才有效。此前 MinChunkSize 固定 1MB,
    /// 而 CI job 日志常见只有几百 KB(实测 415KB),自动分片被抬回 1MB → 恒定 1 片,
    /// 于是"调大分片数"只是多付探测/合并开销却完全不并发(实测 8 片 18~25s 反而慢于 2 片 15s)。</para>
    /// <para>用 JCC_GH_LOG_SHARDS 覆盖。</para>
    /// </summary>
    private static int ResolveLogShardThreads() {
        var env = Environment.GetEnvironmentVariable("JCC_GH_LOG_SHARDS");
        if (int.TryParse(env, out var n) && n > 0) return n;
        return 8;
    }

    /// <summary>
    /// 自动分片下限 — 32KB。日志普遍只有几百 KB,1MB 下限会让并发失效;
    /// 下限过小则小日志被切成一堆几十毫秒的请求,固定开销反而占主导。
    /// </summary>
    private const long LogShardMinChunkSize = 32 * 1024;

    /// <summary>
    /// 尝试分片下载日志到临时文件 — 复用 IDownloader 探测→PLINQ 分片→合并,对 302 签名 blob 提速
    /// <para>失败返回 null,调用方回退单线程流式路径;临时目录异常路径幂等清理</para>
    /// <para>GitHub 日志端点 302 到 Azure blob(实测 Accept-Ranges: bytes),HttpClient 自动跟随,Authorization 跨域自动 strip</para>
    /// </summary>
    private async Task<ShardDownloadedFile?> TryShardDownloadLogFileAsync(IDownloader downloader, string apiPath, CancellationToken ct) {
        TempDirScope? scope = null;
        try {
            var token = ResolveToken();
            scope = TempDirScope.Create(_fs, "gh_log_");
            var filePath = _fs.CombinePath(scope.Path, "log");
            var fullUrl = new Uri(_httpClient.BaseAddress ?? new Uri(DefaultBaseUrl), apiPath).ToString();
            var headers = new Dictionary<string, string> {
                ["Authorization"] = $"Bearer {token}",
                ["Accept"] = AcceptHeader,
                ["User-Agent"] = UserAgent,
            };
            var options = new DownloadOptions {
                MaxThreads = ResolveLogShardThreads(),
                Resume = false,
                Headers = headers,
                MinChunkSize = LogShardMinChunkSize,
            };
            await using var session = downloader.StartDownload(fullUrl, filePath, options, null, ct);
            var result = await session.WaitForCompletionAsync(ct).ConfigureAwait(false);
            if (!result.Success) {
                _logger?.LogWarning("日志分片下载失败({Error}), 回退单线程流式: {Path}", result.ErrorMessage, apiPath);
                await scope.DisposeAsync().ConfigureAwait(false);
                return null;
            }
            return new ShardDownloadedFile(scope, filePath);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "日志分片下载异常, 回退单线程流式: {Path}", apiPath);
            if (scope is not null) await scope.DisposeAsync().ConfigureAwait(false);
            return null;
        }
    }

    /// <summary>
    /// 读取分片落盘的日志文件并逐行 yield — 消费完(含提前 break)自动清理临时目录
    /// </summary>
    private async IAsyncEnumerable<string> ReadShardedLogLinesAsync(
        ShardDownloadedFile shard, string scope,
        [EnumeratorCancellation] CancellationToken ct) {
        await using (shard.Scope) {
            await using var stream = _fs.CreateStream(shard.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            await foreach (var line in ReadLogStreamLinesAsync(stream, scope, ct).ConfigureAwait(false)) {
                yield return line;
            }
        }
    }

    /// <summary>
    /// 下载 Actions Run artifact — 复用 IDownloader 多线程分片+断点续传
    /// <para>注入 IDownloader 时走多线程分片;未注入时回退单线程流式(测试场景)</para>
    /// <para>GitHub artifact 端点 302 重定向到临时签名 URL,HttpClient 自动跟随,Authorization 头自动 strip</para>
    /// </summary>
    public async Task<GitHubApiResponse> DownloadArtifactAsync(
        string owner,
        string repo,
        long artifactId,
        string filePath,
        CancellationToken ct = default) {
        var token = ResolveToken();
        var downloadPath = $"repos/{owner}/{repo}/actions/artifacts/{artifactId}/zip";

        if (_downloader is not null) {
            var fullUrl = new Uri(_httpClient.BaseAddress ?? new Uri("https://api.github.com"), downloadPath).ToString();
            var headers = new Dictionary<string, string> {
                ["Authorization"] = $"Bearer {token}",
                ["Accept"] = AcceptHeader,
                ["User-Agent"] = UserAgent,
            };
            try {
                var options = new DownloadOptions { MaxThreads = 4, Resume = true, Headers = headers };
                await using var session = _downloader.StartDownload(fullUrl, filePath, options, null, ct);
                var result = await session.WaitForCompletionAsync(ct).ConfigureAwait(false);
                return new GitHubApiResponse {
                    Success = result.Success,
                    StatusCode = result.Success ? 200 : 0,
                    Error = result.ErrorMessage ?? string.Empty,
                };
            } catch (Exception ex) {
                _logger?.LogError(ex, "下载 artifact 失败: {ArtifactId}", artifactId);
                return new GitHubApiResponse { Success = false, StatusCode = 0, Error = ex.Message };
            }
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, downloadPath);
        request.Headers.Add("Authorization", $"Bearer {token}");
        request.Headers.Add("Accept", AcceptHeader);
        request.Headers.Add("User-Agent", UserAgent);

        try {
            using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new GitHubApiResponse { Success = false, StatusCode = (int)response.StatusCode, Error = $"HTTP {(int)response.StatusCode}" };
            using var fileStream = _fs.Open(filePath, FileMode.Create);
            await response.Content.CopyToAsync(fileStream, ct).ConfigureAwait(false);
            return new GitHubApiResponse { Success = true, StatusCode = (int)response.StatusCode };
        } catch (Exception ex) {
            _logger?.LogError(ex, "下载 artifact 失败: {ArtifactId}", artifactId);
            return new GitHubApiResponse { Success = false, StatusCode = 0, Error = ex.Message };
        }
    }

    private string ResolveToken() {
        var token = Environment.GetEnvironmentVariable(JccEnvVar.GithubToken.ToValue())
            ?? Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        if (string.IsNullOrWhiteSpace(token)) {
            // Fallback: 从 gh CLI 存储位置读取 token(不调 gh 进程)
            token = (_ghTokenResolver ?? TryGetGhConfigToken)();
        }
        if (string.IsNullOrWhiteSpace(token)) {
            throw ConfigurationException.Missing("JCC_GITHUB_TOKEN (或 GITHUB_TOKEN)");
        }
        return token;
    }

    /// <summary>
    /// 从 gh CLI 存储位置读取 token — Windows: Credential Manager, Linux/Mac: hosts.yml
    /// <para>不调 gh 进程,直接读取存储位置,卸载 gh CLI 后仍可用</para>
    /// </summary>
    private string? TryGetGhConfigToken() {
        if (OperatingSystem.IsWindows())
            return TryGetGhTokenFromCredentialManager();
        return TryGetGhTokenFromHostsYml();
    }

    /// <summary>
    /// 从 Windows Credential Manager 读取 gh CLI token — target: gh:github.com:
    /// <para>P/Invoke CredRead,AOT 兼容(原生调用非反射)</para>
    /// </summary>
    private static string? TryGetGhTokenFromCredentialManager() {
        try {
            return ReadCredential("gh:github.com:");
        } catch {
            return null;
        }
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredRead(string target, uint type, int reserved, out IntPtr credential);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr cred);

    /// <summary>
    /// 读取 Windows Credential Manager 中的 generic credential — 返回 UTF-8 解码的 blob
    /// </summary>
    private static string? ReadCredential(string target) {
        if (!CredRead(target, 1, 0, out var credPtr)) return null;
        try {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(credPtr);
            if (cred.CredentialBlobSize == 0) return null;
            var blobBytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, blobBytes, 0, (int)cred.CredentialBlobSize);
            return Encoding.UTF8.GetString(blobBytes);
        } finally {
            CredFree(credPtr);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }

    /// <summary>
    /// 从 gh CLI hosts.yml 读取 oauth_token — Linux/Mac: ~/.config/gh/hosts.yml
    /// </summary>
    private string? TryGetGhTokenFromHostsYml() {
        try {
            var configDir = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") ?? _fs.CombinePath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            var hostsPath = _fs.CombinePath(configDir, "gh", "hosts.yml");
            if (!_fs.FileExists(hostsPath)) return null;
            foreach (var line in _fs.ReadAllLines(hostsPath)) {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("oauth_token:", StringComparison.OrdinalIgnoreCase))
                    return trimmed[12..].Trim();
            }
            return null;
        } catch {
            return null;
        }
    }

    private static string EnsureTrailingSlash(string url) => url.EndsWith('/') ? url : url + "/";

    private static string NormalizePath(string path) => path.StartsWith('/') ? path[1..] : path;

    private static HttpRequestMessage BuildRequest(
        HttpMethod method,
        string pathOrUrl,
        string? body,
        IReadOnlyDictionary<string, string>? query,
        string token,
        bool applyQuery) {
        var isAbsolute = pathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        var uri = isAbsolute ? new Uri(pathOrUrl) : BuildUri(pathOrUrl, applyQuery ? query : null);

        var request = new HttpRequestMessage(method, uri);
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

    private static bool IsRateLimited(HttpResponseMessage response) {
        if (response.StatusCode != System.Net.HttpStatusCode.Forbidden) return false;
        var remaining = response.Headers.FirstOrDefault(h => string.Equals(h.Key, "X-RateLimit-Remaining", StringComparison.OrdinalIgnoreCase)).Value?.FirstOrDefault();
        return remaining == "0";
    }

    private static TimeSpan? ParseRetryAfter(HttpResponseMessage response) {
        var retryAfter = response.Headers.FirstOrDefault(h => string.Equals(h.Key, "Retry-After", StringComparison.OrdinalIgnoreCase)).Value?.FirstOrDefault();
        if (retryAfter is null || !int.TryParse(retryAfter, out var seconds)) return null;
        return TimeSpan.FromSeconds(seconds);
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
        } catch (Exception) { return mergedArray; }
        sb.Append('}');
        return sb.ToString();
    }
}