namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 扫描到的工具信息
/// </summary>
public sealed class ScannedTool {
    /// <summary>获取工具名称。</summary>
    public required string Name { get; init; }
    /// <summary>获取工具描述。</summary>
    public required string Description { get; init; }
    /// <summary>获取输入参数模式。</summary>
    public required ToolSchema InputSchema { get; init; }
    /// <summary>获取工具处理器。</summary>
    public required ToolHandler Handler { get; init; }
}
