namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// 上下文编辑策略 — 对齐 TS ContextEditStrategy
/// 联合类型: ClearToolUses 或 ClearThinking
/// </summary>
public abstract class ContextEditStrategy {
    /// <summary>
    /// 策略类型标识
    /// </summary>
    public abstract string Type { get; }
}
