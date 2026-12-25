namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 代理执行结果
/// </summary>
public sealed record AgentResult {
    /// <summary>获取代理标识。</summary>
    public required AgentId AgentId { get; init; }
    /// <summary>获取是否成功。</summary>
    public required bool Success { get; init; }
    /// <summary>获取代理输出。</summary>
    public required string Output { get; init; }
    /// <summary>获取错误信息。</summary>
    public string? Error { get; init; }
    /// <summary>获取本次执行的 Token 消耗总量。</summary>
    public int TokensUsed { get; init; }
}
