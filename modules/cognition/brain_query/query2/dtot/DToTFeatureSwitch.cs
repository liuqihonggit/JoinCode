namespace Core.Query.DToT;

/// <summary>
/// D-ToT 开关判定 — 三态：未设置=启用，1/true/yes/on=启用，0/false/no/off=禁用。
/// <para>
/// 开关名唯一真相源是 <see cref="JccEnvVar.DToTEnabled"/>；非法值按「启用」处理（fail-open）。
/// </para>
/// </summary>
internal static class DToTFeatureSwitch {
    /// <summary>读取 <c>JCC_DTOT</c> 判定是否启用。</summary>
    /// <returns>启用时返回 <see langword="true"/>。</returns>
    public static bool IsEnabled() {
        var raw = Environment.GetEnvironmentVariable(JccEnvVar.DToTEnabled.ToValue());
        if (string.IsNullOrWhiteSpace(raw)) {
            return true;
        }

        return raw.Trim().ToLowerInvariant() switch {
            "0" or "false" or "no" or "off" => false,
            _ => true,
        };
    }
}
