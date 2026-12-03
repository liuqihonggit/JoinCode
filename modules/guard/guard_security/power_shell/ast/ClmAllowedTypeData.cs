namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PowerShell CLM 允许类型白名单数据 — 从内嵌 <c>resources/guard/clm_allowed_types.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class ClmAllowedTypeData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.clm_allowed_types.yml";

    private static readonly Lazy<ClmAllowedTypeData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private ClmAllowedTypeData(FrozenSet<string> allowedTypes) {
        AllowedTypes = allowedTypes;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static ClmAllowedTypeData Default => SharedLazy.Value;

    /// <summary>允许的类型名称（大小写不敏感）。</summary>
    internal FrozenSet<string> AllowedTypes { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static ClmAllowedTypeData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var values = SimpleYaml.GetScalarList(root, "allowed_types", source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'allowed_types'（不允许为空）");
        }

        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (!types.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'allowed_types' 元素 '{value}' 重复");
            }
        }
        return new ClmAllowedTypeData(types.ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    private static ClmAllowedTypeData Load() {
        var assembly = typeof(ClmAllowedTypeData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
