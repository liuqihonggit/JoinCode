namespace McpToolDispatch;

/// <summary>
/// job 日志缓存条目 — 只读记录类型封装 job-id + run-id + 淘汰时间,避免裸字符串拼接导致定位不清晰
/// <para>cache key: gh:log:{jobId}(纯 jobId 不拼接 runId)</para>
/// <para>value: [runId(8字节反查字段)][expiryTicks(8字节淘汰时间)][日志内容(UTF-8)]</para>
/// </summary>
internal readonly record struct JobLogCacheKey(long JobId, long RunId) {
    /// <summary>构造 LSM 缓存 key 字节(gh:log:{jobId}) — 静态,反查时无需 RunId</summary>
    public static byte[] BuildCacheKey(long jobId) => Encoding.UTF8.GetBytes($"gh:log:{jobId}");

    /// <summary>构造 LSM 缓存 key 字节(gh:log:{jobId}) — 实例,写入时用</summary>
    public byte[] ToCacheKeyBytes() => BuildCacheKey(JobId);

    /// <summary>构造 LSM 缓存 value 字节([runId(8)][expiryTicks(8)][日志内容])</summary>
    public byte[] ToValueBytes(ReadOnlySpan<byte> logContent, DateTime expiry) {
        var bytes = new byte[16 + logContent.Length];
        BitConverter.TryWriteBytes(bytes.AsSpan(0, 8), RunId);
        BitConverter.TryWriteBytes(bytes.AsSpan(8, 8), expiry.ToUniversalTime().Ticks);
        logContent.CopyTo(bytes.AsSpan(16));
        return bytes;
    }

    /// <summary>从缓存 value 反查 runId(value 头 8 字节)</summary>
    public static long? TryExtractRunId(byte[]? cached) {
        if (cached is null || cached.Length < 16) return null;
        return BitConverter.ToInt64(cached, 0);
    }

    /// <summary>从缓存 value 反查淘汰时间(value 第 9-16 字节)</summary>
    public static DateTime? TryExtractExpiry(byte[]? cached) {
        if (cached is null || cached.Length < 16) return null;
        return new DateTime(BitConverter.ToInt64(cached, 8), DateTimeKind.Utc);
    }
}

/// <summary>PR → run-id 反查索引 key — 只读记录类型封装 PR number,避免裸字符串拼接</summary>
/// <para>key=gh:runid:pr:{prNumber}, TTL 5 分钟(新 push 可能产生新 run)</para>
internal readonly record struct PrRunIdCacheKey(int PrNumber) {
    /// <summary>构造 LSM 缓存 key 字节</summary>
    public byte[] ToCacheKeyBytes() => Encoding.UTF8.GetBytes($"gh:runid:pr:{PrNumber}");
}

/// <summary>SHA → run-id 反查索引 key — 只读记录类型封装 head SHA,避免裸字符串拼接</summary>
/// <para>key=gh:runid:sha:{headSha}, TTL 7 天(SHA 固定,run-id 不变)</para>
internal readonly record struct ShaRunIdCacheKey(string HeadSha) {
    /// <summary>构造 LSM 缓存 key 字节</summary>
    public byte[] ToCacheKeyBytes() => Encoding.UTF8.GetBytes($"gh:runid:sha:{HeadSha}");
}

/// <summary>
/// gh 日志缓存访问层 — 把 LSM 缓存读写从日志过滤运行器中拆出的单一职责：
/// jobs 列表、超时 job 集合、job/run 日志、run-id 反查索引的读写与反序列化。
/// </summary>
internal sealed class RunLogCacheStore {
    private readonly IGhCacheService? _cache;
    private readonly ILogger? _logger;

    /// <summary>构造缓存访问层；cache 为 null 时所有读写退化为空操作。</summary>
    public RunLogCacheStore(IGhCacheService? cache, ILogger? logger) {
        _cache = cache;
        _logger = logger;
    }

    /// <summary>缓存是否可用（未注入缓存服务时所有读写为空操作）。</summary>
    public bool IsAvailable => _cache is not null;

    /// <summary>尝试从缓存读取 jobs 列表 — 卫语句扁平化,避免 if 嵌套超 2 层。</summary>
    public async Task<List<RunJobItemResponse>?> TryGetJobsAsync(
        string runId, string cacheKeyStr, GhTimingTracker? timer, CancellationToken ct) {
        if (_cache is null) return null;
        var cached = await _cache.TryGetJobsAsync(long.Parse(runId), ct).ConfigureAwait(false);
        if (cached is null || cached.Length <= 8) return null;
        var expiryTicks = BitConverter.ToInt64(cached, 0);
        if (DateTime.UtcNow > new DateTime(expiryTicks, DateTimeKind.Utc)) return null;
        timer?.RecordHit();
        try {
            var resp = JsonSerializer.Deserialize(Encoding.UTF8.GetString(cached, 8, cached.Length - 8), GitHubApiJsonContext.Safe.RunJobListResponse);
            if (resp?.Jobs is not null) {
                _logger?.LogInformation("[KvDebug] cache HIT: key={Key} jobsCount={Count}", cacheKeyStr, resp.Jobs.Count);
                return resp.Jobs;
            }
        } catch (JsonException ex) { _logger?.LogWarning(ex, "解析缓存 jobs 列表 JSON 失败"); }
        return null;
    }

    /// <summary>写入 jobs 列表缓存（json 为 GitHub API 响应字节）。</summary>
    public async Task WriteJobsAsync(string runId, byte[] json, CancellationToken ct) {
        if (_cache is null) return;
        await _cache.WriteJobsAsync(long.Parse(runId), json, ct).ConfigureAwait(false);
    }

    /// <summary>从缓存读取超时 job ID 集合 — JSON List&lt;long&gt; 反序列化,失败返回 null(不误判)。</summary>
    public async Task<HashSet<long>?> TryGetTimeoutJobIdsAsync(string runId, CancellationToken ct) {
        if (_cache is null) return null;
        try {
            var cached = await _cache.TryGetTimeoutJobsAsync(long.Parse(runId), ct).ConfigureAwait(false);
            if (cached is null || cached.Length == 0) return null;
            var ids = JsonSerializer.Deserialize(Encoding.UTF8.GetString(cached), GitHubApiJsonContext.Safe.ListInt64);
            return ids is null ? null : ids.ToHashSet();
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "解析缓存超时 job 集合失败 runId={RunId}", runId);
            return null;
        }
    }

    /// <summary>写入超时 job ID 集合缓存 — 空集合也写(避免反复探测无超时的 run),缓存异常静默降级。</summary>
    public async Task WriteTimeoutJobIdsAsync(string runId, HashSet<long> timeoutIds, CancellationToken ct) {
        if (_cache is null) return;
        try {
            var json = JsonSerializer.Serialize(timeoutIds.ToList(), GitHubApiJsonContext.Safe.ListInt64);
            await _cache.WriteTimeoutJobsAsync(long.Parse(runId), Encoding.UTF8.GetBytes(json), ct).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "写入超时 job 集合缓存失败 runId={RunId}", runId);
        }
    }

    /// <summary>从 job 日志缓存反查 runId — value 头 8 字节。</summary>
    public async Task<long?> TryGetRunIdByJobIdAsync(long jobId, CancellationToken ct) {
        if (_cache is null) return null;
        return await _cache.TryGetRunIdByJobIdAsync(jobId, ct).ConfigureAwait(false);
    }

    /// <summary>反查 PR → run-id。</summary>
    public async Task<string?> TryGetRunIdByPrAsync(int prNumber, CancellationToken ct) {
        if (_cache is null) return null;
        return await _cache.TryGetRunIdByPrAsync(prNumber, ct).ConfigureAwait(false);
    }

    /// <summary>写入 PR → run-id 反查索引。</summary>
    public async Task WriteRunIdByPrAsync(int prNumber, string runId, CancellationToken ct) {
        if (_cache is null) return;
        await _cache.WriteRunIdByPrAsync(prNumber, runId, ct).ConfigureAwait(false);
    }

    /// <summary>反查 SHA → run-id。</summary>
    public async Task<string?> TryGetRunIdByShaAsync(string headSha, CancellationToken ct) {
        if (_cache is null) return null;
        return await _cache.TryGetRunIdByShaAsync(headSha, ct).ConfigureAwait(false);
    }

    /// <summary>写入 SHA → run-id 反查索引。</summary>
    public async Task WriteRunIdByShaAsync(string headSha, string runId, CancellationToken ct) {
        if (_cache is null) return;
        await _cache.WriteRunIdByShaAsync(headSha, runId, ct).ConfigureAwait(false);
    }

    /// <summary>读取 job 日志缓存原始字节（含 runId/expiry 头）。</summary>
    public async Task<byte[]?> TryGetJobLogAsync(long jobId, CancellationToken ct) {
        if (_cache is null) return null;
        return await _cache.TryGetJobLogAsync(jobId, ct).ConfigureAwait(false);
    }

    /// <summary>写入 job 日志缓存。</summary>
    public async Task WriteJobLogAsync(long jobId, long runId, byte[] logContent, CancellationToken ct) {
        if (_cache is null) return;
        await _cache.WriteJobLogAsync(jobId, runId, logContent, ct).ConfigureAwait(false);
    }

    /// <summary>读取 run 日志缓存。</summary>
    public async Task<byte[]?> TryGetRunLogAsync(string runId, CancellationToken ct) {
        if (_cache is null) return null;
        return await _cache.TryGetRunLogAsync(runId, ct).ConfigureAwait(false);
    }

    /// <summary>写入 run 日志缓存。</summary>
    public async Task WriteRunLogAsync(string runId, byte[] logContent, CancellationToken ct) {
        if (_cache is null) return;
        await _cache.WriteRunLogAsync(runId, logContent, ct).ConfigureAwait(false);
    }
}