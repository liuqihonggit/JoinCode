namespace Core.Permission;

/// <summary>
/// 代码安全验证规则数据 — 从内嵌 <c>resources/guard/code_security_validation.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class CodeSecurityValidationData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.code_security_validation.yml";

    private static readonly Lazy<CodeSecurityValidationData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private CodeSecurityValidationData(
        FrozenSet<string> dangerousPatterns,
        FrozenSet<string> allowedExternalLibs,
        FrozenSet<string> shellIndicators,
        FrozenSet<string> csharpPatterns) {
        DangerousPatterns = dangerousPatterns;
        AllowedExternalLibs = allowedExternalLibs;
        ShellIndicators = shellIndicators;
        CsharpPatterns = csharpPatterns;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static CodeSecurityValidationData Default => SharedLazy.Value;

    /// <summary>危险 API/语言特性模式（大小写不敏感）。</summary>
    internal FrozenSet<string> DangerousPatterns { get; }

    /// <summary>允许的命名空间前缀（大小写不敏感）。</summary>
    internal FrozenSet<string> AllowedExternalLibs { get; }

    /// <summary>Shell 命令起始标记（大小写不敏感）。</summary>
    internal FrozenSet<string> ShellIndicators { get; }

    /// <summary>C# 代码起始标记（大小写不敏感）。</summary>
    internal FrozenSet<string> CsharpPatterns { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static CodeSecurityValidationData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new CodeSecurityValidationData(
            ParseRequiredSet(root, "dangerous_patterns", source),
            ParseRequiredSet(root, "allowed_external_libs", source),
            ParseRequiredSet(root, "shell_indicators", source),
            ParseRequiredSet(root, "csharp_patterns", source));
    }

    private static FrozenSet<string> ParseRequiredSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (!set.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素 '{value}' 重复");
            }
        }
        return set.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static CodeSecurityValidationData Load() {
        var assembly = typeof(CodeSecurityValidationData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
