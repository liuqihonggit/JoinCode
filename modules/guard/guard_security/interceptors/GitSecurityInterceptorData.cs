namespace Core.Security.Interceptors;

/// <summary>
/// Git 安全拦截配置数据 — 从内嵌 <c>resources/guard/git_security.yml</c> 读取。
/// <para>配置改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class GitSecurityInterceptorData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.git_security.yml";

    private static readonly Lazy<GitSecurityInterceptorData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private GitSecurityInterceptorData(FrozenSet<string> scannedTools) {
        ScannedTools = scannedTools;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static GitSecurityInterceptorData Default => SharedLazy.Value;

    /// <summary>需要密钥扫描的工具名（大小写不敏感）。</summary>
    internal FrozenSet<string> ScannedTools { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static GitSecurityInterceptorData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var values = SimpleYaml.GetScalarList(root, "scanned_tools", source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'scanned_tools'（不允许为空）");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (!seen.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'scanned_tools' 元素 '{value}' 重复");
            }
        }
        return new GitSecurityInterceptorData(seen.ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    private static GitSecurityInterceptorData Load() {
        var assembly = typeof(GitSecurityInterceptorData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
