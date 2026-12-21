namespace Core.Security.Platform;

/// <summary>
/// 单个平台的护栏规则段 — 从 <c>platform_guard.yml</c> 的 <c>windows</c>/<c>macos</c>/<c>linux</c> 节加载。
/// </summary>
public sealed class PlatformGuardSection {
    /// <summary>平台展示名。</summary>
    public required string DisplayName { get; init; }

    /// <summary>任何访问都拒绝的设备命名空间/符号前缀（Windows：<c>\\.\</c> 等）。</summary>
    public required IReadOnlyList<string> DeniedPathPrefixes { get; init; }

    /// <summary>任何访问都拒绝的原始设备节点正则（macOS/Linux：<c>/dev/disk*</c>、<c>/dev/sd*</c>）。</summary>
    public required IReadOnlyList<Regex> RawDevicePatterns { get; init; }

    /// <summary>关键系统文件（任何访问都拒绝）。</summary>
    public required IReadOnlyList<string> CriticalPaths { get; init; }

    /// <summary>关键系统文件正则（任何访问都拒绝）。</summary>
    public required IReadOnlyList<Regex> CriticalPathPatterns { get; init; }

    /// <summary>受保护系统目录（仅变更类命令或重定向写入时拒绝）。</summary>
    public required IReadOnlyList<string> ProtectedPaths { get; init; }

    /// <summary>受保护目录例外（如 <c>/usr/local</c>、<c>/var/tmp</c>）。</summary>
    public required IReadOnlyList<string> ProtectedPathExceptions { get; init; }

    /// <summary>本平台高危命令正则（对子命令文本与整条命令匹配）。</summary>
    public required IReadOnlyList<Regex> DangerousCommandPatterns { get; init; }
}

/// <summary>
/// 平台护栏规则数据 — 内嵌 <c>resources/guard/platform_guard.yml</c> 的唯一加载入口（ADR 0239）。
/// <para>
/// 缺版本/缺平台段/缺必填表/空表/非法正则一律 fail-closed 抛错，
/// 不允许消费方在 C# 里再维护一份私有平台路径/符号清单。
/// </para>
/// </summary>
public sealed class PlatformGuardRules {
    /// <summary>内嵌资源逻辑名。</summary>
    public const string ResourceName = "JoinCode.Guard.platform_guard.yml";

    private static readonly Lazy<PlatformGuardRules> SharedLazy =
        new(LoadDefault, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>默认规则（内嵌 YAML 严格加载）。</summary>
    public static PlatformGuardRules Default => SharedLazy.Value;

    /// <summary>跨平台变更类命令集合（大小写不敏感）。</summary>
    public required FrozenSet<string> MutatingCommands { get; init; }

    /// <summary>跨平台危险命令正则（fork bomb / --no-preserve-root 等）。</summary>
    public required IReadOnlyList<Regex> CommonDangerousCommandPatterns { get; init; }

    /// <summary>Windows 规则段。</summary>
    public required PlatformGuardSection Windows { get; init; }

    /// <summary>macOS 规则段。</summary>
    public required PlatformGuardSection MacOS { get; init; }

    /// <summary>Linux 规则段。</summary>
    public required PlatformGuardSection Linux { get; init; }

    /// <summary>按平台枚举取规则段。</summary>
    /// <param name="os">平台。</param>
    /// <returns>对应规则段。</returns>
    public PlatformGuardSection For(PlatformOs os) => os switch {
        PlatformOs.Windows => Windows,
        PlatformOs.MacOS => MacOS,
        PlatformOs.Linux => Linux,
        _ => throw new ArgumentOutOfRangeException(nameof(os), os, "未知平台枚举值"),
    };

    /// <summary>从 YAML 文本解析规则；缺字段/空表/非法正则抛错（fail-closed）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（错误信息用）。</param>
    /// <returns>解析后的规则对象。</returns>
    public static PlatformGuardRules Parse(string yaml, string source) {
        ArgumentException.ThrowIfNullOrEmpty(source);
        var root = SimpleYaml.ParseRoot(yaml, source);
        StrictYaml.EnsureOnlyKeys(root, ["version", "common", "windows", "macos", "linux"], source, "顶层");

        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 0;
        if (version != 1) {
            throw SimpleYaml.Fail(source, root, $"不支持的 version={version}（期望 1）");
        }

        var timeout = ResolveRegexTimeout();
        var common = RequireMap(root, "common", source);
        StrictYaml.EnsureOnlyKeys(common, ["mutating_commands", "dangerous_command_patterns"], source, "common");
        var mutating = RequireList(common, "mutating_commands", source);
        var commonPatterns = CompileList(RequireList(common, "dangerous_command_patterns", source), source, "common.dangerous_command_patterns", timeout);

        return new PlatformGuardRules {
            MutatingCommands = mutating.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            CommonDangerousCommandPatterns = commonPatterns,
            Windows = ParseSection(root, "windows", source, timeout),
            MacOS = ParseSection(root, "macos", source, timeout),
            Linux = ParseSection(root, "linux", source, timeout),
        };
    }

    private static PlatformGuardSection ParseSection(YamlMappingNode root, string key, string source, TimeSpan timeout) {
        var map = RequireMap(root, key, source);
        StrictYaml.EnsureOnlyKeys(map, [
            "display_name", "denied_path_prefixes", "raw_device_patterns", "critical_paths",
            "critical_path_patterns", "protected_paths", "protected_path_exceptions", "dangerous_command_patterns",
        ], source, key);

        var scope = key;
        return new PlatformGuardSection {
            DisplayName = SimpleYaml.RequireScalar(map, "display_name", source),
            DeniedPathPrefixes = SimpleYaml.GetScalarList(map, "denied_path_prefixes", source),
            RawDevicePatterns = CompileList(SimpleYaml.GetScalarList(map, "raw_device_patterns", source), source, scope + ".raw_device_patterns", timeout),
            CriticalPaths = SimpleYaml.GetScalarList(map, "critical_paths", source),
            CriticalPathPatterns = CompileList(SimpleYaml.GetScalarList(map, "critical_path_patterns", source), source, scope + ".critical_path_patterns", timeout),
            ProtectedPaths = RequireList(map, "protected_paths", source),
            ProtectedPathExceptions = SimpleYaml.GetScalarList(map, "protected_path_exceptions", source),
            DangerousCommandPatterns = CompileList(RequireList(map, "dangerous_command_patterns", source), source, scope + ".dangerous_command_patterns", timeout),
        };
    }

    private static YamlMappingNode RequireMap(YamlMappingNode root, string key, string source) =>
        SimpleYaml.TryGetMapping(root, key, source)
        ?? throw SimpleYaml.Fail(source, root, $"缺少必填映射 '{key}'");

    private static IReadOnlyList<string> RequireList(YamlMappingNode map, string key, string source) {
        var values = SimpleYaml.GetScalarList(map, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, map, $"字段 '{key}' 必须是非空序列（fail-closed：缺表等于关掉一层防护）");
        }
        return values;
    }

    private static IReadOnlyList<Regex> CompileList(IReadOnlyList<string> patterns, string source, string scope, TimeSpan timeout) {
        var compiled = new List<Regex>(patterns.Count);
        foreach (var pattern in patterns) {
            try {
                compiled.Add(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, timeout));
            } catch (ArgumentException ex) {
                throw new InvalidOperationException($"[PLATFORM-GUARD] {source} {scope} 含非法正则 '{pattern}'：{ex.Message}", ex);
            }
        }
        return compiled;
    }

    private static TimeSpan ResolveRegexTimeout() {
        var timeoutMs = FeatureFlagCatalog.GetInt("PlatformGuardRules.RegexTimeoutMs");
        return TimeSpan.FromMilliseconds(timeoutMs > 0 ? timeoutMs : 200);
    }

    private static PlatformGuardRules LoadDefault() {
        using var stream = typeof(PlatformGuardRules).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[PLATFORM-GUARD] 缺少内嵌资源 {ResourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd(), ResourceName);
    }
}
