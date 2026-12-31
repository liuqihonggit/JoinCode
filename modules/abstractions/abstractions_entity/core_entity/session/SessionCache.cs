namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 会话级缓存实现 — 基于 CacheEntryEntity&lt;T&gt;, 缓存项派生 Entity 纳入回收体系
/// 缓存表只保存 cacheKey -&gt; ObjectId 成员索引，缓存项实例统一由 ObjectIdManager 持有
/// 会话 Dispose 时所有 CacheEntryEntity 一起 Dispose
/// </summary>
public sealed class SessionCache : ISessionCache {
    private volatile ImmutableHamT<string, ObjectId> _entries = ImmutableHamT<string, ObjectId>.Empty;
    private readonly ObjectId _sessionId;

    /// <summary>获取缓存项数量。</summary>
    public int Count => _entries.Count;

    internal SessionCache(ObjectId sessionId) {
        _sessionId = sessionId;
    }

    /// <summary>获取指定键的缓存值。</summary>
    public T? Get<T>(string key) {
        if (!_entries.TryGetValue(key, out var id))
            return default;
        if (EntityResolver.Resolve<CacheEntryEntity<T>>(id) is not { } typed) {
            _ = RemoveAsync(key);
            return default;
        }
        if (typed.IsExpired) {
            _ = RemoveAsync(key);
            return default;
        }
        typed.OnHit();
        return typed.Value;
    }

    /// <summary>设置指定键的缓存值 — 仅替换 ObjectId 成员，旧缓存项释放后自动从身份映射移除。</summary>
    public async Task SetAsync<T>(string key, T value, TimeSpan? ttl = null) {
        while (true) {
            var current = _entries;
            var hasPrevious = current.TryGetValue(key, out var previousId);
            var entry = new CacheEntryEntity<T>(key, value, ttl, sessionId: _sessionId);
            var updated = current.SetItem(key, entry.ObjectId);
            if (Interlocked.CompareExchange(ref _entries, updated, current) != current) {
                await entry.DisposeAsync().ConfigureAwait(false);
                continue;
            }
            if (hasPrevious && EntityResolver.ResolveEntity(previousId) is { } previous)
                await previous.DisposeAsync().ConfigureAwait(false);
            return;
        }
    }

    /// <summary>移除指定键的缓存项 — 先移除索引成员，再释放对应实体。</summary>
    public async Task<bool> RemoveAsync(string key) {
        ObjectId? removedId = null;
        while (true) {
            var current = _entries;
            if (!current.TryGetValue(key, out var id)) break;
            var updated = current.Remove(key);
            if (Interlocked.CompareExchange(ref _entries, updated, current) == current) { removedId = id; break; }
        }
        if (removedId is null) return false;
        if (EntityResolver.ResolveEntity(removedId.Value) is { } removed)
            await removed.DisposeAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>判断是否包含指定键的未过期缓存项。</summary>
    public bool Contains(string key)
        => _entries.TryGetValue(key, out var id)
           && EntityResolver.ResolveEntity(id) is ICacheEntryEntity { IsExpired: false };

    /// <summary>清空所有缓存项 — 先清空成员索引快照，再逐个释放对应实体。</summary>
    public async Task ClearAsync() {
        ImmutableHamT<string, ObjectId>? snapshot = null;
        while (true) {
            var current = _entries;
            if (Interlocked.CompareExchange(ref _entries, ImmutableHamT<string, ObjectId>.Empty, current) == current) { snapshot = current; break; }
        }
        foreach (var id in (snapshot ?? ImmutableHamT<string, ObjectId>.Empty).Values) {
            if (EntityResolver.ResolveEntity(id) is not { } entry) continue;
            try { await entry.DisposeAsync().ConfigureAwait(false); } catch (Exception ex) { _ = ex; }
        }
    }
}
