namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具注销事件参数
/// </summary>
public class ToolUnregisteredEventArgs : EventArgs {
    /// <summary>获取工具名称。</summary>
    public required ToolName ToolName { get; init; }
}
