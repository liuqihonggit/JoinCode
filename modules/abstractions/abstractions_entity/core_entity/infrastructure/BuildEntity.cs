namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 构建实体 — 派生自 Entity，编译队列管理
/// </summary>
public sealed class BuildEntity : Entity {
    /// <summary>获取或设置项目路径。</summary>
    public string? ProjectPath { get; init; }
    /// <summary>获取或设置构建配置（如 Debug/Release）。</summary>
    public string? Configuration { get; init; }
    /// <summary>获取或设置构建执行状态。</summary>
    public TaskExecutionStatus Status { get; set; } = TaskExecutionStatus.Pending;
    /// <summary>获取或设置构建输出内容。</summary>
    public string? Output { get; set; }
    /// <summary>获取或设置构建错误信息。</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>获取构建实体注册表。</summary>
    public static BuildEntityRegistry Registry { get; } = new();

    /// <summary>
    /// 构建构建实体。
    /// </summary>
    /// <param name="projectPath">项目路径。</param>
    /// <param name="configuration">构建配置。</param>
    /// <param name="displayName">显示名称。</param>
    /// <param name="sessionId">会话 ID。</param>
    public BuildEntity(string? projectPath = null, string? configuration = null, string? displayName = null, ObjectId sessionId = default)
        : base(ObjectType.Build, sessionId, displayName ?? projectPath) {
        ProjectPath = projectPath;
        Configuration = configuration;
        Registry.Add(ObjectId, this);
    }

    /// <summary>释放资源。</summary>
    public override void Dispose() {
        Registry.Remove(ObjectId);
        base.Dispose();
    }
}
