namespace NativeTui.Core.Components;

/// <summary>
/// 无锁快照列表 — 写入以不可变数组副本 + CAS 发布，读取直接取当前数组快照。
/// 用于滚动区这类「后台线程追加、主线程同时渲染」的场景：读侧始终看到自洽数组，
/// 不会出现 Count/索引错位，也无需锁原语（JCC4008 禁用新增锁）。
/// </summary>
internal sealed class SnapshotList<T>
{
    private T[] _items = [];

    /// <summary>当前快照（只读视图；持有者不会看到后续写入修改该数组）。</summary>
    public IReadOnlyList<T> Items => Volatile.Read(ref _items);

    /// <summary>内容项数量。</summary>
    public int Count => Volatile.Read(ref _items).Length;

    /// <summary>取原始数组快照（读侧一次读取，循环/测量期间保持一致）。</summary>
    public T[] Snapshot() => Volatile.Read(ref _items);

    /// <summary>追加一项。</summary>
    public void Add(T item)
    {
        while (true)
        {
            var current = Volatile.Read(ref _items);
            var next = new T[current.Length + 1];
            Array.Copy(current, next, current.Length);
            next[current.Length] = item;
            if (ReferenceEquals(Interlocked.CompareExchange(ref _items, next, current), current))
            {
                return;
            }
        }
    }

    /// <summary>在指定位置插入一项（语义对齐 List.Insert）。</summary>
    public void Insert(int index, T item)
    {
        while (true)
        {
            var current = Volatile.Read(ref _items);
            if ((uint)index > (uint)current.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            var next = new T[current.Length + 1];
            Array.Copy(current, 0, next, 0, index);
            next[index] = item;
            Array.Copy(current, index, next, index + 1, current.Length - index);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _items, next, current), current))
            {
                return;
            }
        }
    }

    /// <summary>原子插入到常驻尾项之前（空列表按追加处理）。</summary>
    public void InsertBeforeLast(T item)
    {
        while (true)
        {
            var current = Volatile.Read(ref _items);
            var index = Math.Max(0, current.Length - 1);
            var next = new T[current.Length + 1];
            Array.Copy(current, 0, next, 0, index);
            next[index] = item;
            Array.Copy(current, index, next, index + 1, current.Length - index);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _items, next, current), current))
            {
                return;
            }
        }
    }

    /// <summary>移除首个指定类型项 — 查找与删除在同一快照上完成，返回是否命中。</summary>
    public bool RemoveFirstOfType<TDialog>()
        where TDialog : class
    {
        while (true)
        {
            var current = Volatile.Read(ref _items);
            var index = -1;
            for (var i = 0; i < current.Length; i++)
            {
                if (current[i] is TDialog)
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                return false;
            }

            var next = RemoveCopy(current, index);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _items, next, current), current))
            {
                return true;
            }
        }
    }

    /// <summary>移除指定位置项（语义对齐 List.RemoveAt）。</summary>
    public void RemoveAt(int index)
    {
        while (true)
        {
            var current = Volatile.Read(ref _items);
            if ((uint)index >= (uint)current.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            var next = RemoveCopy(current, index);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _items, next, current), current))
            {
                return;
            }
        }
    }

    /// <summary>清空全部项（发布空数组快照）。</summary>
    public void Clear() => Interlocked.Exchange(ref _items, []);

    /// <summary>查找项索引（当前快照；未找到 -1）。</summary>
    public int IndexOf(T item) => Array.IndexOf(Snapshot(), item);

    private static T[] RemoveCopy(T[] current, int index)
    {
        if (current.Length == 1)
        {
            return [];
        }

        var next = new T[current.Length - 1];
        Array.Copy(current, 0, next, 0, index);
        Array.Copy(current, index + 1, next, index, current.Length - index - 1);
        return next;
    }
}