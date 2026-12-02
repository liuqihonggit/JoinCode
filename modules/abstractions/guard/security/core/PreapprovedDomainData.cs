namespace JoinCode.Abstractions.Utils.Web;

/// <summary>
/// 预批准域名白名单数据 — 从内嵌 <c>resources/guard/preapproved_domains.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
public sealed class PreapprovedDomainData {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.Guard.preapproved_domains.yml";

    private static readonly Lazy<PreapprovedDomainData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private PreapprovedDomainData(FrozenSet<string> hosts, FrozenDictionary<string, string[]> pathPrefixes) {
        Hosts = hosts;
        PathPrefixes = pathPrefixes;
    }

    /// <summary>内嵌默认数据。</summary>
    public static PreapprovedDomainData Default => SharedLazy.Value;

    /// <summary>仅主机名匹配（无路径限制）。</summary>
    public FrozenSet<string> Hosts { get; }

    /// <summary>路径前缀匹配（主机名 → 允许的路径前缀列表）。</summary>
    public FrozenDictionary<string, string[]> PathPrefixes { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    public static PreapprovedDomainData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);

        var hostList = SimpleYaml.GetScalarList(root, "hosts", source);
        var seenHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var host in hostList) {
            if (!seenHosts.Add(host)) {
                throw SimpleYaml.Fail(source, root, $"'hosts' 元素 '{host}' 重复");
            }
        }
        if (seenHosts.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'hosts'（不允许为空）");
        }

        var prefixMap = SimpleYaml.TryGetMapping(root, "path_prefixes", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'path_prefixes'");
        var prefixes = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in prefixMap.Children) {
            if (pair.Key is not YamlScalarNode hostScalar || string.IsNullOrWhiteSpace(hostScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, "'path_prefixes' 的主机名必须是非空标量");
            }
            if (pair.Value is not YamlSequenceNode sequence || sequence.Children.Count == 0) {
                throw SimpleYaml.Fail(source, pair.Value, $"path_prefixes.{hostScalar.Value} 必须是非空序列");
            }

            var values = new List<string>(sequence.Children.Count);
            var seenValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var child in sequence.Children) {
                if (child is not YamlScalarNode valueScalar || string.IsNullOrWhiteSpace(valueScalar.Value)) {
                    throw SimpleYaml.Fail(source, child, $"path_prefixes.{hostScalar.Value} 的元素必须是非空标量");
                }
                if (!seenValues.Add(valueScalar.Value)) {
                    throw SimpleYaml.Fail(source, child, $"path_prefixes.{hostScalar.Value} 元素 '{valueScalar.Value}' 重复");
                }
                values.Add(valueScalar.Value);
            }

            if (!prefixes.TryAdd(hostScalar.Value, [.. values])) {
                throw SimpleYaml.Fail(source, pair.Key, $"path_prefixes 主机 '{hostScalar.Value}' 重复");
            }
        }

        if (prefixes.Count == 0) {
            throw SimpleYaml.Fail(source, prefixMap, "'path_prefixes' 不能为空");
        }

        return new PreapprovedDomainData(
            seenHosts.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            prefixes.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
    }

    private static PreapprovedDomainData Load() {
        var assembly = typeof(PreapprovedDomainData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Abstractions.Guard.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
