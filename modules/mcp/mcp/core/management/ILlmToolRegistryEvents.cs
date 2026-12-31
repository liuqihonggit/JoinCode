namespace McpToolRegistry;

/// <summary>
/// 工具注册事件参数
/// </summary>
public sealed class ToolRegisteredEventArgs : EventArgs {
    /// <summary>工具名称</summary>
    public required ToolName ToolName { get; init; }

    /// <summary>工具描述</summary>
    public required string Description { get; init; }

    /// <summary>注册时间(UTC)</summary>
    public DateTime RegisteredAt { get; } = DateTime.UtcNow;
}

/// <summary>
/// 工具注销事件参数
/// </summary>
public sealed class ToolUnregisteredEventArgs : EventArgs {
    /// <summary>工具名称</summary>
    public required ToolName ToolName { get; init; }

    /// <summary>注销时间(UTC)</summary>
    public DateTime UnregisteredAt { get; } = DateTime.UtcNow;
}