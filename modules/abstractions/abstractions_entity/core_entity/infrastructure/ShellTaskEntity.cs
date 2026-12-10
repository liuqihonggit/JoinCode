namespace JoinCode.Abstractions.Entity;

/// <summary>
/// Shell后台任务实体 — 派生自 Entity，Shell后台任务管理
/// </summary>
public sealed class ShellTaskEntity : Entity {
    /// <summary>获取或设置 Shell 命令。</summary>
    public string? Command { get; init; }
    /// <summary>获取或设置任务执行状态。</summary>
    public TaskExecutionStatus Status { get; set; } = TaskExecutionStatus.Pending;
    /// <summary>获取或设置命令输出内容。</summary>
    public string? Output { get; set; }
    /// <summary>获取或设置错误信息。</summary>
    public string? ErrorMessage { get; set; }
    /// <summary>获取或设置进程退出码。</summary>
    public int? ExitCode { get; set; }

    /// <summary>获取 Shell 任务实体注册表。</summary>
    public static ShellTaskEntityRegistry Registry { get; } = new();

    /// <summary>
    /// 构造 Shell 后台任务实体。
    /// </summary>
    /// <param name="command">Shell 命令。</param>
    /// <param name="displayName">显示名称。</param>
    /// <param name="sessionId">会话 ID。</param>
    public ShellTaskEntity(string? command = null, string? displayName = null, ObjectId sessionId = default)
        : base(ObjectType.ShellCommand, sessionId, displayName ?? command) {
        Command = command;
        Registry.Add(ObjectId, this);
    }

    /// <summary>释放资源。</summary>
    public override void Dispose() {
        Registry.Remove(ObjectId);
        base.Dispose();
    }
}
