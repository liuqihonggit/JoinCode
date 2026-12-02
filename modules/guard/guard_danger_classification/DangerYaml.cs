namespace Core.Security.DangerClassification;

/// <summary>
/// 危险规则 yml 的枚举解析助手 — <see cref="DangerCommandData"/> 与 <see cref="DangerRuleData"/> 共用。
/// <para>
/// yml 里写 snake_case（如 <c>file_deletion</c>），这里去掉下划线后按大小写不敏感解析；
/// 未知值直接失败，避免拼错的规则被静默忽略。
/// </para>
/// </summary>
internal static class DangerYaml {
    /// <summary>把 yml 的 snake_case 枚举名解析为强类型枚举，未知值直接失败。</summary>
    /// <typeparam name="TEnum">目标枚举。</typeparam>
    /// <param name="value">yml 中的原文。</param>
    /// <param name="field">字段名，用于错误信息。</param>
    /// <param name="source">来源标识，用于错误信息。</param>
    /// <param name="node">出错位置对应的节点。</param>
    /// <returns>解析后的枚举值。</returns>
    public static TEnum ParseEnum<TEnum>(string value, string field, string source, YamlNode node)
        where TEnum : struct, Enum {
        var token = value.Replace("_", string.Empty);
        if (token.Length == 0 || char.IsDigit(token[0]) ||
            !Enum.TryParse<TEnum>(token, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed)) {
            throw SimpleYaml.Fail(source, node, $"字段 '{field}' 取值非法：'{value}'");
        }
        return parsed;
    }
}
