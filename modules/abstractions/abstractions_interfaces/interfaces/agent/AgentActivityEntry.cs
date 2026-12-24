namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 子代理活动条目 — 引擎层活动历史的单条记录，供 GUI 展示子代理实时输出流
/// </summary>
public sealed record AgentActivityEntry {
    /// <summary>获取时间戳。</summary>
    public required DateTime Timestamp { get; init; }
    /// <summary>获取活动类型。</summary>
    public required AgentActivityType Type { get; init; }
    /// <summary>获取活动文本（工具名/内容摘要/思考摘要）。</summary>
    public required string Text { get; init; }
    /// <summary>获取图标符号（▶/🔧/💡/✓/✗ 等，供 UI 直接绑定）。</summary>
    public string? Glyph { get; init; }
    /// <summary>获取工具调用标识（仅 ToolCallStart/ToolCallEnd 有值）。</summary>
    public ToolCallId? ToolCallId { get; init; }
    /// <summary>获取工具名称（仅 ToolCallStart/ToolCallEnd/ToolProgress 有值）。</summary>
    public string? ToolName { get; init; }
    /// <summary>获取是否为错误（ToolCallEnd 时标记工具失败）。</summary>
    public bool IsError { get; init; }
}
