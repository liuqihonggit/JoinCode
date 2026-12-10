namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// Token 阈值 — 至少清除的 token 数
/// </summary>
public sealed class ContextTokenThreshold {
    /// <summary>获取阈值类型。</summary>
    public required string Type { get; init; }
    /// <summary>获取阈值数量。</summary>
    public required int Value { get; init; }
}
