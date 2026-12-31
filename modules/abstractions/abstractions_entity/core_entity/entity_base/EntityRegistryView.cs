namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 实体查询视图基类 — 只从 <see cref="EntityResolver"/> 查询对象，不保存任何 ObjectId 到对象的平行映射。
/// 专用 Registry 继承此类提供按状态/属性过滤的只读视图，新增实体不再需要手工 Add/Remove。
/// </summary>
public abstract class EntityRegistryView<TEntity> where TEntity : Entity {
    /// <summary>获取当前视图中的实体总数。</summary>
    public int Count => Query().Count();

    /// <summary>按 ObjectId 解析实体。</summary>
    public TEntity? Get(ObjectId id) {
        var entity = EntityResolver.Resolve<TEntity>(id);
        return entity is not null && Matches(entity) ? entity : null;
    }

    /// <summary>按 ObjectId 尝试解析实体。</summary>
    public bool TryGetValue(ObjectId id, [NotNullWhen(true)] out TEntity? value) {
        value = Get(id);
        return value is not null;
    }

    /// <summary>判断当前视图中是否存在指定 ObjectId 的实体。</summary>
    public bool ContainsKey(ObjectId id) => Get(id) is not null;

    /// <summary>获取当前视图中的所有实体。</summary>
    public IEnumerable<TEntity> GetAll() => Query();

    /// <summary>按条件过滤当前视图中的实体。</summary>
    public IEnumerable<TEntity> Where(Func<TEntity, bool> predicate) => Query().Where(predicate);

    /// <summary>生成当前视图的只读字典快照，键为 ObjectId。</summary>
    public IReadOnlyDictionary<ObjectId, TEntity> AsDictionary()
        => Query().ToDictionary(static e => e.ObjectId);

    /// <summary>清空当前视图中的实体注册（测试与全局重置使用）。</summary>
    public void Clear() {
        foreach (var entity in Query().ToList())
            EntityResolver.Unregister(entity);
    }

    /// <summary>查询当前视图的数据源，子类可收窄类型或过滤范围。</summary>
    protected virtual IEnumerable<TEntity> Query() => EntityResolver.GetAll<TEntity>().Where(Matches);

    /// <summary>判断实体是否属于当前视图，子类可覆盖以收窄范围。</summary>
    protected virtual bool Matches(TEntity entity) => true;
}
