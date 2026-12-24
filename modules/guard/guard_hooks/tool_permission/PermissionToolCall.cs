namespace Core.Hooks.ToolPermission;

/// <summary>
/// 权限工具调用标识 — 聚合工具名称、参数、消息ID和工具使用ID
/// </summary>
public sealed record PermissionToolCall {
    /// <summary>
    /// 工具名称
    /// </summary>
    public required string ToolName { get; init; }

    /// <summary>
    /// 工具输入参数
    /// </summary>
    public required Dictionary<string, JsonElement> Input { get; init; }

    /// <summary>
    /// 消息ID
    /// </summary>
    public required MessageId MessageId { get; init; }

    /// <summary>
    /// 工具使用ID
    /// </summary>
    public required ToolUseId ToolUseId { get; init; }
}
