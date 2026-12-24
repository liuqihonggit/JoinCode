namespace Core.Utils;

/// <summary>编译结果。</summary>
public sealed record GlobalBuildResult {
    /// <summary>对应请求标识。</summary>
    public required RequestId RequestId { get; init; }

    /// <summary>是否成功。</summary>
    public required bool Success { get; init; }

    /// <summary>编译输出（stdout+stderr）。</summary>
    public required string Output { get; init; }

    /// <summary>编译耗时。</summary>
    public required TimeSpan Duration { get; init; }

    /// <summary>完成时间戳。</summary>
    public DateTimeOffset CompletedAt { get; init; } = DateTimeOffset.UtcNow;
}
