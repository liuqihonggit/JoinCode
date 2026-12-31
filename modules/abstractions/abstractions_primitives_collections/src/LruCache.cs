namespace JoinCode.Abstractions.Collections;

/// <summary>
/// LRU 缓存 — 基于双向链表 + 字典实现,支持按条目数和按字节容量双重淘汰策略
/// <para>命中路径只做一次字典探测 + 指针重连,不分配链表节点</para>
/// </summary>
public sealed class LruCache<TKey, TValue> where TKey : notnull {
    private readonly int _maxEntries;
    private readonly long _maxSizeBytes;
    private readonly Func<TValue, long> _sizeCalculator;
    private readonly Dictionary<TKey, Node> _map;
    private Node? _head;
    private Node? _tail;
    private int _linkedCount;
    private int _modCount;
    private long _currentSizeBytes;

    private sealed class Node {
        public required TKey Key;
        public required TValue Value;
        public Node? Prev;
        public Node? Next;
        public bool Linked;
    }

    /// <summary>当前缓存条目数</summary>
    public int Count => _map.Count;

    /// <summary>当前缓存总字节大小</summary>
    public long CurrentSizeBytes => _currentSizeBytes;

    /// <summary>
    /// 构造 LRU 缓存
    /// </summary>
    /// <param name="maxEntries">最大条目数,默认 100</param>
    /// <param name="maxSizeBytes">最大字节容量,默认无限制</param>
    /// <param name="sizeCalculator">条目字节大小计算函数,默认每条目计 1 字节</param>
    /// <param name="comparer">键相等比较器,默认使用 EqualityComparer&lt;TKey&gt;.Default</param>
    public LruCache(
        int maxEntries = 100,
        long maxSizeBytes = long.MaxValue,
        Func<TValue, long>? sizeCalculator = null,
        IEqualityComparer<TKey>? comparer = null) {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);
        _maxEntries = maxEntries;
        _maxSizeBytes = maxSizeBytes;
        _sizeCalculator = sizeCalculator ?? (_ => 1);
        var c = comparer ?? EqualityComparer<TKey>.Default;
        _map = new Dictionary<TKey, Node>(c);
    }

    /// <summary>
    /// 设置缓存条目,若键已存在则更新,必要时淘汰最久未使用条目
    /// </summary>
    /// <param name="key">缓存键</param>
    /// <param name="value">缓存值</param>
    public void Set(TKey key, TValue value) {
        ArgumentNullException.ThrowIfNull(key);

        var entrySize = Math.Max(1, _sizeCalculator(value));

        if (_map.TryGetValue(key, out var node)) {
            _currentSizeBytes -= Math.Max(1, _sizeCalculator(node.Value));
            Unlink(node);
        } else {
            node = null;
        }

        while (_currentSizeBytes + entrySize > _maxSizeBytes && _linkedCount > 0)
            EvictOldest();

        while (_map.Count >= _maxEntries && _linkedCount > 0)
            EvictOldest();

        if (node is null) {
            node = new Node { Key = key, Value = value };
            _map.Add(key, node);
        } else {
            node.Value = value;
        }
        _currentSizeBytes += entrySize;
        LinkHead(node);
    }

    /// <summary>
    /// 尝试获取缓存值,命中时将该键提升为最近使用
    /// </summary>
    /// <param name="key">缓存键</param>
    /// <param name="value">命中时输出值,未命中时为 default</param>
    /// <returns>是否命中</returns>
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) {
        if (_map.TryGetValue(key, out var node)) {
            value = node.Value;
            MoveToHead(node);
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// 判断是否包含指定键
    /// </summary>
    /// <param name="key">缓存键</param>
    /// <returns>是否包含</returns>
    public bool ContainsKey(TKey key) => _map.ContainsKey(key);

    /// <summary>
    /// 移除指定键的缓存条目
    /// </summary>
    /// <param name="key">缓存键</param>
    /// <returns>是否实际移除</returns>
    public bool Remove(TKey key) {
        if (!_map.TryGetValue(key, out var node))
            return false;

        _currentSizeBytes -= Math.Max(1, _sizeCalculator(node.Value));
        _map.Remove(key);
        Unlink(node);
        return true;
    }

    /// <summary>
    /// 清空所有缓存条目
    /// </summary>
    public void Clear() {
        _map.Clear();
        _head = null;
        _tail = null;
        _linkedCount = 0;
        _currentSizeBytes = 0;
        _modCount++;
    }

    /// <summary>
    /// 按 LRU 顺序(最近到最久)枚举所有键
    /// </summary>
    /// <returns>键的枚举器</returns>
    public IEnumerable<TKey> Keys() {
        var version = _modCount;
        var node = _head;
        while (true) {
            if (version != _modCount)
                throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
            if (node is null)
                yield break;
            yield return node.Key;
            node = node.Next;
        }
    }

    /// <summary>
    /// 按 LRU 顺序(最近到最久)枚举所有键值对
    /// </summary>
    /// <returns>键值对的枚举器</returns>
    public IEnumerable<KeyValuePair<TKey, TValue>> Entries() {
        var version = _modCount;
        var node = _head;
        while (true) {
            if (version != _modCount)
                throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
            if (node is null)
                yield break;
            yield return new KeyValuePair<TKey, TValue>(node.Key, node.Value);
            node = node.Next;
        }
    }

    private void EvictOldest() {
        var node = _tail;
        if (node is null)
            return;

        Unlink(node);
        _map.Remove(node.Key);
        _currentSizeBytes -= Math.Max(1, _sizeCalculator(node.Value));
    }

    private void MoveToHead(Node node) {
        if (!node.Linked)
            return;
        if (_head == node) {
            _modCount++;
            return;
        }
        Detach(node);
        AttachHead(node);
        _modCount++;
    }

    private void LinkHead(Node node) {
        if (node.Linked)
            return;
        _linkedCount++;
        AttachHead(node);
        _modCount++;
    }

    private void Unlink(Node node) {
        if (!node.Linked)
            return;
        Detach(node);
        _linkedCount--;
        _modCount++;
    }

    private void AttachHead(Node node) {
        node.Prev = null;
        node.Next = _head;
        if (_head is not null)
            _head.Prev = node;
        else
            _tail = node;
        _head = node;
        node.Linked = true;
    }

    private void Detach(Node node) {
        if (node.Prev is not null)
            node.Prev.Next = node.Next;
        else
            _head = node.Next;
        if (node.Next is not null)
            node.Next.Prev = node.Prev;
        else
            _tail = node.Prev;
        node.Prev = null;
        node.Next = null;
        node.Linked = false;
    }
}
