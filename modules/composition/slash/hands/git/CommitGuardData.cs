namespace JoinCode.ChatCommands;

/// <summary>
/// /commit 敏感文件拦截表 — 从内嵌 <c>resources/composition/commit_guard.yml</c> 读取。
/// <para>拦截名单改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class CommitGuardData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Slash.commit_guard.yml";

    private static readonly Lazy<CommitGuardData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private CommitGuardData(FrozenSet<string> secretFilePatterns) {
        SecretFilePatterns = secretFilePatterns;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static CommitGuardData Default => SharedLazy.Value;

    /// <summary>禁止提交的文件名子串（不区分大小写）。</summary>
    internal FrozenSet<string> SecretFilePatterns { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static CommitGuardData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var values = SimpleYaml.GetScalarList(root, "secret_file_patterns", source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'secret_file_patterns'（不允许为空）");
        }

        var patterns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (string.IsNullOrWhiteSpace(value)) {
                throw SimpleYaml.Fail(source, root, "'secret_file_patterns' 元素不能为空");
            }
            if (!patterns.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'secret_file_patterns' 元素 '{value}' 重复");
            }
        }
        return new CommitGuardData(patterns.ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    private static CommitGuardData Load() {
        var assembly = typeof(CommitGuardData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Slash.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
