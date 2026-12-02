namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS 常用别名 → 规范 cmdlet 名映射数据 — 从内嵌 <c>resources/guard/ps_aliases.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class PsAliasData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.ps_aliases.yml";

    private static readonly Lazy<PsAliasData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private PsAliasData(FrozenDictionary<string, string> aliases) {
        Aliases = aliases;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static PsAliasData Default => SharedLazy.Value;

    /// <summary>别名（原样）→ 规范 cmdlet 名。</summary>
    internal FrozenDictionary<string, string> Aliases { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static PsAliasData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var map = SimpleYaml.TryGetMapping(root, "aliases", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'aliases'");

        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode keyScalar || string.IsNullOrWhiteSpace(keyScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, "'aliases' 的别名必须是非空标量");
            }
            if (pair.Value is not YamlScalarNode valueScalar || string.IsNullOrWhiteSpace(valueScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Value, $"aliases.{keyScalar.Value} 必须是非空标量");
            }
            if (!aliases.TryAdd(keyScalar.Value, valueScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, $"别名 '{keyScalar.Value}' 重复");
            }
        }

        if (aliases.Count == 0) {
            throw SimpleYaml.Fail(source, map, "'aliases' 不能为空");
        }
        return new PsAliasData(aliases.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
    }

    private static PsAliasData Load() {
        var assembly = typeof(PsAliasData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
