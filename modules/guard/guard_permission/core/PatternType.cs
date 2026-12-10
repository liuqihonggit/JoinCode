namespace Core.Configuration;

/// <summary>
/// 模式匹配类型
/// </summary>
public enum PatternType {
    /// <summary>包含匹配 — 模式出现在目标中即匹配</summary>
    [EnumValue("contains")] Contains,
    /// <summary>前缀匹配 — 目标以模式开头</summary>
    [EnumValue("startsWith")] StartsWith,
    /// <summary>后缀匹配 — 目标以模式结尾</summary>
    [EnumValue("endsWith")] EndsWith,
    /// <summary>精确匹配 — 目标与模式完全相同</summary>
    [EnumValue("exact")] Exact,
    /// <summary>正则匹配 — 使用正则表达式</summary>
    [EnumValue("regex")] Regex
}
