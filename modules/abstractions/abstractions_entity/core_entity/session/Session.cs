namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 会话实体 — 派生自 Entity，与 Agent 同套路
/// 代表运行时会话（区别于 SessionState record，后者是 UI 状态层 DTO）
/// ObjectId + 会话描述 + 创建时间 + 独立注册器 + 静态属性暴露
/// </summary>
public sealed class Session : Entity {
    /// <summary>获取系统提示词。</summary>
    public string? SystemPrompt { get; init; }
    /// <summary>获取或设置当前模型名称。</summary>
    public string? CurrentModel { get; set; }
    /// <summary>获取或设置是否为计划模式。</summary>
    public bool IsPlanMode { get; set; }
    /// <summary>获取或设置当前计划内容。</summary>
    public string? CurrentPlan { get; set; }

    /// <summary>
    /// 全局唯一 Session 注册器 — 静态属性暴露，无需DI
    /// </summary>
    public static SessionRegistry Registry { get; } = new();

    /// <summary>构造 Session 实例。</summary>
    /// <param name="systemPrompt">系统提示词。</param>
    /// <param name="currentModel">当前模型名称。</param>
    /// <param name="displayName">显示名称。</param>
    /// <param name="sessionId">会话标识。</param>
    public Session(
        string? systemPrompt = null,
        string? currentModel = null,
        string? displayName = null,
        ObjectId sessionId = default)
        : base(ObjectType.Session, sessionId, displayName) {
        SystemPrompt = systemPrompt;
        CurrentModel = currentModel;
        LastActivityAt = DateTime.UtcNow;

        Registry.Add(ObjectId, this);
    }

    /// <summary>
    /// 惰性释放 — 持久化服务确认数据全部写入后才调用
    /// </summary>
    public override void Dispose() {
        Registry.Remove(ObjectId);
        base.Dispose();
    }

    /// <summary>
    /// 转换为 SessionState DTO（供 UI 状态层使用）
    /// </summary>
    public SessionState ToSessionState(ImmutableList<ApiMessageState> messages)
        => new() {
            SessionId = global::JoinCode.Abstractions.Ids.SessionId.From(UniqueId),
            SystemPrompt = SystemPrompt ?? string.Empty,
            MessageList = messages,
            StartedAt = CreatedAt,
            LastActivityAt = LastActivityAt,
            CurrentModel = CurrentModel,
            IsPlanMode = IsPlanMode,
            CurrentPlan = CurrentPlan
        };
}