namespace Core.Configuration;

/// <summary>
/// 危险命令模式
/// </summary>
public sealed record DangerousCommandPattern {
    /// <summary>规则值（命令模式）</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>规则描述</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// 匹配模式（兼容旧配置，委托到 Value）
    /// </summary>
    public string Pattern { get => Value; init => Value = value; }
}
