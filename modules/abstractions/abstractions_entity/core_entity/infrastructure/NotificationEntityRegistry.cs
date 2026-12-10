namespace JoinCode.Abstractions.Entity;

public sealed class NotificationEntityRegistry : MapRegistry<ObjectId, NotificationEntity> {
    private readonly SecondaryIndex<ObjectId, NotificationEntity, bool> _byIsRead;

    /// <summary>构造 NotificationEntityRegistry，初始化次级索引</summary>
    public NotificationEntityRegistry() {
        _byIsRead = CreateIndex(n => n.IsRead);
    }

    internal void Add(ObjectId id, NotificationEntity notification) => AddCore(id, notification);
    internal bool Remove(ObjectId id) => RemoveCore(id);

    /// <summary>状态转换 — 更新 NotificationEntity.IsRead 并同步次级索引</summary>
    public void TransitionIsRead(ObjectId id, bool newIsRead) {
        var entity = Get(id);
        if (entity is null) return;
        var oldIsRead = entity.IsRead;
        if (oldIsRead == newIsRead) return;
        entity.IsRead = newIsRead;
        Reindex(_byIsRead, id, oldIsRead, newIsRead);
    }

    /// <summary>获取所有未读通知（O(1) 索引查找）。</summary>
    public IEnumerable<NotificationEntity> GetUnread() => _byIsRead.GetValues(false, AsDictionary());
}
