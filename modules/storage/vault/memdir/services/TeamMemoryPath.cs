namespace Core.Memdir;

/// <summary>
/// 团队内存路径
/// </summary>
public sealed record TeamMemoryPath {
    /// <summary>
    /// 团队ID
    /// </summary>
    public required string TeamId { get; init; }

    /// <summary>
    /// 内存路径
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// 是否共享
    /// </summary>
    public bool IsShared { get; init; }

    /// <summary>
    /// 允许访问的代理
    /// </summary>
    public IReadOnlyList<string> AllowedAgents { get; init; } = Array.Empty<string>();

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
}
