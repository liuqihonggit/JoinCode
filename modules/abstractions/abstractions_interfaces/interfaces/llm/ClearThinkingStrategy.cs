namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// 清除 thinking 块策略 — 对齐 TS clear_thinking_20251015
/// 让 API 在服务端自动清除旧的 thinking 块
/// </summary>
public sealed class ClearThinkingStrategy : ContextEditStrategy {
    public override string Type => "clear_thinking_20251015";

    /// <summary>
    /// 保留策略 — "all" 保留全部, 或指定保留最近 N 个 thinking turn
    /// </summary>
    public required object Keep { get; init; }
}
