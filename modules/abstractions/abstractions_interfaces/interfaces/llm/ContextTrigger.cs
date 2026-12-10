namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// 触发条件 — 输入 token 阈值
/// </summary>
public sealed class ContextTrigger {
    /// <summary>获取触发类型。</summary>
    public required string Type { get; init; }
    /// <summary>获取触发阈值。</summary>
    public required int Value { get; init; }
}
