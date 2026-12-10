namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// 清除工具使用记录策略 — 对齐 TS clear_tool_uses_20250919
/// 让 API 在服务端自动清除旧工具结果，不破坏 prompt cache
/// </summary>
public sealed class ClearToolUsesStrategy : ContextEditStrategy {
    public override string Type => "clear_tool_uses_20250919";

    /// <summary>
    /// 触发条件 — 输入 token 阈值
    /// </summary>
    public ContextTrigger? Trigger { get; init; }

    /// <summary>
    /// 保留最近 N 个工具使用记录
    /// </summary>
    public ContextKeep? Keep { get; init; }

    /// <summary>
    /// 清除哪些工具的输入内容 — true=全部, string[]=指定工具名
    /// </summary>
    public object? ClearToolInputs { get; init; }

    /// <summary>
    /// 排除的工具名列表 — 这些工具的使用记录不会被清除
    /// </summary>
    public IReadOnlyList<string> ExcludeTools { get; init; } = [];

    /// <summary>
    /// 至少清除的 token 数
    /// </summary>
    public ContextTokenThreshold? ClearAtLeast { get; init; }
}
