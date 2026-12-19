namespace Services.Api;

/// <summary>单个重试配置档参数。</summary>
internal sealed class RetryProfileData {
    /// <summary>构造重试配置档。</summary>
    /// <param name="maxRetryCount">最大重试次数。</param>
    /// <param name="initialDelayMs">初始退避延迟（毫秒）。</param>
    /// <param name="maxDelayMs">最大退避延迟（毫秒）。</param>
    /// <param name="backoffMultiplier">退避乘数。</param>
    /// <param name="enableJitter">是否启用抖动。</param>
    /// <param name="jitterFactor">抖动因子。</param>
    public RetryProfileData(int maxRetryCount, int initialDelayMs, int maxDelayMs, double backoffMultiplier, bool enableJitter, double jitterFactor) {
        MaxRetryCount = maxRetryCount;
        InitialDelayMs = initialDelayMs;
        MaxDelayMs = maxDelayMs;
        BackoffMultiplier = backoffMultiplier;
        EnableJitter = enableJitter;
        JitterFactor = jitterFactor;
    }

    /// <summary>最大重试次数。</summary>
    public int MaxRetryCount { get; }
    /// <summary>初始退避延迟（毫秒）。</summary>
    public int InitialDelayMs { get; }
    /// <summary>最大退避延迟（毫秒）。</summary>
    public int MaxDelayMs { get; }
    /// <summary>退避乘数。</summary>
    public double BackoffMultiplier { get; }
    /// <summary>是否启用抖动。</summary>
    public bool EnableJitter { get; }
    /// <summary>抖动因子。</summary>
    public double JitterFactor { get; }
}

/// <summary>
/// 重试策略配置数据 — 严格加载 <c>retry_policy.yml</c>，提供默认/激进/保守档位、可重试状态码与异常白名单。
/// 解析失败直接抛错（fail-closed）。
/// </summary>
internal sealed class RetryPolicyData {
    internal const string ResourceName = "JoinCode.Hands.Api.retry_policy.yml";

    private static readonly Lazy<RetryPolicyData> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly FrozenDictionary<string, Type> KnownExceptionTypes = new Dictionary<string, Type>(StringComparer.Ordinal) {
        ["HttpRequestException"] = typeof(HttpRequestException),
        ["TaskCanceledException"] = typeof(TaskCanceledException),
        ["TimeoutException"] = typeof(TimeoutException),
        ["IOException"] = typeof(IOException),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private RetryPolicyData(
        RetryProfileData defaultProfile,
        RetryProfileData aggressiveProfile,
        RetryProfileData conservativeProfile,
        IReadOnlySet<int> retryableStatusCodes,
        IReadOnlySet<Type> retryableExceptionTypes) {
        DefaultProfile = defaultProfile;
        AggressiveProfile = aggressiveProfile;
        ConservativeProfile = conservativeProfile;
        RetryableStatusCodes = retryableStatusCodes;
        RetryableExceptionTypes = retryableExceptionTypes;
    }

    internal static RetryPolicyData Default => Shared.Value;

    internal RetryProfileData DefaultProfile { get; }
    internal RetryProfileData AggressiveProfile { get; }
    internal RetryProfileData ConservativeProfile { get; }
    internal IReadOnlySet<int> RetryableStatusCodes { get; }
    internal IReadOnlySet<Type> RetryableExceptionTypes { get; }

    private static RetryPolicyData Load() {
        var assembly = typeof(RetryPolicyData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static RetryPolicyData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, ["schema_version", "profiles", "retryable_status_codes", "retryable_exceptions"], source, "顶层");
        if (SimpleYaml.RequireScalar(root, "schema_version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "schema_version 必须为 1");
        }

        var profiles = SimpleYaml.TryGetMapping(root, "profiles", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'profiles'");
        EnsureOnlyKeys(profiles, ["default", "aggressive", "conservative"], source, "profiles");
        var defaultProfile = ParseProfile(profiles, "default", source);
        var aggressiveProfile = ParseProfile(profiles, "aggressive", source);
        var conservativeProfile = ParseProfile(profiles, "conservative", source);

        var statusCodes = ParseStatusCodes(root, source);
        var exceptionTypes = ParseExceptionTypes(root, source);
        return new RetryPolicyData(defaultProfile, aggressiveProfile, conservativeProfile, statusCodes, exceptionTypes);
    }

    private static RetryProfileData ParseProfile(YamlMappingNode profiles, string name, string source) {
        var map = SimpleYaml.TryGetMapping(profiles, name, source)
            ?? throw SimpleYaml.Fail(source, profiles, $"profiles.{name} 必填");
        EnsureOnlyKeys(map, ["max_retry_count", "initial_delay_ms", "max_delay_ms", "backoff_multiplier", "enable_jitter", "jitter_factor"], source, $"profiles.{name}");
        var maxRetryCount = RequireInt(map, "max_retry_count", source, $"profiles.{name}");
        if (maxRetryCount < 0) throw SimpleYaml.Fail(source, map, $"profiles.{name}.max_retry_count 不能为负数");
        var initialDelayMs = RequireInt(map, "initial_delay_ms", source, $"profiles.{name}");
        var maxDelayMs = RequireInt(map, "max_delay_ms", source, $"profiles.{name}");
        if (initialDelayMs < 0 || maxDelayMs < 0 || maxDelayMs < initialDelayMs) {
            throw SimpleYaml.Fail(source, map, $"profiles.{name} 延迟必须满足 0 <= initial_delay_ms <= max_delay_ms");
        }
        var multiplierRaw = SimpleYaml.RequireScalar(map, "backoff_multiplier", source);
        if (!double.TryParse(multiplierRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out var multiplier) || multiplier <= 0) {
            throw SimpleYaml.Fail(source, map, $"profiles.{name}.backoff_multiplier 必须为正数，实际为 '{multiplierRaw}'");
        }
        var jitterRaw = SimpleYaml.RequireScalar(map, "enable_jitter", source);
        if (!bool.TryParse(jitterRaw, out var enableJitter)) {
            throw SimpleYaml.Fail(source, map, $"profiles.{name}.enable_jitter 必须为 true/false，实际为 '{jitterRaw}'");
        }
        var factorRaw = SimpleYaml.RequireScalar(map, "jitter_factor", source);
        if (!double.TryParse(factorRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out var jitterFactor) || jitterFactor < 0 || jitterFactor > 1) {
            throw SimpleYaml.Fail(source, map, $"profiles.{name}.jitter_factor 必须在 [0,1] 内，实际为 '{factorRaw}'");
        }
        return new RetryProfileData(maxRetryCount, initialDelayMs, maxDelayMs, multiplier, enableJitter, jitterFactor);
    }

    private static IReadOnlySet<int> ParseStatusCodes(YamlMappingNode root, string source) {
        var values = SimpleYaml.GetScalarList(root, "retryable_status_codes", source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'retryable_status_codes'（不允许为空）");
        }
        var codes = new HashSet<int>();
        foreach (var raw in values) {
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) || code < 100 || code > 599) {
                throw SimpleYaml.Fail(source, root, $"retryable_status_codes 元素 '{raw}' 不是合法 HTTP 状态码");
            }
            if (!codes.Add(code)) {
                throw SimpleYaml.Fail(source, root, $"retryable_status_codes 状态码 {code} 重复");
            }
        }
        return codes.ToFrozenSet();
    }

    private static IReadOnlySet<Type> ParseExceptionTypes(YamlMappingNode root, string source) {
        var names = SimpleYaml.GetScalarList(root, "retryable_exceptions", source);
        if (names.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'retryable_exceptions'（不允许为空）");
        }
        var types = new HashSet<Type>();
        foreach (var name in names) {
            if (!KnownExceptionTypes.TryGetValue(name, out var type)) {
                throw SimpleYaml.Fail(source, root, $"retryable_exceptions 包含未知异常类型 '{name}'");
            }
            if (!types.Add(type)) {
                throw SimpleYaml.Fail(source, root, $"retryable_exceptions 类型 '{name}' 重复");
            }
        }
        return types.ToFrozenSet();
    }

    private static int RequireInt(YamlMappingNode map, string key, string source, string scope) {
        return SimpleYaml.TryGetInt(map, key, source)
            ?? throw SimpleYaml.Fail(source, map, $"{scope}.{key} 必填且必须为整数");
    }

    private static void EnsureOnlyKeys(YamlMappingNode map, IReadOnlyList<string> allowed, string source, string scope) {
        foreach (var key in map.Children.Keys) {
            if (key is not YamlScalarNode scalar || scalar.Value is null || !allowed.Contains(scalar.Value, StringComparer.Ordinal)) {
                throw SimpleYaml.Fail(source, map, $"{scope} 包含未知字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
    }
}