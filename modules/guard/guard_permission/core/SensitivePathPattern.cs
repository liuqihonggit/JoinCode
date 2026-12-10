namespace Core.Configuration;

/// <summary>
/// 敏感路径模式
/// </summary>
public sealed record SensitivePathPattern {
    /// <summary>规则值（路径）</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>规则描述</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// 路径（兼容旧配置，委托到 Value）
    /// </summary>
    public string Path { get => Value; init => Value = value; }

    /// <summary>
    /// 路径匹配类型
    /// </summary>
    public PathType PathType { get; init; } = PathType.Contains;
}
