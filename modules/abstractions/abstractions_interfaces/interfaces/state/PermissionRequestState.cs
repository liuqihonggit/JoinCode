namespace JoinCode.Abstractions.State;

/// <summary>
/// 权限请求状态
/// </summary>
public sealed record PermissionRequestState {
    /// <summary>
    /// 请求 ID
    /// </summary>
    public string RequestId { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// 工具名称
    /// </summary>
    public string ToolName { get; init; } = string.Empty;

    /// <summary>
    /// 请求描述
    /// </summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// 请求状态
    /// </summary>
    public PermissionRequestStatus Status { get; init; } = PermissionRequestStatus.Pending;
}
