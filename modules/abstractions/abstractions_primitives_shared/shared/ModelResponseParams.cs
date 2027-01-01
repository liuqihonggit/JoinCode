namespace JoinCode.Abstractions.LLM;

/// <summary>
/// 回复详略程度 — 对齐 OpenAI verbosity 参数（low/medium/high）。
/// </summary>
public enum VerbosityLevel {
    [EnumValue("low")] Low,
    [EnumValue("medium")] Medium,
    [EnumValue("high")] High
}

/// <summary>VerbosityLevel 解析 — 忽略大小写与首尾空白，未知值返回 null。</summary>
public static class VerbosityLevelHelper {
    /// <summary>解析 verbosity 字符串。</summary>
    /// <param name="value">原始值（如 low/medium/high）。</param>
    /// <returns>解析结果；无效或为空时返回 null。</returns>
    public static VerbosityLevel? Parse(string? value) => value?.Trim().ToLowerInvariant() switch {
        "low" => VerbosityLevel.Low,
        "medium" => VerbosityLevel.Medium,
        "high" => VerbosityLevel.High,
        _ => null
    };
}

/// <summary>
/// 推理摘要详略 — 对齐 OpenAI Responses API reasoning.summary 与 Codex --reasoning-summary。
/// </summary>
public enum ReasoningSummaryMode {
    [EnumValue("auto")] Auto,
    [EnumValue("concise")] Concise,
    [EnumValue("detailed")] Detailed,
    [EnumValue("none")] None
}

/// <summary>ReasoningSummaryMode 解析 — 忽略大小写与首尾空白，未知值返回 null。</summary>
public static class ReasoningSummaryHelper {
    /// <summary>解析 reasoning summary 字符串。</summary>
    /// <param name="value">原始值（auto/concise/detailed/none）。</param>
    /// <returns>解析结果；无效或为空时返回 null。</returns>
    public static ReasoningSummaryMode? Parse(string? value) => value?.Trim().ToLowerInvariant() switch {
        "auto" => ReasoningSummaryMode.Auto,
        "concise" => ReasoningSummaryMode.Concise,
        "detailed" => ReasoningSummaryMode.Detailed,
        "none" => ReasoningSummaryMode.None,
        _ => null
    };
}
