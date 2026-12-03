namespace Core.Configuration;

/// <summary>
/// settings env 危险键黑名单数据 — 从内嵌 <c>resources/guard/settings_env_guard.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class SettingsEnvGuardData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.settings_env_guard.yml";

    private static readonly Lazy<SettingsEnvGuardData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private SettingsEnvGuardData(FrozenSet<string> dangerousKeys) {
        DangerousKeys = dangerousKeys;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static SettingsEnvGuardData Default => SharedLazy.Value;

    /// <summary>危险键集合（大小写不敏感）。</summary>
    internal FrozenSet<string> DangerousKeys { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static SettingsEnvGuardData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var values = SimpleYaml.GetScalarList(root, "dangerous_keys", source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'dangerous_keys'（不允许为空）");
        }

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (!keys.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'dangerous_keys' 元素 '{value}' 重复");
            }
        }
        return new SettingsEnvGuardData(keys.ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    private static SettingsEnvGuardData Load() {
        var assembly = typeof(SettingsEnvGuardData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Configuration.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
