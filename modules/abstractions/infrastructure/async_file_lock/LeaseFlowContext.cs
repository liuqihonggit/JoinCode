namespace AsyncFileLock;

/// <summary>
/// 一次文件租约获取的 async 调用链节点。
/// <para>
/// 用于识别「外层持锁 → 内层又对同一路径加锁」这种自锁：每次
/// <see cref="NamedMutexMailboxLock.AcquireAsync"/> 都在调用方同步创建一个节点，子调用继承整条链；
/// 节点释放时置为非活动。
/// 比较的是节点身份链，不是线程 ID —— async 续体换线程后仍能识别同一调用链。
/// <c>Task.Run</c> 等派生任务会复制父链：只要父节点仍活动，它也当作同一条链并快速失败。
/// 这是有意的保守取舍 —— 父任务若等待子任务，子任务再等锁就会成环；
/// 真正的跨流争用必须显式 <c>ExecutionContext.SuppressFlow</c>（见 LINK-006）。
/// </para>
/// </summary>
internal sealed class LeaseFlowNode {
    private int _active = 1;

    /// <summary>创建挂在父节点下的新调用链节点。</summary>
    public LeaseFlowNode(LeaseFlowNode? parent) {
        Parent = parent;
        Id = Guid.NewGuid();
    }

    /// <summary>最近的祖先节点（<see cref="LeaseFlowContext.Enter"/> 保证它是活动节点或 null）。</summary>
    internal LeaseFlowNode? Parent { get; }

    private Guid Id { get; }

    /// <summary>是否仍活动 — 已释放的节点不再参与重入判定。</summary>
    internal bool IsActive => Volatile.Read(ref _active) != 0;

    /// <summary>租约释放/获取失败后失效；失效节点不再参与重入判定。</summary>
    public void Deactivate() => Interlocked.Exchange(ref _active, 0);

    /// <summary>当前链上仍活动的节点 ID —— 用于与已占锁记录的 ID 集合求交。</summary>
    public HashSet<Guid> ActiveIds() {
        var ids = new HashSet<Guid>();
        for (var node = this; node is not null; node = node.Parent) {
            if (node.IsActive) {
                ids.Add(node.Id);
            }
        }
        return ids;
    }
}

/// <summary>async 流上下文 — 只传节点身份，不传锁对象本身。</summary>
internal static class LeaseFlowContext {
    private static readonly AsyncLocal<LeaseFlowNode?> s_current = new();

    /// <summary>在当前（调用方）ExecutionContext 上压入一个新节点。</summary>
    /// <remarks>
    /// 挂接时跳过已失效的祖先，使链长等于「当前真正嵌套持有的租约层数」而不是「本 async 流累计取过多少次租约」。
    /// 否则长生命周期流（一次任务里顺序写上千个文件）会把链越拉越长，而每次获取都要
    /// <see cref="LeaseFlowNode.ActiveIds"/> 遍历整条链，退化成 O(n²)。
    /// </remarks>
    public static LeaseFlowNode Enter() {
        var parent = s_current.Value;
        while (parent is not null && !parent.IsActive) {
            parent = parent.Parent;
        }
        var node = new LeaseFlowNode(parent);
        s_current.Value = node;
        return node;
    }
}
