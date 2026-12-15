namespace IO.ProcessService;

public sealed partial class GitHubApiClient {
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
        var env = Environment.GetEnvironmentVariable(JccEnvVar.GhLogShards.ToValue());
        if (int.TryParse(env, out var n) && n > 0) return n;
        return 8;
    }

    /// <summary>
    /// 自动分片下限 — 32KB。日志普遍只有几百 KB,1MB 下限会让并发失效;
    /// 下限过小则小日志被切成一堆几十毫秒的请求,固定开销反而占主导。
    /// </summary>
    private static readonly long LogShardMinChunkSize = FeatureFlagCatalog.GetLong("GitHubApiClient.LogShardMinChunkSize"); // yaml默认 32768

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
}
