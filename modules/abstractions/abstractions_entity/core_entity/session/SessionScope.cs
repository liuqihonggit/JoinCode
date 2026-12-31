namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 会话作用域 — 每个会话是一个独立世界，所有 Entity 不跨会话
/// 内部只保存 ObjectId 成员集合与 ObjectType 分桶索引；对象实例统一由 <see cref="ObjectIdManager"/> 持有，不在此重复存储。
/// 会话 Dispose 时清理其所有 Entity
/// </summary>
public sealed class SessionScope : IAsyncDisposable {
    private volatile ImmutableHamTSet<ObjectId> _ids = ImmutableHamTSet<ObjectId>.Empty;
    private volatile ImmutableHamT<ObjectType, ImmutableHamTSet<ObjectId>> _typeIndex = ImmutableHamT<ObjectType, ImmutableHamTSet<ObjectId>>.Empty;
    private volatile bool _disposed;
    private int _closed;
    private int _disposeFailures;

    /// <summary>此作用域的会话 ObjectId</summary>
    public ObjectId SessionId { get; }

    /// <summary>会话级缓存 — 缓存项派生 Entity, 纳入回收体系</summary>
    public ISessionCache Cache { get; }

    /// <summary>是否由无显式会话的实体自建的临时作用域 — 空且关闭后由路由移除。</summary>
    internal bool IsEphemeral { get; }

    /// <summary>是否已关闭临时作用域，禁止继续注册成员。</summary>
    internal bool IsClosed => Volatile.Read(ref _closed) != 0;

    /// <summary>当前注册的 Entity 总数</summary>
    public int Count => _ids.Count;

    /// <summary>是否已释放</summary>
    public bool IsDisposed => _disposed;

    /// <summary>Dispose 期间失败的 Entity 数量 — 诊断用，0 表示全部成功</summary>
    public int DisposeFailures => _disposeFailures;

    internal SessionScope(ObjectId sessionId, bool isEphemeral = false) {
        if (sessionId.IsEmpty)
            throw new ArgumentException("SessionId 不能为空", nameof(sessionId));
        SessionId = sessionId;
        IsEphemeral = isEphemeral;
        Cache = new SessionCache(sessionId);
    }

    /// <summary>
    /// 注册 Entity 到此会话作用域 — 成员集合只保存 ObjectId，实例冲突由全局身份映射校验。
    /// 手写 CAS 循环替代 ImmutableInterlocked.Update(volatile 字段触发 CS0420)
    /// </summary>
    public void Register(Entity entity) {
        if (!TryRegister(entity))
            throw new ObjectDisposedException(nameof(SessionScope));
    }

    /// <summary>尝试注册 Entity — 临时作用域已关闭时返回 false，供统一入口重试获取新作用域。</summary>
    internal bool TryRegister(Entity entity) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(entity);
        var id = entity.ObjectId;
        if (EntityResolver.TryResolve<Entity>(id, out var globalEntity) && !ReferenceEquals(globalEntity, entity)) {
            throw new InvalidOperationException(
                $"会话作用域中 ObjectId 已被其他对象占用: {id} (existing={globalEntity.GetType().Name}, new={entity.GetType().Name})");
        }
        while (true) {
            if (IsClosed) return false;
            var current = _ids;
            if (current.Contains(id)) return true;
            var updated = current.Add(id);
            if (Interlocked.CompareExchange(ref _ids, updated, current) != current) continue;
            if (IsClosed) {
                UnregisterCore(id);
                return false;
            }
            AddToTypeIndex(id);
            return true;
        }
    }

    /// <summary>若当前无成员则关闭作用域，阻止并发注册；成功返回 true 由路由移除条目。</summary>
    internal bool TryCloseIfEmpty() {
        if (_ids.Count != 0) return false;
        return Interlocked.CompareExchange(ref _closed, 1, 0) == 0;
    }

    /// <summary>
    /// 注销 Entity — 不校验实例身份，返回是否移除成功
    /// 手写 CAS 循环替代 ImmutableInterlocked.Update(volatile 字段触发 CS0420)
    /// </summary>
    public bool Unregister(ObjectId entityId) => UnregisterCore(entityId);

    /// <summary>注销 Entity — 仅当作用域中仍是 expected 实例时才移除。</summary>
    public bool Unregister(ObjectId entityId, Entity expected) {
        ArgumentNullException.ThrowIfNull(expected);
        if (!_ids.Contains(entityId))
            return false;
        if (!EntityResolver.TryResolve<Entity>(entityId, out var current) || !ReferenceEquals(current, expected))
            return false;
        return UnregisterCore(entityId);
    }

    private bool UnregisterCore(ObjectId entityId) {
        var removed = false;
        while (true) {
            var current = _ids;
            if (!current.Contains(entityId)) break;
            var updated = current.Remove(entityId);
            if (Interlocked.CompareExchange(ref _ids, updated, current) == current) { removed = true; break; }
        }
        if (!removed) return false;
        RemoveFromTypeIndex(entityId);
        return true;
    }

    /// <summary>
    /// 跳转获取 — 插件通过 (sessionId, entityId) 获取强类型 Entity
    /// AOT 友好，无反射，类型不匹配返回 null
    /// </summary>
    public T? Resolve<T>(ObjectId entityId) where T : Entity
        => _ids.Contains(entityId) ? EntityResolver.Resolve<T>(entityId) : null;

    /// <summary>
    /// 尝试获取 — 不转换类型
    /// </summary>
    public bool TryGet(ObjectId entityId, [NotNullWhen(true)] out Entity? entity) {
        if (!_ids.Contains(entityId)) {
            entity = null;
            return false;
        }
        return EntityResolver.TryResolve<Entity>(entityId, out entity);
    }

    /// <summary>是否包含指定 Entity</summary>
    public bool Contains(ObjectId entityId) => _ids.Contains(entityId);

    /// <summary>获取此会话所有 Entity 的快照拷贝</summary>
    public Entity[] GetAll() {
        var ids = _ids;
        var result = new List<Entity>(ids.Count);
        foreach (var id in ids) {
            if (EntityResolver.Resolve<Entity>(id) is { } entity)
                result.Add(entity);
        }
        return result.ToArray();
    }

    /// <summary>
    /// 按 ObjectType 分桶获取 — O(1) 索引查找，对应注册工厂 map(ObjectType -&gt; HashSet of ObjectId)
    /// </summary>
    public IEnumerable<Entity> GetAll(ObjectType type) {
        if (!_typeIndex.TryGetValue(type, out var ids)) yield break;
        foreach (var id in ids) {
            if (_ids.Contains(id) && EntityResolver.Resolve<Entity>(id) is { } entity)
                yield return entity;
        }
    }

    /// <summary>
    /// 按 CLR 类型获取所有 — 遍历成员 ID 并统一从身份映射解析，调用方友好
    /// </summary>
    public IReadOnlyList<T> GetAll<T>() where T : Entity {
        var ids = _ids;
        var result = new List<T>();
        foreach (var id in ids) {
            if (EntityResolver.Resolve<T>(id) is { } typed)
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
        Interlocked.Exchange(ref _closed, 1);

        await Cache.ClearAsync().ConfigureAwait(false);

        var ids = _ids;
        foreach (var id in ids) {
            if (EntityResolver.Resolve<Entity>(id) is not { } entity) continue;
            try { await entity.DisposeAsync().ConfigureAwait(false); } catch (Exception) { Interlocked.Increment(ref _disposeFailures); }
        }

        while (true) {
            var current = _ids;
            if (Interlocked.CompareExchange(ref _ids, ImmutableHamTSet<ObjectId>.Empty, current) == current) break;
        }
        while (true) {
            var current = _typeIndex;
            if (Interlocked.CompareExchange(ref _typeIndex, ImmutableHamT<ObjectType, ImmutableHamTSet<ObjectId>>.Empty, current) == current) break;
        }
    }

    private void AddToTypeIndex(ObjectId id) {
        var type = id.Type;
        while (true) {
            var current = _typeIndex;
            var set = current.GetValueOrDefault(type, ImmutableHamTSet<ObjectId>.Empty);
            var updated = current.SetItem(type, set.Add(id));
            if (Interlocked.CompareExchange(ref _typeIndex, updated, current) == current) break;
        }
    }

    private void RemoveFromTypeIndex(ObjectId id) {
        var type = id.Type;
        while (true) {
            var current = _typeIndex;
            if (!current.TryGetValue(type, out var set)) break;
            var next = set.Remove(id);
            var updated = next.IsEmpty ? current.Remove(type) : current.SetItem(type, next);
            if (Interlocked.CompareExchange(ref _typeIndex, updated, current) == current) break;
        }
    }
}
