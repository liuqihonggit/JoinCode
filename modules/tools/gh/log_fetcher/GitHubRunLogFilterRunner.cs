/// <summary>
/// GitHub Run 日志过滤运行器 — DI 注入 _apiClient/_cache,负责失败测试过滤+流式过滤+失败 job 日志获取
/// <para>日志缓存: 复用 IKvStore(LSM-Tree PithosKvStore),首次下载→后续命中缓存,避免重复下载</para>
/// </summary>
internal sealed partial class GitHubRunLogFilterRunner {
    private readonly IGitHubApiClient _apiClient;
    private readonly RunLogCacheStore _cache;
    private readonly bool _compactLinePrefix;
    private readonly ILogger? _logger;

    /// <summary>缓存 TTL — 7 天后自动过期,由 KvStoreTtlCleanupService 定期清理</summary>
    internal static readonly TimeSpan CacheTtl = GhCacheService.LogTtl;

    /// <summary>
    /// 并行下载并发上限 — 来自 gh 流水线策略（默认压满 max(32, CPU*8)，不提供用户并行度旋钮）
    /// <para>IO 密集型下载: 线程大部分时间等网络,并发应远高于 CPU 核数(典型 8 核 = 32+ 并发)。</para>
    /// </summary>
    internal static int GetMaxConcurrency() => GhLogPipelinePolicy.Default.ResolveEffectiveMaxConcurrency();

    /// <summary>
    /// 构造日志过滤运行器,注入 GitHub API 客户端(非 null)+可选 gh 缓存服务
    /// </summary>
    /// <param name="apiClient">GitHub API 客户端(非 null)。</param>
    /// <param name="compactLinePrefix">行号前缀格式: true=紧凑 tab(行号\t内容), false=箭头(行号→内容)。对齐 FileOperationConfig.CompactLinePrefix</param>
    /// <param name="cacheService">可选 gh 缓存服务,用于日志缓存避免重复下载。</param>
    /// <param name="logger">可选日志记录器,缓存异常时记录</param>
    public GitHubRunLogFilterRunner(IGitHubApiClient apiClient, bool compactLinePrefix, IGhCacheService? cacheService = null, ILogger? logger = null) {
        _apiClient = apiClient;
        _cache = new RunLogCacheStore(cacheService, logger);
        _compactLinePrefix = compactLinePrefix;
        _logger = logger;
        _runLogFetcher = CreateLogFetcher();
    }

    /// <summary>Run 日志下载策略 — 默认并行逐 job(最快)；fetcher 策略链顺序由 gh 流水线策略 YAML 声明</summary>
    private readonly IRunLogFetcher _runLogFetcher;

    /// <summary>按策略链首选创建日志下载器 — parallel_jobs(默认并行) / zip(整 run zip 备选)</summary>
    private IRunLogFetcher CreateLogFetcher() {
        var chain = GhLogPipelinePolicy.Default.RunLogFetcherChain;
        return chain.Count > 0 && string.Equals(chain[0], "zip", StringComparison.OrdinalIgnoreCase)
            ? new ZipRunLogFetcher(this)
            : new ParallelJobLogFetcher(this);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool LineMatchesAnyMarker(ReadOnlySpan<char> lineSpan, FrozenSet<string> markers) {
        foreach (var marker in markers) {
            if (lineSpan.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 统一日志流入口 — 根据 jobId/failedOnly 自动选择日志源,先入库 LSM 缓存再 yield
    /// <para>日志源: failedOnly=true → 失败 job 日志; jobId 有值 → 单/多 job 日志; 否则 → 整个 run 日志</para>
    /// <para>架构统一: 所有日志消费方(StreamAndFilter/FilterByRegex/FilterFailed)都通过此入口获取日志流</para>
    /// </summary>
    public IAsyncEnumerable<string> GetLogStreamAsync(
        string owner, string repo, string runId, string? jobId, bool failedOnly, bool wantRefresh, CancellationToken ct,
        int maxConcurrency = 0) {
        if (maxConcurrency <= 0) maxConcurrency = GetMaxConcurrency();
        if (failedOnly)
            return GetFailedJobLogsAsync(owner, repo, runId, wantRefresh, ct, maxConcurrency);
        if (!string.IsNullOrWhiteSpace(jobId)) {
            var jobIds = GitHubRunLogFilter.ParseJobIds(jobId);
            return DownloadJobsParallelAsync(owner, repo, runId, jobIds, wantRefresh, ct, maxConcurrency);
        }
        return _runLogFetcher.FetchAsync(owner, repo, runId, wantRefresh, ct, maxConcurrency);
    }

    /// <summary>
    /// 获取指定 Run 中所有失败 job 的日志 — 逐行 yield(合并多个 job 日志)
    /// <para>用于 expand=failed 模式,只拉 conclusion=failure 的 job 日志</para>
    /// <para>jobs list 缓存: key=gh:jobs:{runId},缓存失败 job ID 列表(已完成 run 的 job 列表不可变)</para>
    /// <para>wantRefresh=true 时跳过缓存读(仍写缓存),用于 rerun 后避免脏数据</para>
    /// </summary>
    public async IAsyncEnumerable<string> GetFailedJobLogsAsync(
        string owner, string repo, string runId, bool wantRefresh,
        [EnumeratorCancellation] CancellationToken ct, int maxConcurrency = 0) {
        if (maxConcurrency <= 0) maxConcurrency = GetMaxConcurrency();
        var failedJobIds = await GetOrFetchFailedJobIdsAsync(owner, repo, runId, wantRefresh, ct).ConfigureAwait(false);
        if (failedJobIds.Count == 0) yield break;

        await foreach (var line in DownloadJobsParallelAsync(owner, repo, runId, failedJobIds, wantRefresh, ct, maxConcurrency).ConfigureAwait(false)) {
            yield return line;
        }
    }

    /// <summary>
    /// 获取失败 job ID 列表 — 委托给 GetOrFetchJobsAsync 共享缓存(key=gh:jobs:full:{runId}),单次 API 调用
    /// <para>已完成 run 的 job 列表不可变,可安全缓存;wantRefresh=true 跳过缓存读(仍写缓存)</para>
    /// </summary>
    private async Task<List<long>> GetOrFetchFailedJobIdsAsync(string owner, string repo, string runId, bool wantRefresh, CancellationToken ct) {
        var jobs = await GetOrFetchJobsAsync(owner, repo, runId, wantRefresh, ct).ConfigureAwait(false);
        var failedJobIds = new List<long>(jobs.Count);
        foreach (var job in jobs) {
            if (job.Id.Value == 0) continue;
            var severity = CiJobSeverityExtensions.FromConclusion(job.Conclusion, job.Status);
            if (severity.IsAnomaly())
                failedJobIds.Add(job.Id.Value);
        }
        return failedJobIds;
    }

    /// <summary>
    /// 获取完整 job 列表 — 优先命中 LSM 缓存(key=gh:jobs:full:{runId}),未命中则调 API 并缓存
    /// <para>已完成 run 的 job 列表不可变,缓存 7 天;wantRefresh=true 跳过缓存读(仍写缓存)</para>
    /// <para>消除 BuildFailedJobsSummaryAsync/ExtractAllFailuresAsync/EnhanceDefaultViewWithJobsAsync 重复 API 调用</para>
    /// </summary>
    public async Task<List<RunJobItemResponse>> GetOrFetchJobsAsync(string owner, string repo, string runId, bool wantRefresh, CancellationToken ct) {
        var (jobs, _) = await TryGetOrFetchJobsAsync(owner, repo, runId, wantRefresh, ct).ConfigureAwait(false);
        return jobs;
    }

    /// <summary>
    /// 获取完整 job 列表并透传 API 错误 — 真实 run id 跳过 resolve 预检后,
    /// 不存在/无权限由本端点 404 发现并上抛(避免把 404 吞成"无失败 job")。
    /// </summary>
    public async Task<(List<RunJobItemResponse> Jobs, string? Error)> TryGetOrFetchJobsAsync(
        string owner, string repo, string runId, bool wantRefresh, CancellationToken ct) {
        var cacheKeyStr = $"gh:jobs:full:{runId}";
        var cacheKey = Encoding.UTF8.GetBytes(cacheKeyStr);
        var timer = GhTimingTracker.CurrentTimer.Value;
        _logger?.LogInformation("[KvDebug] GetOrFetchJobsAsync start: key={Key} cacheNull={KvNull} wantRefresh={Refresh}", cacheKeyStr, _cache.IsAvailable is false, wantRefresh);

        if (!wantRefresh && _cache.IsAvailable) {
            if (await _cache.TryGetJobsAsync(runId, cacheKeyStr, timer, ct).ConfigureAwait(false) is { } cachedJobs
                && IsJobListTerminal(cachedJobs)) {
                return (cachedJobs, null);
            }
            // 非终态快照是进行中 run 的瞬时视图（后续还会出现新失败 job），丢弃后重拉；
            // 旧版本曾把它写入 7 天缓存，此判定同时自愈存量脏条目。
        }
        _logger?.LogInformation("[KvDebug] cache MISS: key={Key}", cacheKeyStr);
        timer?.RecordMiss();

        var tNet = Stopwatch.GetTimestamp();
        var jobsResult = await _apiClient.SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/actions/runs/{runId}/jobs", paginate: true, ct: ct).ConfigureAwait(false);
        timer?.AddNetwork(Stopwatch.GetTimestamp() - tNet);
        if (!jobsResult.Success) return ([], FormatJobsFetchError(runId, jobsResult));

        try {
            var jobsResp = JsonSerializer.Deserialize(jobsResult.Body, GitHubApiJsonContext.Safe.RunJobListResponse);
            if (jobsResp?.Jobs is null) return ([], null);
            var jobs = jobsResp.Jobs;
            // 只有全部 job 已终态的 run 才满足「列表不可变」前提；进行中 run 落缓存会固化陈旧失败集合。
            if (_cache.IsAvailable && IsJobListTerminal(jobs)) {
                var json = JsonSerializer.Serialize(jobsResp, GitHubApiJsonContext.Safe.RunJobListResponse);
                var jsonBytes = Encoding.UTF8.GetBytes(json);
                var tWrite = Stopwatch.GetTimestamp();
                await _cache.WriteJobsAsync(runId, jsonBytes, ct).ConfigureAwait(false);
                timer?.AddLsmWrite(Stopwatch.GetTimestamp() - tWrite);
            }
            return (jobs, null);
        } catch (JsonException ex) {
            _logger?.LogWarning(ex, "解析 jobs 列表 JSON 失败");
            return ([], null);
        }
    }

    /// <summary>job 列表是否全部进入终态 — 7 天缓存的前提（进行中 run 的 job 列表还会变化）。</summary>
    private static bool IsJobListTerminal(List<RunJobItemResponse> jobs)
        => jobs.Count > 0 && jobs.All(j => string.Equals(j.Status, "completed", StringComparison.OrdinalIgnoreCase));

    /// <summary>jobs 端点失败文案 — 404 给出缺失原因与排查提示，其余透传原始错误</summary>
    private static string FormatJobsFetchError(string runId, GitHubApiResponse response) {
        if (response.StatusCode == 404)
            return $"Run '{runId}' 不存在或无权访问(GitHub 返回 404)。可能原因: ① run id 错误 ② run 属于其他仓库 ③ 仓库不存在或无权限。提示: 用 gh run list 查看 ID 列(11位数字)";
        return response.Error ?? $"HTTP {response.StatusCode}";
    }

    /// <summary>
    /// 获取超时取消 job ID 集合 — 区分"超过 timeout-minutes 被强制取消"与"手动取消"
    /// <para>背景: GitHub API 中超时 job 的 conclusion=cancelled,与手动取消完全相同;
    /// 唯一判据是 check-run annotations 带 "exceeded the maximum execution time"(2026-10-20 真实数据验证)。
    /// 探测失败(API 错误/无 check_run_url)按非超时处理,不误判。</para>
    /// <para>缓存 key=gh:jobs:timeout:{runId}(已完成 run 的超时判定不可变,同 jobs 列表缓存策略);
    /// wantRefresh=true 跳过缓存读(仍写缓存)。无 cancelled job 时直接返回空集,不发任何 API。</para>
    /// <para>并行探测: 工作者池限流,对齐 expand=failed 的并行下载模式。</para>
    /// </summary>
    /// <param name="owner">仓库 owner</param>
    /// <param name="repo">仓库名</param>
    /// <param name="runId">run ID</param>
    /// <param name="jobs">已获取的 job 列表(来自 GetOrFetchJobsAsync,复用避免重复 API)</param>
    /// <param name="wantRefresh">true 跳过缓存读(仍写缓存)</param>
    /// <param name="ct">取消令牌</param>
    public async Task<HashSet<long>> GetOrFetchTimeoutJobIdsAsync(
        string owner, string repo, string runId, List<RunJobItemResponse> jobs, bool wantRefresh, CancellationToken ct) {
        var cancelledJobs = jobs
            .Where(j => j.Id.Value != 0 && string.Equals(j.Conclusion, "cancelled", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (cancelledJobs.Count == 0) return [];

        var jobsTerminal = IsJobListTerminal(jobs);
        if (!wantRefresh && jobsTerminal && _cache.IsAvailable
            && await _cache.TryGetTimeoutJobIdsAsync(runId, ct).ConfigureAwait(false) is { } cachedIds)
            return cachedIds;

        // 并行探测各 cancelled job 的 check-run annotations — 工作者池限流
        var concurrency = Math.Min(cancelledJobs.Count, GetMaxConcurrency());
        var probeResults = new (long JobId, bool IsTimeout)[cancelledJobs.Count];
        var nextProbeIndex = -1;

        async Task ProbeWorkerAsync() {
            while (true) {
                var index = Interlocked.Increment(ref nextProbeIndex);
                if (index >= cancelledJobs.Count) return;
                var job = cancelledJobs[index];
                if (!TryExtractCheckRunId(job.CheckRunUrl, out var checkRunId)) {
                    probeResults[index] = (job.Id.Value, false);
                    continue;
                }
                var isTimeout = await IsTimeoutCancelledAsync(owner, repo, checkRunId, ct).ConfigureAwait(false);
                probeResults[index] = (job.Id.Value, isTimeout);
            }
        }

        var probeWorkerCount = Math.Max(1, concurrency);
        await Task.WhenAll(Enumerable.Range(0, probeWorkerCount).Select(_ => ProbeWorkerAsync())).ConfigureAwait(false);
        var timeoutIds = probeResults.Where(r => r.IsTimeout).Select(r => r.JobId).ToHashSet();

        if (jobsTerminal)
            await _cache.WriteTimeoutJobIdsAsync(runId, timeoutIds, ct).ConfigureAwait(false);
        return timeoutIds;
    }

    /// <summary>探测单个 check-run 的 annotations 是否带超时判据 — API 失败/解析失败按非超时处理(保守,不误判)</summary>
    private async Task<bool> IsTimeoutCancelledAsync(string owner, string repo, long checkRunId, CancellationToken ct) {
        var result = await _apiClient.SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/check-runs/{checkRunId}/annotations",
            query: new Dictionary<string, string> { ["per_page"] = "100" }, ct: ct).ConfigureAwait(false);
        if (!result.Success) return false;
        try {
            var annotations = JsonSerializer.Deserialize(result.Body, GitHubApiJsonContext.Safe.ListCheckRunAnnotationResponse);
            return annotations is not null
                && annotations.Any(a => a.Message.Contains(CiLogAnalyzer.JobTimeoutAnnotationMarker, StringComparison.OrdinalIgnoreCase));
        } catch (JsonException ex) {
            _logger?.LogWarning(ex, "解析 check-run annotations 失败 checkRunId={CheckRunId}", checkRunId);
            return false;
        }
    }

    /// <summary>从 check_run_url 尾段提取 check-run ID — span 切片,long 解析失败返回 false</summary>
    private static bool TryExtractCheckRunId(string? checkRunUrl, out long checkRunId) {
        checkRunId = 0;
        if (string.IsNullOrEmpty(checkRunUrl)) return false;
        var span = checkRunUrl.AsSpan().TrimEnd('/');
        var slash = span.LastIndexOf('/');
        return slash >= 0 && long.TryParse(span[(slash + 1)..], out checkRunId) && checkRunId > 0;
    }
}
