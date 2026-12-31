namespace Infrastructure.Network.Downloader.Coordinator;

/// <summary>
/// 下载会话实现 — 协调状态机+探测+规划+PLINQ并发+合并,实现 IDownloadSession
/// <para>状态流转:Start→Downloading,Pause→Paused,Resume→Downloading,Cancel→Cancelled</para>
/// <para>PLINQ 并发:chunks.AsParallel().WithDegreeOfParallelism(maxThreads),符合项目规范(禁 Parallel.For)</para>
/// <para>断点续传:Pause 持久化 .meta.json,Resume 读取并跳过已完成分片</para>
/// </summary>
internal sealed class DownloadSession : IDownloadSession {
    private readonly DownloadStateMachine _stateMachine = new();
    private readonly HttpClient _httpClient;
    private readonly IFileSystem _fs;
    private readonly string _url;
    private readonly string _filePath;
    private readonly DownloadOptions _options;
    private readonly IProgress<DownloadProgress>? _progress;
    private readonly MetadataStore _metadataStore;
    private readonly RangeSupportProbe _probe;
    private readonly ChunkDownloader _chunkDownloader;
    private readonly TimeProvider _clock;

    private CancellationTokenSource? _cts;
    private Task<DownloadResult>? _downloadTask;
    private List<DownloadChunk> _chunks = [];
    private long _totalLength;
    private int _effectiveThreads = 1;
    private RangeSupportResult? _probeResult;
    private readonly DateTimeOffset _startTime;

    /// <summary>当前状态(线程安全读取)</summary>
    public DownloadState State => _stateMachine.State;

    /// <summary>构造下载会话,注入 HTTP 客户端、文件系统、URL、目标路径及下载选项</summary>
    internal DownloadSession(
        HttpClient httpClient,
        IFileSystem fs,
        string url,
        string filePath,
        DownloadOptions? options = null,
        IProgress<DownloadProgress>? progress = null,
        TimeProvider? clock = null) {
        _httpClient = httpClient;
        _fs = fs;
        _url = url;
        _filePath = filePath;
        _options = options ?? new DownloadOptions();
        _options.Validate();
        _progress = progress;
        _clock = clock ?? TimeProvider.System;
        _metadataStore = new MetadataStore(fs);
        _probe = new RangeSupportProbe(httpClient);
        _chunkDownloader = new ChunkDownloader(httpClient, fs);
        _startTime = _clock.GetUtcNow();
    }

    /// <summary>启动下载(由 RangeDownloader.StartDownload 调用)</summary>
    internal Task<DownloadResult> StartAsync(CancellationToken externalCt = default) {
        var startResult = _stateMachine.TryStart();
        if (!startResult.Success)
            return Task.FromResult(FailureResult(startResult.Error));

        _cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        _downloadTask = Task.Run(RunDownloadAsync, externalCt);
        return _downloadTask;
    }

    /// <inheritdoc />
    public async Task PauseAsync(CancellationToken ct = default) {
        var pauseResult = _stateMachine.TryPause();
        if (!pauseResult.Success)
            throw new InvalidOperationException(pauseResult.Error);

        _cts?.Cancel();
        if (_downloadTask is not null) {
            try { await _downloadTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }

        if (_chunks.Count > 0)
            await _metadataStore.Save(FilePath.From(_filePath), BuildMetadata()).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task ResumeAsync(CancellationToken ct = default) {
        var resumeResult = _stateMachine.TryResume();
        if (!resumeResult.Success)
            throw new InvalidOperationException(resumeResult.Error);

        _cts = new CancellationTokenSource();
        _downloadTask = Task.Run(RunDownloadAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task CancelAsync(CancellationToken ct = default) {
        var cancelResult = _stateMachine.TryCancel();
        if (!cancelResult.Success)
            throw new InvalidOperationException(cancelResult.Error);

        _cts?.Cancel();
        CleanupTempFiles();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<DownloadResult> WaitForCompletionAsync(CancellationToken ct = default) {
        if (_downloadTask is null)
            return FailureResult("下载未启动");

        try {
            return await _downloadTask.WaitAsync(ct).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            return new DownloadResult(false, _filePath, _totalLength, GetDownloadedBytes(),
                _clock.GetUtcNow() - _startTime, _stateMachine.State, "已取消");
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() {
        _cts?.Cancel();
        if (_downloadTask is not null) {
            try { await _downloadTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
        _cts?.Dispose();
        _cts = null;
        _stateMachine.Dispose();
    }

    // === 核心下载逻辑 ===

    private async Task<DownloadResult> RunDownloadAsync() {
        var ct = _cts?.Token ?? CancellationToken.None;
        try {
            var effectiveHeaders = _options.Headers.Count > 0 ? _options.Headers : null;
            if (_options.AdaptiveDirect && !_options.Resume)
                return await DownloadAdaptiveDirectAsync(effectiveHeaders, ct).ConfigureAwait(false);

            var probeResult = await _probe.ProbeAsync(_url, effectiveHeaders, ct).ConfigureAwait(false);
            _probeResult = probeResult;
            _totalLength = probeResult.ContentLength ?? 0;

            if (!probeResult.SupportsRange || probeResult.ContentLength is null or 0)
                return await DownloadWithoutRangeAsync(effectiveHeaders, ct).ConfigureAwait(false);

            return await CompleteWithChunksAsync(probeResult, effectiveHeaders, ct).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            if (_stateMachine.State == DownloadState.Paused)
                return new DownloadResult(false, _filePath, _totalLength, GetDownloadedBytes(),
                    _clock.GetUtcNow() - _startTime, DownloadState.Paused, "已暂停");
            return FailureResult("已取消");
        } catch (Exception ex) {
            _stateMachine.TryFail();
            return FailureResult(ex.Message);
        }
    }

    /// <summary>
    /// 自适应直取 — 一次 GET(跟随 302)同时完成"探测 + 取数": 小文件直接流式落盘,
    /// 大文件且支持 Range 时关闭本次响应体并改用并行分片直连最终地址。
    /// <para>相比 HEAD 探测再分片: 小文件少 1 轮 RTT(省掉 HEAD),大文件分片不再每片重复 302。</para>
    /// </summary>
    private async Task<DownloadResult> DownloadAdaptiveDirectAsync(
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct) {
        using var request = new HttpRequestMessage(HttpMethod.Get, _url);
        ApplyHeaders(request, headers);
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) {
            _stateMachine.TryFail();
            return FailureResult($"[DOWN010] HTTP {(int)response.StatusCode}");
        }

        var length = response.Content.Headers.ContentLength;
        if (length is > 0) _totalLength = length.Value;
        var supportsRange = response.Headers.AcceptRanges.Contains("bytes", StringComparer.OrdinalIgnoreCase);
        var shouldShard = supportsRange && _options.MaxThreads != 1
            && length is { } total && total >= _options.AdaptiveShardThreshold.Value;
        if (!shouldShard)
            return await StreamResponseToFileAsync(response, ct).ConfigureAwait(false);

        var probe = new RangeSupportResult(true, length, response.Headers.ETag?.Tag,
            response.Content.Headers.LastModified, response.RequestMessage?.RequestUri);
        response.Dispose();
        return await CompleteWithChunksAsync(probe, headers, ct).ConfigureAwait(false);
    }

    /// <summary>探测成功(HEAD 或自适应直取)后统一收口 — 规划分片、工作池并行下载、合并落盘</summary>
    private async Task<DownloadResult> CompleteWithChunksAsync(
        RangeSupportResult probe, IReadOnlyDictionary<string, string>? headers, CancellationToken ct) {
        _probeResult = probe;
        _totalLength = probe.ContentLength ?? 0;
        if (!await LoadOrPlanChunks(probe).ConfigureAwait(false))
            return FailureResult("[DOWN009] 无法确定文件长度或分片规划失败");

        var pendingChunks = _chunks.Where(c => !c.Completed).ToList();
        if (pendingChunks.Count == 0)
            return await MergeAndCompleteAsync(ct).ConfigureAwait(false);

        var results = await DownloadChunksParallelAsync(pendingChunks, headers, probe.FinalUri, ct).ConfigureAwait(false);
        var failed = results.FirstOrDefault(r => !r.Success);
        if (failed is not null) {
            _stateMachine.TryFail();
            return FailureResult(failed.ErrorMessage);
        }

        return await MergeAndCompleteAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 单线程整体下载回退 — 服务器不支持 Range 或未知 ContentLength 时使用
    /// <para>仍复用 IDownloader 会话管理(状态机/进度/取消),统一 API</para>
    /// </summary>
    private async Task<DownloadResult> DownloadWithoutRangeAsync(
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct) {
        using var request = new HttpRequestMessage(HttpMethod.Get, _url);
        ApplyHeaders(request, headers);
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) {
            _stateMachine.TryFail();
            return FailureResult($"[DOWN010] HTTP {response.StatusCode}");
        }
        return await StreamResponseToFileAsync(response, ct).ConfigureAwait(false);
    }

    /// <summary>把已打开的成功响应体流式写入目标文件(64KB 缓冲)并完成状态迁移</summary>
    private async Task<DownloadResult> StreamResponseToFileAsync(HttpResponseMessage response, CancellationToken ct) {
        if (response.Content.Headers.ContentLength is { } len) _totalLength = len;
        await using var responseStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var fileStream = _fs.CreateStream(_filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);

        var buffer = new byte[64 * 1024];
        long totalRead = 0;
        int read;
        while ((read = await responseStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0) {
            await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            totalRead += read;
            _progress?.Report(new DownloadProgress(_totalLength, totalRead, 0, 0, DownloadState.Downloading, false));
        }
        return CompleteSingleStream(totalRead);
    }

    private DownloadResult CompleteSingleStream(long totalRead) {
        var mergeResult = _stateMachine.TryEnterMerging();
        if (!mergeResult.Success)
            return FailureResult(mergeResult.Error);

        var completeResult = _stateMachine.TryComplete();
        if (!completeResult.Success)
            return FailureResult(completeResult.Error);

        var elapsed = _clock.GetUtcNow() - _startTime;
        return new DownloadResult(true, _filePath, _totalLength, totalRead, elapsed, DownloadState.Completed, null);
    }

    private static void ApplyHeaders(HttpRequestMessage request, IReadOnlyDictionary<string, string>? headers) {
        if (headers is null) return;
        foreach (var (key, value) in headers)
            request.Headers.TryAddWithoutValidation(key, value);
    }

    /// <summary>
    /// AIO 并发下载分片 — 工作池按 MaxThreads 领取分片,0 线程阻塞
    /// <para>替代 PLINQ + .GetAwaiter().GetResult()(BIO),用真异步并发避免线程池浪费</para>
    /// <para>工作池并发度=MaxThreads,无信号量</para>
    /// </summary>
    private async Task<ChunkDownloadResult[]> DownloadChunksParallelAsync(
        List<DownloadChunk> chunks, IReadOnlyDictionary<string, string>? headers, Uri? finalUri, CancellationToken ct) {
        var (chunkUrl, chunkHeaders) = ResolveChunkTarget(headers, finalUri);
        var results = new ChunkDownloadResult[chunks.Count];
        var nextIndex = -1;

        async Task WorkerAsync() {
            while (true) {
                var index = Interlocked.Increment(ref nextIndex);
                if (index >= chunks.Count) return;
                var chunk = chunks[index];
                results[index] = await _chunkDownloader
                    .DownloadAsync(chunkUrl, chunk, GetPartPath(chunk.Index), chunkHeaders, ct)
                    .ConfigureAwait(false);
            }
        }

        var workerCount = Math.Min(Math.Max(1, _effectiveThreads), chunks.Count);
        await Task.WhenAll(Enumerable.Range(0, workerCount).Select(_ => WorkerAsync())).ConfigureAwait(false);
        return results;
    }

    /// <summary>
    /// 分片目标地址 — 有重定向最终地址时直连它(省去每片一次 302);
    /// 跨源时剥离 Authorization/Cookie 等敏感头(对齐 HttpClient 跟随重定向时自动 strip 的行为,避免令牌泄露给第三方存储)
    /// </summary>
    private (string Url, IReadOnlyDictionary<string, string>? Headers) ResolveChunkTarget(
        IReadOnlyDictionary<string, string>? headers, Uri? finalUri) {
        if (finalUri is null || !Uri.TryCreate(_url, UriKind.Absolute, out var origin))
            return (finalUri?.ToString() ?? _url, headers);
        var sameOrigin = Uri.Compare(origin, finalUri, UriComponents.SchemeAndServer, UriFormat.Unescaped,
            StringComparison.OrdinalIgnoreCase) == 0;
        return sameOrigin ? (finalUri.ToString(), headers) : (finalUri.ToString(), StripSensitiveHeaders(headers));
    }

    private static IReadOnlyDictionary<string, string>? StripSensitiveHeaders(IReadOnlyDictionary<string, string>? headers) {
        if (headers is null || headers.Count == 0) return headers;
        var filtered = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in headers) {
            if (key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
                || key.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
                || key.Equals("Cookie", StringComparison.OrdinalIgnoreCase)) continue;
            filtered[key] = value;
        }
        return filtered.Count == 0 ? null : filtered;
    }

    private async Task<bool> LoadOrPlanChunks(RangeSupportResult probe) {
        // MaxThreads=0(默认)=自动:拿到 ContentLength 后按文件大小与 CPU 数自适应切片。
        // 协议不支持 Range 时根本走不到这里 —— RunDownloadAsync 已提前降级为单流。
        var threads = _options.MaxThreads > 0
            ? _options.MaxThreads
            : ChunkPlanner.ResolveThreads(probe.ContentLength ?? 0);
        _effectiveThreads = Math.Max(1, threads);

        if (_options.Resume) {
            var existing = await _metadataStore.TryLoad(FilePath.From(_filePath)).ConfigureAwait(false);
            if (existing is not null && MetadataStore.Matches(existing, _url, probe.ETag, probe.LastModified)) {
                _chunks = existing.Chunks;
                return true;
            }
        }

        if (probe.ContentLength is null or 0)
            return false;

        var length = probe.ContentLength.Value;
        _chunks = [.. ChunkPlanner.Plan(length, _effectiveThreads, _options.ChunkSize?.Value, _options.MinChunkSize.Value)];
        return true;
    }

    private async Task<DownloadResult> MergeAndCompleteAsync(CancellationToken ct) {
        var mergeResult = _stateMachine.TryEnterMerging();
        if (!mergeResult.Success)
            return FailureResult(mergeResult.Error);

        var partPaths = _chunks
            .OrderBy(c => c.Index)
            .Select(c => GetPartPath(c.Index))
            .Where(p => _fs.FileExists(p))
            .ToArray();

        await using var destStream = _fs.CreateStream(_filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);

        foreach (var partPath in partPaths) {
            await using var partStream = _fs.OpenRead(partPath);
            await partStream.CopyToAsync(destStream, ct).ConfigureAwait(false);
        }

        CleanupTempFiles();

        var completeResult = _stateMachine.TryComplete();
        if (!completeResult.Success)
            return FailureResult(completeResult.Error);

        var elapsed = _clock.GetUtcNow() - _startTime;
        return new DownloadResult(true, _filePath, _totalLength, _totalLength, elapsed, DownloadState.Completed, null);
    }

    // === 辅助 ===

    private string GetPartPath(int index) => $"{_filePath}.part{index}";

    private long GetDownloadedBytes() => _chunks.Sum(c => c.Downloaded);

    private DownloadMetadata BuildMetadata() =>
        new() {
            Url = _url,
            TotalLength = _totalLength,
            ETag = _probeResult?.ETag,
            LastModified = _probeResult?.LastModified,
            Chunks = _chunks
        };

    private void CleanupTempFiles() {
        _metadataStore.Delete(FilePath.From(_filePath));
        if (_chunks.Count == 0) return;
        foreach (var chunk in _chunks) {
            var partPath = GetPartPath(chunk.Index);
            if (_fs.FileExists(partPath)) _fs.DeleteFile(partPath);
        }
    }

    private DownloadResult FailureResult(string? error) =>
        new(false, _filePath, _totalLength, GetDownloadedBytes(),
            _clock.GetUtcNow() - _startTime, _stateMachine.State, error);
}