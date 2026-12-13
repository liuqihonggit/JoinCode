namespace AotSafety.Generator.Infrastructure;

/// <summary>
/// 分析器功能开关（ADR 0205 L1）— 解析 <c>build_property.JccAnalyzerFeatures</c>，按分析器组决定是否注册规则。
/// <para>
/// 语义：未设置 / 空 / <c>*</c> = 全部启用（fail-open）；正向项 = 只启用列出的组；
/// <c>-Id</c> = 从启用集合中排除；未知 Id 静默忽略，避免拼错开关名把整个分析器关掉。
/// </para>
/// <para>
/// 与 L0 <c>JccAnalyzers</c>（程序集卸载）和 L2 <c>.editorconfig severity</c>（逐规则档位）分工：
/// 本开关是唯一"关闭即不注册节点动作"的性能开关。
/// </para>
/// </summary>
public sealed class AnalyzerFeatureSwitch {
    private const string All = "*";

    private readonly bool _allEnabled;
    private readonly HashSet<string> _enabled;
    private readonly HashSet<string> _disabled;

    private AnalyzerFeatureSwitch(bool allEnabled, HashSet<string> enabled, HashSet<string> disabled) {
        _allEnabled = allEnabled;
        _enabled = enabled;
        _disabled = disabled;
    }

    /// <summary>全部组启用（默认，fail-open）。</summary>
    public static AnalyzerFeatureSwitch AllEnabled { get; } =
        new(true, new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// 解析开关字符串。分号分隔；<c>-Id</c> 表示排除；<c>*</c> 表示全部。
    /// </summary>
    /// <param name="raw">来自 <c>build_property.JccAnalyzerFeatures</c> 的原始值。</param>
    /// <returns>解析后的开关；空白输入返回 <see cref="AllEnabled"/>。</returns>
    public static AnalyzerFeatureSwitch Parse(string? raw) {
        var value = raw ?? string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return AllEnabled;

        var tokens = value.Split(';');
        if (tokens.Length == 0) return AllEnabled;

        var allEnabled = false;
        var enabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawToken in tokens) {
            var token = rawToken is null ? string.Empty : rawToken.Trim();
            if (token.Length == 0) continue;
            if (token == All) {
                allEnabled = true;
                continue;
            }
            if (token[0] == '-') {
                var id = token.Substring(1).Trim();
                if (id.Length > 0) disabled.Add(id);
                continue;
            }
            enabled.Add(token);
        }

        if (allEnabled && enabled.Count == 0 && disabled.Count == 0) return AllEnabled;
        // 纯排除式（如 "-ClassicPitfalls"）= 全部启用，仅剔除列出的组。
        if (!allEnabled && enabled.Count == 0) allEnabled = true;
        return new AnalyzerFeatureSwitch(allEnabled, enabled, disabled);
    }

    /// <summary>指定分析器组是否启用。</summary>
    /// <param name="analyzerId">分析器组 Id（如 <c>Performance</c>、<c>ClassicPitfalls</c>）。</param>
    /// <returns>启用返回 <see langword="true"/>。</returns>
    public bool IsEnabled(string analyzerId) {
        if (string.IsNullOrWhiteSpace(analyzerId)) return false;
        if (_disabled.Contains(analyzerId)) return false;
        return _allEnabled || _enabled.Contains(analyzerId);
    }
}
