namespace IO.ProcessService;

/// <summary>
/// gh 日志/产物流水线策略 — 从内嵌 <c>resources/config/gh_log_pipeline.yml</c> 严格加载。
/// <para>只承载链顺序与阈值数据：日志下载策略链、fetcher 策略链、并行默认值、run id 直通阈值。</para>
/// <para>并行度默认压满（0 = auto），不提供用户并行度旋钮；策略链顺序改动只改 YAML。</para>
/// </summary>
public sealed class GhLogPipelinePolicy {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.GitHub.Client.gh_log_pipeline.yml";

    private static readonly string[] LogDownloadStrategies = ["adaptive_direct", "api_stream"];
    private static readonly string[] RunLogFetcherStrategies = ["parallel_jobs", "zip"];
    private static readonly string[] TopLevelKeys = ["version", "resolve", "parallel", "log_download", "run_log_fetcher"];
    private static readonly Lazy<GhLogPipelinePolicy> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private GhLogPipelinePolicy(
        int resolveDirectIdMinDigits, int maxConcurrency, int artifactWorkers,
        IReadOnlyList<string> logDownloadStrategyChain, int adaptiveShardThresholdBytes,
        int shardMaxThreads, int shardMinChunkBytes, IReadOnlyList<string> runLogFetcherChain) {
        ResolveDirectIdMinDigits = resolveDirectIdMinDigits;
        MaxConcurrency = maxConcurrency;
        ArtifactWorkers = artifactWorkers;
        LogDownloadStrategyChain = logDownloadStrategyChain;
        AdaptiveShardThresholdBytes = adaptiveShardThresholdBytes;
        ShardMaxThreads = shardMaxThreads;
        ShardMinChunkBytes = shardMinChunkBytes;
        RunLogFetcherChain = runLogFetcherChain;
    }

    /// <summary>进程内共享策略实例（首次访问解析内嵌 YAML，解析失败抛错不静默降级）。</summary>
    public static GhLogPipelinePolicy Default => SharedLazy.Value;

    /// <summary>真实 run id 直通阈值：纯数字且长度达到该值视为具体 run id，跳过 resolve 预检 GET。</summary>
    public int ResolveDirectIdMinDigits { get; }

    /// <summary>显式并发行上限；0 表示自动压满（max(32, CPU*8)）。</summary>
    public int MaxConcurrency { get; }

    /// <summary>artifact 并发下载数；0 表示全部 artifact 同时下载。</summary>
    public int ArtifactWorkers { get; }

    /// <summary>日志下载策略链（按序尝试，前者失败回退后者）。</summary>
    public IReadOnlyList<string> LogDownloadStrategyChain { get; }

    /// <summary>自适应直取切换并行分片的文件大小阈值（字节）。</summary>
    public int AdaptiveShardThresholdBytes { get; }

    /// <summary>日志分片并发上限。</summary>
    public int ShardMaxThreads { get; }

    /// <summary>日志分片最小分块字节数。</summary>
    public int ShardMinChunkBytes { get; }

    /// <summary>run 日志 fetcher 策略链（按序偏好，首个即默认）。</summary>
    public IReadOnlyList<string> RunLogFetcherChain { get; }

    /// <summary>生效并发数 — 显式值优先，0 时自动压满 max(32, CPU*8)（IO 密集下载，线程绝大部分时间等网络）。</summary>
    /// <returns>并发的任务/请求数上限。</returns>
    public int ResolveEffectiveMaxConcurrency()
        => MaxConcurrency > 0 ? MaxConcurrency : Math.Max(32, Environment.ProcessorCount * 8);

    /// <summary>生效 artifact 并发数 — 0 表示全部并行。</summary>
    /// <param name="artifactCount">待下载 artifact 数量。</param>
    /// <returns>工作池大小（1..artifactCount）。</returns>
    public int ResolveArtifactWorkers(int artifactCount)
        => ArtifactWorkers > 0 ? Math.Clamp(ArtifactWorkers, 1, artifactCount) : Math.Max(1, artifactCount);

    private static GhLogPipelinePolicy Load() {
        var assembly = typeof(GhLogPipelinePolicy).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[GH-POLICY-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static GhLogPipelinePolicy Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        RejectUnknownKeys(root, source, TopLevelKeys, "顶层");
        if (SimpleYaml.RequireScalar(root, "version", source) != "1")
            throw SimpleYaml.Fail(source, root, "version 必须为 1");

        var resolve = RequireMap(root, "resolve", source);
        RejectUnknownKeys(resolve, source, ["direct_id_min_digits"], "resolve");
        var directDigits = RequireInt(resolve, "direct_id_min_digits", source, 1);

        var parallel = RequireMap(root, "parallel", source);
        RejectUnknownKeys(parallel, source, ["max_concurrency", "artifact_workers"], "parallel");
        var maxConcurrency = RequireInt(parallel, "max_concurrency", source, 0);
        var artifactWorkers = RequireInt(parallel, "artifact_workers", source, 0);

        var logDownload = RequireMap(root, "log_download", source);
        RejectUnknownKeys(logDownload, source,
            ["strategy_chain", "adaptive_shard_threshold_bytes", "shard_max_threads", "shard_min_chunk_bytes"], "log_download");
        var logChain = ParseChain(logDownload, "strategy_chain", LogDownloadStrategies, source);
        var shardThreshold = RequireInt(logDownload, "adaptive_shard_threshold_bytes", source, 1);
        var shardThreads = RequireInt(logDownload, "shard_max_threads", source, 1);
        var shardMinChunk = RequireInt(logDownload, "shard_min_chunk_bytes", source, 1);

        var fetcher = RequireMap(root, "run_log_fetcher", source);
        RejectUnknownKeys(fetcher, source, ["strategy_chain"], "run_log_fetcher");
        var fetcherChain = ParseChain(fetcher, "strategy_chain", RunLogFetcherStrategies, source);

        return new GhLogPipelinePolicy(directDigits, maxConcurrency, artifactWorkers,
            logChain, shardThreshold, shardThreads, shardMinChunk, fetcherChain);
    }

    private static void RejectUnknownKeys(YamlMappingNode map, string source, string[] allowed, string section) {
        foreach (var key in map.Children.Keys) {
            var name = (key as YamlScalarNode)?.Value;
            if (name is null || !allowed.Contains(name, StringComparer.Ordinal))
                throw SimpleYaml.Fail(source, map, $"未知字段 '{name}'（{section}）");
        }
    }

    private static YamlMappingNode RequireMap(YamlMappingNode root, string key, string source)
        => SimpleYaml.TryGetMapping(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");

    private static int RequireInt(YamlMappingNode map, string key, string source, int minValue) {
        var value = SimpleYaml.TryGetInt(map, key, source)
            ?? throw SimpleYaml.Fail(source, map, $"缺少必填字段 '{key}'");
        if (value < minValue)
            throw SimpleYaml.Fail(source, map, $"字段 '{key}' 必须 >= {minValue}，实际 {value}");
        return value;
    }

    private static string[] ParseChain(YamlMappingNode map, string key, string[] known, string source) {
        var chain = SimpleYaml.GetScalarList(map, key, source);
        if (chain.Count == 0)
            throw SimpleYaml.Fail(source, map, $"字段 '{key}' 不能为空");
        foreach (var id in chain) {
            if (!known.Contains(id, StringComparer.Ordinal))
                throw SimpleYaml.Fail(source, map, $"字段 '{key}' 含未知策略 id '{id}'");
        }
        if (chain.Distinct(StringComparer.Ordinal).Count() != chain.Count)
            throw SimpleYaml.Fail(source, map, $"字段 '{key}' 策略 id 重复");
        foreach (var expected in known) {
            if (!chain.Contains(expected, StringComparer.Ordinal))
                throw SimpleYaml.Fail(source, map, $"字段 '{key}' 缺少策略 id '{expected}'（策略必须全量登记，禁止隐式缺省）");
        }
        return [.. chain];
    }
}
