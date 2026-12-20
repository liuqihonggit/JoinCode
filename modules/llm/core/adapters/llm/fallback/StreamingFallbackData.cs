namespace Api.LLM.Fallback;

/// <summary>
/// 流式降级配置 — 严格加载 <c>streaming_fallback.yml</c>：
/// 开关、超时、非流式 token 上限、可降级状态码与触发规则链顺序。
/// </summary>
internal sealed class StreamingFallbackData {
    internal const string ResourceName = "JoinCode.Llm.streaming_fallback.yml";

    private static readonly Lazy<StreamingFallbackData> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly FrozenSet<string> KnownTriggers = new[] {
        "user-cancelled", "connection-error", "http-status", "timeout", "io-error",
    }.ToFrozenSet(StringComparer.Ordinal);

    private StreamingFallbackData(
        bool enabled,
        bool streamWatchdogEnabled,
        int streamIdleTimeoutMs,
        int nonStreamingTimeoutMs,
        int maxNonStreamingTokens,
        int maxStreamingRetriesBeforeFallback,
        IReadOnlySet<int> fallbackStatusCodes,
        IReadOnlyList<string> triggerChain) {
        Enabled = enabled;
        StreamWatchdogEnabled = streamWatchdogEnabled;
        StreamIdleTimeoutMs = streamIdleTimeoutMs;
        NonStreamingTimeoutMs = nonStreamingTimeoutMs;
        MaxNonStreamingTokens = maxNonStreamingTokens;
        MaxStreamingRetriesBeforeFallback = maxStreamingRetriesBeforeFallback;
        FallbackStatusCodes = fallbackStatusCodes;
        TriggerChain = triggerChain;
    }

    internal static StreamingFallbackData Default => Shared.Value;

    internal bool Enabled { get; }
    internal bool StreamWatchdogEnabled { get; }
    internal int StreamIdleTimeoutMs { get; }
    internal int NonStreamingTimeoutMs { get; }
    internal int MaxNonStreamingTokens { get; }
    internal int MaxStreamingRetriesBeforeFallback { get; }
    internal IReadOnlySet<int> FallbackStatusCodes { get; }
    internal IReadOnlyList<string> TriggerChain { get; }

    private static StreamingFallbackData Load() {
        var assembly = typeof(StreamingFallbackData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[STREAMING-FALLBACK-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static StreamingFallbackData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        StrictYaml.EnsureOnlyKeys(root, [
            "schema_version", "enabled", "stream_watchdog_enabled", "stream_idle_timeout_ms",
            "non_streaming_timeout_ms", "max_non_streaming_tokens", "max_streaming_retries_before_fallback",
            "fallback_status_codes", "trigger_chain",
        ], source, "顶层");
        if (SimpleYaml.RequireScalar(root, "schema_version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "schema_version 必须为 1");
        }

        var triggerChain = ParseTriggerChain(root, source);
        var statusCodes = ParseStatusCodes(root, source);
        return new StreamingFallbackData(
            StrictYaml.RequireBool(root, "enabled", source),
            StrictYaml.RequireBool(root, "stream_watchdog_enabled", source),
            StrictYaml.RequirePositiveInt(root, "stream_idle_timeout_ms", source),
            StrictYaml.RequirePositiveInt(root, "non_streaming_timeout_ms", source),
            StrictYaml.RequirePositiveInt(root, "max_non_streaming_tokens", source),
            StrictYaml.RequireNonNegativeInt(root, "max_streaming_retries_before_fallback", source),
            statusCodes,
            triggerChain);
    }

    private static IReadOnlyList<string> ParseTriggerChain(YamlMappingNode root, string source) {
        var chain = SimpleYaml.GetScalarList(root, "trigger_chain", source);
        if (chain.Count != KnownTriggers.Count
            || chain.Distinct(StringComparer.Ordinal).Count() != chain.Count
            || chain.Any(id => !KnownTriggers.Contains(id))) {
            throw SimpleYaml.Fail(source, root,
                "trigger_chain 必须恰好包含 user-cancelled/connection-error/http-status/timeout/io-error 各一次且无未知规则");
        }
        return chain;
    }

    private static IReadOnlySet<int> ParseStatusCodes(YamlMappingNode root, string source) {
        var sequence = SimpleYaml.TryGetSequence(root, "fallback_status_codes", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'fallback_status_codes'");
        var codes = new HashSet<int>();
        foreach (var child in sequence.Children) {
            if (child is not YamlScalarNode scalar
                || scalar.Value is null
                || !int.TryParse(scalar.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code)
                || code is < 100 or > 599) {
                throw SimpleYaml.Fail(source, child, "fallback_status_codes 元素必须是 100~599 的整数");
            }
            if (!codes.Add(code)) {
                throw SimpleYaml.Fail(source, child, $"fallback_status_codes 存在重复状态码 {code}");
            }
        }
        if (codes.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, "fallback_status_codes 不能为空");
        }
        return codes.ToFrozenSet();
    }




}