namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PowerShell 权限模式验证规则数据 — 从内嵌 <c>resources/guard/ps_mode_validation.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class PsModeValidationData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.ps_mode_validation.yml";

    private static readonly Lazy<PsModeValidationData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private PsModeValidationData(
        FrozenSet<string> acceptEditsAllowedCmdlets,
        FrozenSet<string> linkItemTypes,
        FrozenSet<string> cwdChangingCmdlets,
        FrozenSet<string> safeOutputCmdlets,
        FrozenDictionary<string, string> commonAliases) {
        AcceptEditsAllowedCmdlets = acceptEditsAllowedCmdlets;
        LinkItemTypes = linkItemTypes;
        CwdChangingCmdlets = cwdChangingCmdlets;
        SafeOutputCmdlets = safeOutputCmdlets;
        CommonAliases = commonAliases;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static PsModeValidationData Default => SharedLazy.Value;

    /// <summary>acceptEdits 模式下自动允许的文件系统修改 cmdlet。</summary>
    internal FrozenSet<string> AcceptEditsAllowedCmdlets { get; }

    /// <summary>New-Item -ItemType 中会创建文件系统链接的类型。</summary>
    internal FrozenSet<string> LinkItemTypes { get; }

    /// <summary>改变当前目录的 cmdlet。</summary>
    internal FrozenSet<string> CwdChangingCmdlets { get; }

    /// <summary>安全输出 cmdlet（不影响语义，可跳过检查）。</summary>
    internal FrozenSet<string> SafeOutputCmdlets { get; }

    /// <summary>PS cmdlet 常见别名 → 规范名。</summary>
    internal FrozenDictionary<string, string> CommonAliases { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static PsModeValidationData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var map = SimpleYaml.TryGetMapping(root, "common_aliases", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'common_aliases'");

        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode keyScalar || string.IsNullOrWhiteSpace(keyScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, "'common_aliases' 的别名必须是非空标量");
            }
            if (pair.Value is not YamlScalarNode valueScalar || string.IsNullOrWhiteSpace(valueScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Value, $"common_aliases.{keyScalar.Value} 必须是非空标量");
            }
            if (!aliases.TryAdd(keyScalar.Value, valueScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, $"别名 '{keyScalar.Value}' 重复");
            }
        }

        if (aliases.Count == 0) {
            throw SimpleYaml.Fail(source, map, "'common_aliases' 不能为空");
        }

        return new PsModeValidationData(
            ToRequiredSet(root, "accept_edits_allowed_cmdlets", source),
            ToRequiredSet(root, "link_item_types", source),
            ToRequiredSet(root, "cwd_changing_cmdlets", source),
            ToRequiredSet(root, "safe_output_cmdlets", source),
            aliases.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
    }

    private static FrozenSet<string> ToRequiredSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }
        return values.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static PsModeValidationData Load() {
        var assembly = typeof(PsModeValidationData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
