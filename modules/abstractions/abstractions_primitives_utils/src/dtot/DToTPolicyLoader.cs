namespace JoinCode.Abstractions.Utils;

/// <summary>
/// D-ToT L2 换向门策略 — 来自 <c>resources/dtot/policy.yml</c>（DSG055 §8.1）。
/// </summary>
/// <param name="Version">策略版本。</param>
/// <param name="MaxDirectionChanges">单任务允许的换向次数上限。</param>
/// <param name="RequireRootCause">换向是否必须有根因 artifact。</param>
public sealed record DToTPolicy(int Version, int MaxDirectionChanges, bool RequireRootCause);

/// <summary>
/// D-ToT 策略 yml 加载器 — 与状态机加载器同构：解析期 fail-closed，AOT 安全（表示模型 + SimpleYaml）。
/// <para>
/// 只负责「文本 → <see cref="DToTPolicy"/>」与内嵌资源读取；外部目录覆盖由调用方读取文本后传给 <see cref="Parse"/>，
/// 因为 Utils 不依赖 <c>IFileSystem</c>。
/// </para>
/// </summary>
public static class DToTPolicyLoader {
    /// <summary>策略内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.DToT.policy.yml";

    private const string DefaultSource = "embedded:" + ResourceName;

    private static readonly Lazy<DToTPolicy> EmbeddedLazy = new(LoadEmbeddedCore, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>内嵌默认策略（进程内缓存）。</summary>
    public static DToTPolicy Default => EmbeddedLazy.Value;

    /// <summary>读取并解析内嵌策略。</summary>
    /// <returns>策略。</returns>
    public static DToTPolicy LoadEmbedded() => EmbeddedLazy.Value;

    /// <summary>解析策略文本。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（错误定位用）。</param>
    /// <returns>策略。</returns>
    public static DToTPolicy Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 1;
        var directionMap = SimpleYaml.TryGetMapping(root, "direction_change", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'direction_change'");

        var maxChanges = SimpleYaml.TryGetInt(directionMap, "max_changes", source) ?? 3;
        if (maxChanges < 1) {
            throw SimpleYaml.Fail(source, directionMap, $"字段 'max_changes' 必须 ≥ 1，实际为 {maxChanges}");
        }

        var requireRootCause = ParseBool(directionMap, "require_root_cause", source) ?? true;
        return new DToTPolicy(version, maxChanges, requireRootCause);
    }

    private static DToTPolicy LoadEmbeddedCore() {
        var assembly = typeof(SimpleYaml).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[DTOT-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Abstractions.Primitives.Utils.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), DefaultSource);
    }

    private static bool? ParseBool(YamlMappingNode map, string key, string source) {
        var raw = SimpleYaml.TryGetScalar(map, key);
        if (raw is null) {
            return null;
        }

        if (bool.TryParse(raw, out var value)) {
            return value;
        }

        throw SimpleYaml.Fail(source, map, $"字段 '{key}' 必须是布尔值，实际为 '{raw}'");
    }
}
