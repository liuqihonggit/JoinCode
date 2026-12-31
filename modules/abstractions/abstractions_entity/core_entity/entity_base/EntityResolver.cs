namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 实体统一解析入口 — 全局按 <see cref="ObjectId"/> 解析委托 <see cref="ObjectIdManager"/>，
/// 会话隔离解析委托 <see cref="SessionRouter"/>，不持有任何新映射或平行注册表。
/// </summary>
public static class EntityResolver {
    /// <summary>按 <see cref="ObjectId"/> 全局解析实体，类型不匹配返回 null。</summary>
    public static T? Resolve<T>(ObjectId id) where T : Entity => ObjectIdManager.Get<T>(id);

    /// <summary>按 <see cref="ObjectId"/> 全局尝试解析实体。</summary>
    public static bool TryResolve<T>(
        ObjectId id,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? entity) where T : Entity {
        entity = ObjectIdManager.Get<T>(id);
        return entity is not null;
    }

    /// <summary>按 <see cref="ObjectId"/> 解析不限定 CLR 类型的实体。</summary>
    public static Entity? ResolveEntity(ObjectId id)
        => ObjectIdManager.TryGet(id, out var obj) ? obj as Entity : null;

    /// <summary>在指定会话作用域内按 <see cref="ObjectId"/> 解析实体，跨会话隔离。</summary>
    public static T? ResolveInSession<T>(ObjectId sessionId, ObjectId id) where T : Entity
        => SessionRouter.Resolve<T>(sessionId, id);

    /// <summary>在指定会话作用域内按 <see cref="ObjectId"/> 尝试解析实体。</summary>
    public static bool TryResolveInSession<T>(
        ObjectId sessionId,
        ObjectId id,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? entity) where T : Entity {
        entity = SessionRouter.Resolve<T>(sessionId, id);
        return entity is not null;
    }

    /// <summary>获取当前所有指定类型的实体 — 业务代码遍历实体的唯一入口。</summary>
    public static IReadOnlyList<T> GetAll<T>() where T : Entity => ObjectIdManager.GetAll<T>();

    /// <summary>当前身份映射中的实体总数 — 诊断与泄漏检测用。</summary>
    public static int Count => ObjectIdManager.Count;

    /// <summary>按 ObjectType 汇总当前注册对象数量 — 诊断与泄漏观测用。</summary>
    public static IReadOnlyDictionary<ObjectType, int> GetTypeCounts() => ObjectIdManager.GetTypeCounts();

    /// <summary>检查指定 <see cref="ObjectId"/> 是否已注册。</summary>
    public static bool IsRegistered(ObjectId id) => ObjectIdManager.IsRegistered(id);

    /// <summary>清空所有身份映射（仅测试与全局重置使用）。</summary>
    public static void Clear() => ObjectIdManager.Clear();

    /// <summary>注册实体 — 统一写入全局对象表与所属会话作用域，供所有 Entity 基类构造路径复用。</summary>
    public static void Register(Entity entity, bool registerToSessionRouter = true) {
        ArgumentNullException.ThrowIfNull(entity);
        ObjectIdManager.Register(entity, entity.ObjectId);
        if (!registerToSessionRouter || entity.SessionId.IsEmpty) return;
        while (true) {
            var scope = SessionRouter.GetOrCreateScope(entity.SessionId, entity.OwnsSessionScope);
            if (scope.TryRegister(entity)) return;
        }
    }

    /// <summary>注销实体 — 统一从所属会话作用域与全局对象表移除；自建空作用域随之回收，返回全局表是否实际移除。</summary>
    public static bool Unregister(Entity entity) {
        ArgumentNullException.ThrowIfNull(entity);
        if (!entity.SessionId.IsEmpty && SessionRouter.TryGetScope(entity.SessionId, out var scope)) {
            scope.Value.Unregister(entity.ObjectId, entity);
            if (scope.Value.IsEphemeral && scope.Value.TryCloseIfEmpty())
                SessionRouter.TryRemoveScope(entity.SessionId, scope.Value.Scope);
        }
        return ObjectIdManager.Unregister(entity.ObjectId, entity);
    }
}
