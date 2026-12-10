namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 通知实体 — 派生自 Entity，通知队列管理
/// </summary>
public sealed class NotificationEntity : Entity {
    /// <summary>获取或设置通知消息内容。</summary>
    public string? Message { get; init; }
    /// <summary>获取或设置通知分类。</summary>
    public string? Category { get; init; }
    /// <summary>获取或设置通知是否已读。</summary>
    public bool IsRead { get; set; }

    /// <summary>获取通知实体注册表。</summary>
    public static NotificationEntityRegistry Registry { get; } = new();

    /// <summary>
    /// 构造通知实体。
    /// </summary>
    /// <param name="message">通知消息内容。</param>
    /// <param name="category">通知分类。</param>
    /// <param name="displayName">显示名称。</param>
    /// <param name="sessionId">会话 ID。</param>
    public NotificationEntity(string? message = null, string? category = null, string? displayName = null, ObjectId sessionId = default)
        : base(ObjectType.Notification, sessionId, displayName ?? message) {
        Message = message;
        Category = category;
        Registry.Add(ObjectId, this);
    }

    /// <summary>释放资源。</summary>
    public override void Dispose() {
        Registry.Remove(ObjectId);
        base.Dispose();
    }
}
