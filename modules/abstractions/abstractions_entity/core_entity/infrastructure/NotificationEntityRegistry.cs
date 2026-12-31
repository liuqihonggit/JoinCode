namespace JoinCode.Abstractions.Entity;

/// <summary>通知实体查询视图 — 从统一身份映射读取，不重复保存对象字典。</summary>
public sealed class NotificationEntityRegistry : EntityRegistryView<NotificationEntity> {
    /// <summary>状态转换 — 更新 NotificationEntity.IsRead。</summary>
    public void TransitionIsRead(ObjectId id, bool newIsRead) {
        var entity = Get(id);
        if (entity is null) return;
        entity.IsRead = newIsRead;
    }

    /// <summary>获取所有未读通知。</summary>
    public IEnumerable<NotificationEntity> GetUnread() => Where(n => !n.IsRead);
}
