namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具注册事件参数
/// </summary>
public class ToolRegisteredEventArgs : EventArgs {
    /// <summary>获取工具名称。</summary>
    public required ToolName ToolName { get; init; }
    /// <summary>获取工具描述。</summary>
    public required string Description { get; init; }
}
