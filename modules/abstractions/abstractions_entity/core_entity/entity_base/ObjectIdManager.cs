namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 全局对象ID管理器 — 静态类，进程级全局唯一，无需DI
/// 唯一身份映射（Identity Map）：只允许保存一份 ObjectId -> object，业务代码应经 <see cref="EntityResolver"/> 访问。
/// 基于 ImmutableDictionary + 无锁 CAS，消除 ConcurrentDictionary 锁竞争。
/// _typeIndex 按运行时类型存储 SequenceId 区间（ADR 0117）— 字符串只在 _objects 存一次。
/// </summary>
public static class ObjectIdManager {
    private static volatile ImmutableHamT<ObjectId, object> _objects = ImmutableHamT<ObjectId, object>.Empty;
    private static volatile ImmutableHamT<(Type ClrType, ObjectType ObjType), LongRangeSet> _typeIndex = ImmutableHamT<(Type, ObjectType), LongRangeSet>.Empty;

    /// <summary>
    /// 注册对象到全局管理器 — 同一实例重复注册幂等，不同实例占用同一 ObjectId 快速失败。
    /// </summary>
    public static void Register<T>(T obj, ObjectId id) where T : notnull {
        ArgumentNullException.ThrowIfNull(obj);
        if (id.IsEmpty)
            throw new ArgumentException("不能注册空 ObjectId", nameof(id));

        while (true) {
            var current = _objects;
            if (current.TryGetValue(id, out var existing)) {
                if (ReferenceEquals(existing, obj)) return;
                throw new InvalidOperationException(
                    $"ObjectId 已被其他对象占用: {id} (existing={existing.GetType().Name}, new={obj.GetType().Name})");
            }
            var updated = current.Add(id, obj);
            if (Interlocked.CompareExchange(ref _objects, updated, current) == current) break;
        }

        AddTypeIndex(obj.GetType(), id);
    }

    /// <summary>
    /// 注销对象 — 不校验实例身份，供测试与清理工具使用；实体释放请使用带 expected 的重载。
    /// </summary>
    public static bool Unregister(ObjectId id) => UnregisterCore(id, expected: null);

    /// <summary>
    /// 注销对象 — 仅当映射中仍是 expected 指定实例时才移除，防止旧实例释放误删同 ID 新实例。
    /// </summary>
    public static bool Unregister(ObjectId id, object expected) {
        ArgumentNullException.ThrowIfNull(expected);
        if (!_objects.TryGetValue(id, out var actual) || !ReferenceEquals(actual, expected))
            return false;
        return UnregisterCore(id, expected);
    }

    private static bool UnregisterCore(ObjectId id, object? expected) {
        object? removed = null;
        while (true) {
            var current = _objects;
            if (!current.TryGetValue(id, out var currentValue)) break;
            if (expected is not null && !ReferenceEquals(currentValue, expected)) break;
            var updated = current.Remove(id);
            if (Interlocked.CompareExchange(ref _objects, updated, current) == current) { removed = currentValue; break; }
        }
        if (removed is null) return false;

        RemoveTypeIndex(removed.GetType(), id);
        return true;
    }

    private static void AddTypeIndex(Type type, ObjectId id) {
        var key = (type, id.Type);
        while (true) {
            var current = _typeIndex;
            var ranges = current.GetValueOrDefault(key, LongRangeSet.Empty).Add(id.SequenceId);
            var updated = current.SetItem(key, ranges);
            if (Interlocked.CompareExchange(ref _typeIndex, updated, current) == current) break;
        }
    }

    private static void RemoveTypeIndex(Type type, ObjectId id) {
        var key = (type, id.Type);
        while (true) {
            var current = _typeIndex;
            if (!current.TryGetValue(key, out var ranges)) break;
            var nextRanges = ranges.Remove(id.SequenceId);
            var updated = nextRanges.IsEmpty ? current.Remove(key) : current.SetItem(key, nextRanges);
            if (Interlocked.CompareExchange(ref _typeIndex, updated, current) == current) break;
        }
    }

    /// <summary>
    /// 获取对象 — 按类型转换
    /// </summary>
    public static T? Get<T>(ObjectId id) where T : class {
        if (_objects.TryGetValue(id, out var obj) && obj is T typed)
            return typed;
        return null;
    }

    /// <summary>
    /// 获取对象 — 不转换类型
    /// </summary>
    public static bool TryGet(ObjectId id, [NotNullWhen(true)] out object? obj) {
        return _objects.TryGetValue(id, out obj);
    }

    /// <summary>
    /// 获取指定类型的所有对象 — 按运行时类型索引反查，兼容基类/接口查询。
    /// </summary>
    public static IReadOnlyList<T> GetAll<T>() where T : class {
        var objects = _objects;
        var result = new List<T>();
        foreach (var ((type, objType), ranges) in _typeIndex) {
            if (!typeof(T).IsAssignableFrom(type)) continue;
            foreach (var seq in ranges.Enumerate()) {
                var lookupId = new ObjectId(objType, seq);
                if (objects.TryGetValue(lookupId, out var obj) && obj is T typed)
                    result.Add(typed);
            }
        }
        return result;
    }

    /// <summary>
    /// 当前注册的对象总数
    /// </summary>
    public static int Count => _objects.Count;

    /// <summary>
    /// 按 ObjectType 汇总当前注册对象数量 — 诊断与泄漏观测用。
    /// </summary>
    public static IReadOnlyDictionary<ObjectType, int> GetTypeCounts() {
        var counts = new Dictionary<ObjectType, int>();
        foreach (var ((_, objType), ranges) in _typeIndex) {
            counts[objType] = counts.GetValueOrDefault(objType) + (int)ranges.Count;
        }
        return counts;
    }

    /// <summary>
    /// 检查指定 ObjectId 是否已注册 — 用于后台扫描验证资源是否正确卸载
    /// </summary>
    public static bool IsRegistered(ObjectId id) => _objects.ContainsKey(id);

    /// <summary>
    /// 清空所有注册（测试用）— 手写 CAS 循环替代 Interlocked.Exchange(volatile 字段触发 CS0420)
    /// </summary>
    public static void Clear() {
        while (true) {
            var current = _objects;
            if (Interlocked.CompareExchange(ref _objects, ImmutableHamT<ObjectId, object>.Empty, current) == current) break;
        }
        while (true) {
            var current = _typeIndex;
            if (Interlocked.CompareExchange(ref _typeIndex, ImmutableHamT<(Type, ObjectType), LongRangeSet>.Empty, current) == current) break;
        }
    }
}
