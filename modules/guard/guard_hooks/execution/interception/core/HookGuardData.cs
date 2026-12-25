namespace Core.Hooks.Execution.Interception;

/// <summary>
/// guard hooks 规则数据 — 从内嵌 <c>resources/guard/hook_guards.yml</c> 读取（VPN 检测进程名、重定向设备白名单）。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败或清单为空即抛错（fail-closed）。</para>
/// </summary>
public sealed class HookGuardData {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.Guard.hook_guards.yml";

    private const string VpnProcessNamesKey = "vpn_process_names";
    private const string SafeRedirectTargetsKey = "safe_redirect_targets";
    private const string BeeForbiddenBuildVerbsKey = "bee_forbidden_build_verbs";

    private static readonly Lazy<HookGuardData> SharedLazy =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private HookGuardData(
        FrozenSet<string> vpnProcessNames,
        FrozenSet<string> safeRedirectTargets,
        FrozenSet<string> beeForbiddenBuildVerbs) {
        VpnProcessNames = vpnProcessNames;
        SafeRedirectTargets = safeRedirectTargets;
        BeeForbiddenBuildVerbs = beeForbiddenBuildVerbs;
    }

    /// <summary>内嵌默认数据。</summary>
    public static HookGuardData Default => SharedLazy.Value;

    /// <summary>VPN 检测进程名（大小写不敏感）。</summary>
    public FrozenSet<string> VpnProcessNames { get; }

    /// <summary>重定向白名单中的标准设备目标（大小写不敏感）。</summary>
    public FrozenSet<string> SafeRedirectTargets { get; }

    /// <summary>蜜蜂禁止的非 .NET 构建/测试动词短语（小写归一，如 <c>npm run build</c>）。</summary>
    public FrozenSet<string> BeeForbiddenBuildVerbs { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    public static HookGuardData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new HookGuardData(
            RequireSet(root, VpnProcessNamesKey, source),
            RequireSet(root, SafeRedirectTargetsKey, source),
            RequireSet(root, BeeForbiddenBuildVerbsKey, source));
    }

    private static FrozenSet<string> RequireSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"字段 '{key}' 不能为空");
        }
        return values.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static HookGuardData Load() {
        var assembly = typeof(HookGuardData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Hooks.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
