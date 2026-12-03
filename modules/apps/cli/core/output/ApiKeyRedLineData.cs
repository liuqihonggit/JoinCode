namespace JoinCode.Cli.Output;

/// <summary>
/// CLI 密钥红线数据 — 从内嵌 <c>resources/apps/api_key_redline.yml</c> 读取。
/// <para>前缀表改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class ApiKeyRedLineData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.ApiKeyRedLine.yml";

    private static readonly Lazy<ApiKeyRedLineData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private ApiKeyRedLineData(FrozenSet<string> secretValuePrefixes) {
        SecretValuePrefixes = secretValuePrefixes;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static ApiKeyRedLineData Default => SharedLazy.Value;

    /// <summary>密钥形态的值前缀（区分大小写）。</summary>
    internal FrozenSet<string> SecretValuePrefixes { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static ApiKeyRedLineData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var values = SimpleYaml.GetScalarList(root, "secret_value_prefixes", source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'secret_value_prefixes'（不允许为空）");
        }

        var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (string.IsNullOrWhiteSpace(value)) {
                throw SimpleYaml.Fail(source, root, "'secret_value_prefixes' 元素不能为空");
            }
            if (!prefixes.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'secret_value_prefixes' 元素 '{value}' 重复");
            }
        }
        return new ApiKeyRedLineData(prefixes.ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    private static ApiKeyRedLineData Load() {
        var assembly = typeof(ApiKeyRedLineData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 JoinCode.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
