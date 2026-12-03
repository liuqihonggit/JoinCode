namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// bash AST 风险升级检查项数据 — 从内嵌 <c>resources/guard/bash_ast_escalation.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class BashAstEscalationData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.bash_ast_escalation.yml";

    private static readonly Lazy<BashAstEscalationData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private BashAstEscalationData(FrozenSet<BashSecurityCheckId> escalatingChecks) {
        EscalatingChecks = escalatingChecks;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static BashAstEscalationData Default => SharedLazy.Value;

    /// <summary>需要升级为「需要确认」的检查项。</summary>
    internal FrozenSet<BashSecurityCheckId> EscalatingChecks { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static BashAstEscalationData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var values = SimpleYaml.GetScalarList(root, "escalating_checks", source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'escalating_checks'（不允许为空）");
        }

        var checks = new HashSet<BashSecurityCheckId>();
        foreach (var value in values) {
            var check = BashSecurityCheckIdExtensions.FromValue(value)
                ?? throw SimpleYaml.Fail(source, root,
                    $"'escalating_checks' 元素 '{value}' 不是合法的 BashSecurityCheckId 值");
            if (!checks.Add(check)) {
                throw SimpleYaml.Fail(source, root, $"'escalating_checks' 元素 '{value}' 重复");
            }
        }
        return new BashAstEscalationData(checks.ToFrozenSet());
    }

    private static BashAstEscalationData Load() {
        var assembly = typeof(BashAstEscalationData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
