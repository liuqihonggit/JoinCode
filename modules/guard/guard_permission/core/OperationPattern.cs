namespace Core.Configuration;

/// <summary>
/// 操作模式定义
/// </summary>
public sealed record OperationPattern {
    /// <summary>规则值（模式）</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>规则描述</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// 匹配模式（兼容旧配置，委托到 Value）
    /// </summary>
    public string Pattern { get => Value; init => Value = value; }

    /// <summary>
    /// 匹配类型
    /// </summary>
    public PatternType PatternType { get; init; } = PatternType.Contains;
}
