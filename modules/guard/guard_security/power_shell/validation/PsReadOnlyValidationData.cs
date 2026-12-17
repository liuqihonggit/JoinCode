namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PowerShell 只读命令白名单数据 — 从内嵌 <c>resources/guard/ps_readonly_validation.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class PsReadOnlyValidationData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.ps_readonly_validation.yml";

    private static readonly Lazy<PsReadOnlyValidationData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private PsReadOnlyValidationData(
        FrozenSet<string> safeOutputCmdlets,
        FrozenSet<string> cwdChangingCmdlets,
        FrozenSet<string> commonParameters,
        FrozenDictionary<string, PsAllowlistConfig> cmdlets) {
        SafeOutputCmdlets = safeOutputCmdlets;
        CwdChangingCmdlets = cwdChangingCmdlets;
        CommonParameters = commonParameters;
        Cmdlets = cmdlets;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static PsReadOnlyValidationData Default => SharedLazy.Value;

    /// <summary>安全输出 cmdlet（仅 Out-Null）。</summary>
    internal FrozenSet<string> SafeOutputCmdlets { get; }

    /// <summary>改变工作目录的 cmdlet。</summary>
    internal FrozenSet<string> CwdChangingCmdlets { get; }

    /// <summary>PS 通用参数（标志验证时自动豁免）。</summary>
    internal FrozenSet<string> CommonParameters { get; }

    /// <summary>只读 cmdlet 白名单。</summary>
    internal FrozenDictionary<string, PsAllowlistConfig> Cmdlets { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static PsReadOnlyValidationData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var map = SimpleYaml.TryGetMapping(root, "cmdlets", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'cmdlets'");

        var cmdlets = new Dictionary<string, PsAllowlistConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode nameScalar || string.IsNullOrWhiteSpace(nameScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, "'cmdlets' 的命令名必须是非空标量");
            }
            if (pair.Value is not YamlMappingNode configMap) {
                throw SimpleYaml.Fail(source, pair.Value, $"cmdlets.{nameScalar.Value} 必须是映射");
            }

            var safeFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ReadCmdletProperties(configMap, nameScalar.Value, source, safeFlags, out var allowAllFlags, out var checkArgLeaks);

            if (!cmdlets.TryAdd(nameScalar.Value, new PsAllowlistConfig {
                    SafeFlags = safeFlags.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
                    AllowAllFlags = allowAllFlags,
                    CheckArgLeaks = checkArgLeaks,
                })) {
                throw SimpleYaml.Fail(source, pair.Key, $"cmdlet '{nameScalar.Value}' 重复");
            }
        }

        if (cmdlets.Count == 0) {
            throw SimpleYaml.Fail(source, map, "'cmdlets' 不能为空");
        }

        return new PsReadOnlyValidationData(
            ToRequiredSet(root, "safe_output_cmdlets", source),
            ToRequiredSet(root, "cwd_changing_cmdlets", source),
            ToRequiredSet(root, "common_parameters", source),
            cmdlets.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
    }

    private static void ReadCmdletProperties(
        YamlMappingNode configMap,
        string cmdletName,
        string source,
        HashSet<string> safeFlags,
        out bool allowAllFlags,
        out bool checkArgLeaks) {
        allowAllFlags = false;
        checkArgLeaks = false;
        foreach (var property in configMap.Children) {
            var key = property.Key is YamlScalarNode keyScalar ? keyScalar.Value : null;
            switch (key) {
                case "safe_flags": {
                    if (property.Value is not YamlSequenceNode sequence) {
                        throw SimpleYaml.Fail(source, property.Value,
                            $"cmdlets.{cmdletName}.safe_flags 必须是序列");
                    }
                    foreach (var child in sequence.Children) {
                        if (child is not YamlScalarNode flagScalar || string.IsNullOrWhiteSpace(flagScalar.Value)) {
                            throw SimpleYaml.Fail(source, child,
                                $"cmdlets.{cmdletName}.safe_flags 的元素必须是非空标量");
                        }
                        if (!safeFlags.Add(flagScalar.Value)) {
                            throw SimpleYaml.Fail(source, child,
                                $"cmdlets.{cmdletName}.safe_flags 元素 '{flagScalar.Value}' 重复");
                        }
                    }
                    break;
                }
                case "allow_all_flags":
                    allowAllFlags = ParseBool(property.Value, source, $"cmdlets.{cmdletName}.allow_all_flags");
                    break;
                case "check_arg_leaks":
                    checkArgLeaks = ParseBool(property.Value, source, $"cmdlets.{cmdletName}.check_arg_leaks");
                    break;
                default:
                    throw SimpleYaml.Fail(source, property.Key,
                        $"cmdlets.{cmdletName} 存在未知字段 '{key}'（只允许 safe_flags / allow_all_flags / check_arg_leaks）");
            }
        }
    }

    private static bool ParseBool(YamlNode node, string source, string path) {
        if (node is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value)) {
            throw SimpleYaml.Fail(source, node, $"{path} 必须是 true / false");
        }
        return bool.TryParse(scalar.Value, out var value)
            ? value
            : throw SimpleYaml.Fail(source, node, $"{path} 必须是 true / false，实际为 '{scalar.Value}'");
    }

    private static FrozenSet<string> ToRequiredSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }
        return values.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static PsReadOnlyValidationData Load() {
        var assembly = typeof(PsReadOnlyValidationData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
