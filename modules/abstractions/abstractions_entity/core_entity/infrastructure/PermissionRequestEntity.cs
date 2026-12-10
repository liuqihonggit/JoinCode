namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 权限请求实体 — 派生自 Entity，权限请求等待/回调
/// </summary>
public sealed class PermissionRequestEntity : Entity {
    /// <summary>获取或设置工具名称。</summary>
    public string? ToolName { get; init; }
    /// <summary>获取或设置请求的操作。</summary>
    public string? RequestedAction { get; init; }
    /// <summary>获取或设置权限请求状态。</summary>
    public TaskExecutionStatus Status { get; set; } = TaskExecutionStatus.Pending;

    /// <summary>获取权限请求实体注册表。</summary>
    public static PermissionRequestEntityRegistry Registry { get; } = new();

    /// <summary>
    /// 构造权限请求实体。
    /// </summary>
    /// <param name="toolName">工具名称。</param>
    /// <param name="requestedAction">请求的操作。</param>
    /// <param name="displayName">显示名称。</param>
    /// <param name="sessionId">会话 ID。</param>
    public PermissionRequestEntity(string? toolName = null, string? requestedAction = null, string? displayName = null, ObjectId sessionId = default)
        : base(ObjectType.Request, sessionId, displayName ?? toolName) {
        ToolName = toolName;
        RequestedAction = requestedAction;
        Registry.Add(ObjectId, this);
    }

    /// <summary>释放资源。</summary>
    public override void Dispose() {
        Registry.Remove(ObjectId);
        base.Dispose();
    }
}
