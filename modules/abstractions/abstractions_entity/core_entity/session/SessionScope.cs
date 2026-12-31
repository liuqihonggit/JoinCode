namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 会话作用域 — 每个会话是一个独立世界，所有 Entity 不跨会话
/// 内部结构: map&lt;ObjectId, Entity&gt; 实际存储 + map&lt;ObjectType, HashSet&lt;ObjectId&gt;&gt; 类型分桶索引
/// 会话 Dispose 时清理其所有 Entity
/// </summary>
public sealed class SessionScope : IAsyncDisposable {
    private volatile ImmutableHamT<ObjectId, Entity> _entities = ImmutableHamT<ObjectId, Entity>.Empty;
    private volatile ImmutableHamT<ObjectType, ImmutableHamTSet<ObjectId>> _typeIndex = ImmutableHamT<ObjectType, ImmutableHamTSet<ObjectId>>.Empty;
    private volatile bool _disposed;
    private int _disposeFailures;

    /// <summary>此作用域的会话 ObjectId</summary>
    public ObjectId SessionId { get; }

    /// <summary>会话级缓存 — 缓存项派生 Entity, 纳入回收体系</summary>
    public ISessionCache Cache { get; }

    /// <summary>当前注册的 Entity 总数</summary>
    public int Count => _entities.Count;

    /// <summary>是否已释放</summary>
    public bool IsDisposed => _disposed;

    /// <summary>Dispose 期间失败的 Entity 数量 — 诊断用，0 表示全部成功</summary>
    public int DisposeFailures => _disposeFailures;

    internal SessionScope(ObjectId sessionId) {
        if (sessionId.IsEmpty)
            throw new ArgumentException("SessionId 不能为空", nameof(sessionId));
        SessionId = sessionId;
        Cache = new SessionCache(sessionId);
    }

    /// <summary>
    /// 注册 Entity 到此会话作用域 — 已存在则不覆盖
    /// 手写 CAS 循环替代 ImmutableInterlocked.Update(volatile 字段触发 CS0420)
    /// </summary>
    public void Register(Entity entity) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(entity);
        var added = false;
        while (true) {
            var current = _entities;
            if (current.TryGetValue(entity.ObjectId, out var existing)) {
                if (ReferenceEquals(existing, entity)) return;
                throw new InvalidOperationException(
                    $"会话作用域中 ObjectId 已被其他对象占用: {entity.ObjectId} (existing={existing.GetType().Name}, new={entity.GetType().Name})");
            }
            var updated = current.Add(entity.ObjectId, entity);
            if (Interlocked.CompareExchange(ref _entities, updated, current) == current) { added = true; break; }
        }
        if (added) AddToTypeIndex(entity);
    }

    /// <summary>
    /// 注销 Entity — 不校验实例身份，返回是否移除成功
    /// 手写 CAS 循环替代 ImmutableInterlocked.Update(volatile 字段触发 CS0420)
    /// </summary>
    public bool Unregister(ObjectId entityId) => UnregisterCore(entityId, expected: null);

    /// <summary>注销 Entity — 仅当作用域中仍是 expected 实例时才移除。</summary>
    public bool Unregister(ObjectId entityId, Entity expected) {
        ArgumentNullException.ThrowIfNull(expected);
        return _entities.TryGetValue(entityId, out var current) && ReferenceEquals(current, expected)
            && UnregisterCore(entityId, expected);
    }

    private bool UnregisterCore(ObjectId entityId, Entity? expected) {
        Entity? removed = null;
        while (true) {
            var current = _entities;
            if (!current.TryGetValue(entityId, out var currentEntity)) break;
            if (expected is not null && !ReferenceEquals(currentEntity, expected)) break;
            var updated = current.Remove(entityId);
            if (Interlocked.CompareExchange(ref _entities, updated, current) == current) { removed = currentEntity; break; }
        }
        if (removed is null) return false;
        RemoveFromTypeIndex(removed);
        return true;
    }

    /// <summary>
    /// 跳转获取 — 插件通过 (sessionId, entityId) 获取强类型 Entity
    /// AOT 友好，无反射，类型不匹配返回 null
    /// </summary>
    public T? Resolve<T>(ObjectId entityId) where T : Entity
        => _entities.TryGetValue(entityId, out var e) && e is T typed ? typed : null;

    /// <summary>
    /// 尝试获取 — 不转换类型
    /// </summary>
    public bool TryGet(ObjectId entityId, [NotNullWhen(true)] out Entity? entity)
        => _entities.TryGetValue(entityId, out entity);

    /// <summary>是否包含指定 Entity</summary>
    public bool Contains(ObjectId entityId) => _entities.ContainsKey(entityId);

    /// <summary>获取此会话所有 Entity 的快照拷贝</summary>
    public Entity[] GetAll() => _entities.Values.ToArray();

    /// <summary>
    /// 按 ObjectType 分桶获取 — O(1) 索引查找，对应注册工厂 map(ObjectType -&gt; HashSet of ObjectId)
    /// </summary>
    public IEnumerable<Entity> GetAll(ObjectType type) {
        if (!_typeIndex.TryGetValue(type, out var ids)) yield break;
        var snapshot = _entities;
        foreach (var id in ids) {
            if (snapshot.TryGetValue(id, out var e))
                yield return e;
        }
    }

    /// <summary>
    /// 按 CLR 类型获取所有 — 遍历过滤，调用方友好
    /// </summary>
    public IReadOnlyList<T> GetAll<T>() where T : Entity {
        var result = new List<T>();
        foreach (var entity in _entities.Values) {
            if (entity is T typed)
                result.Add(typed);
        }
        return result;
    }

    /// <summary>
    /// 异步释放此会话作用域 — DisposeAsync 所有注册的 Entity，清空索引
    /// 单个 Entity DisposeAsync 失败不中断其他 Entity 清理，失败计数记录到 DisposeFailures
    /// 手写 CAS 循环替代 Interlocked.Exchange(volatile 字段触发 CS0420)
    /// </summary>
    public async ValueTask DisposeAsync() {
        if (_disposed) return;
        _disposed = true;

        await Cache.ClearAsync().ConfigureAwait(false);

        foreach (var entity in _entities.Values) {
            try { await entity.DisposeAsync().ConfigureAwait(false); } catch (Exception) { Interlocked.Increment(ref _disposeFailures); }
        }

        _entities = ImmutableHamT<ObjectId, Entity>.Empty;
        while (true) {
            var current = _typeIndex;
            if (Interlocked.CompareExchange(ref _typeIndex, ImmutableHamT<ObjectType, ImmutableHamTSet<ObjectId>>.Empty, current) == current) break;
        }
    }

    private void AddToTypeIndex(Entity entity) {
        var type = entity.ObjectId.Type;
        var id = entity.ObjectId;
        while (true) {
            var current = _typeIndex;
            var set = current.GetValueOrDefault(type, ImmutableHamTSet<ObjectId>.Empty);
            var updated = current.SetItem(type, set.Add(id));
            if (Interlocked.CompareExchange(ref _typeIndex, updated, current) == current) break;
        }
    }

    private void RemoveFromTypeIndex(Entity entity) {
        var type = entity.ObjectId.Type;
        var id = entity.ObjectId;
        while (true) {
            var current = _typeIndex;
            if (!current.TryGetValue(type, out var set)) break;
            var next = set.Remove(id);
            var updated = next.IsEmpty ? current.Remove(type) : current.SetItem(type, next);
            if (Interlocked.CompareExchange(ref _typeIndex, updated, current) == current) break;
        }
    }
}
