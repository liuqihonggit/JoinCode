namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 沙箱实体 — 派生自 Entity，沙箱生命周期管理
/// </summary>
public sealed class SandboxEntity : Entity {
    /// <summary>获取或设置沙箱工作目录。</summary>
    public string? WorkingDirectory { get; init; }
    /// <summary>获取或设置沙箱执行状态。</summary>
    public TaskExecutionStatus Status { get; set; } = TaskExecutionStatus.Pending;

    /// <summary>获取沙箱实体注册表。</summary>
    public static SandboxEntityRegistry Registry { get; } = new();

    /// <summary>
    /// 构造沙箱实体。
    /// </summary>
    /// <param name="workingDirectory">工作目录。</param>
    /// <param name="displayName">显示名称。</param>
    /// <param name="sessionId">会话 ID。</param>
    public SandboxEntity(string? workingDirectory = null, string? displayName = null, ObjectId sessionId = default)
        : base(ObjectType.Sandbox, sessionId, displayName ?? workingDirectory) {
        WorkingDirectory = workingDirectory;
        Registry.Add(ObjectId, this);
    }

    /// <summary>释放资源。</summary>
    public override void Dispose() {
        Registry.Remove(ObjectId);
        base.Dispose();
    }
}
