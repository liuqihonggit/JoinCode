namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 代理类型信息
/// </summary>
public sealed record AgentTypeInfo {
    /// <summary>获取代理类型名称。</summary>
    public required string Name { get; init; }
    /// <summary>获取代理类型描述。</summary>
    public required string Description { get; init; }
    /// <summary>获取可用工具列表。</summary>
    public List<string>? AvailableTools { get; init; }
}
