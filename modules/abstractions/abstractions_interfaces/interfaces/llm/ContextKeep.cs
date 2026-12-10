namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// 保留策略 — 工具使用记录数
/// </summary>
public sealed class ContextKeep {
    /// <summary>获取保留类型。</summary>
    public required string Type { get; init; }
    /// <summary>获取保留数量。</summary>
    public required int Value { get; init; }
}
