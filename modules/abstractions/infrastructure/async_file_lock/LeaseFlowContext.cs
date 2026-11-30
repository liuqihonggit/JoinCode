namespace AsyncFileLock;

/// <summary>
/// 一次文件租约获取的 async 调用链节点。
/// <para>
/// 用于识别「外层持锁 → 内层又对同一路径加锁」这种自锁：每个 <see cref="FileLock.AcquireAsync"/>
/// 调用都在调用方同步创建一个节点，子调用继承整条链；节点释放时置为非活动。
/// 比较的是节点身份链，不是线程 ID —— async 续体换线程后仍能识别同一调用链，
/// 而 <c>Task.Run</c> Sibling 在创建时复制的是父链，不会被误判为自锁。
/// </para>
/// </summary>
internal sealed class LeaseFlowNode {
    private int _active = 1;

    /// <summary>创建挂在父节点下的新调用链节点。</summary>
    public LeaseFlowNode(LeaseFlowNode? parent) {
        Parent = parent;
        Id = Guid.NewGuid();
    }

    private LeaseFlowNode? Parent { get; }

    private Guid Id { get; }

    private bool Active => Volatile.Read(ref _active) != 0;

    /// <summary>租约释放/获取失败后失效；失效节点不再参与重入判定。</summary>
    public void Deactivate() => Interlocked.Exchange(ref _active, 0);

    /// <summary>当前链上仍活动的节点 ID —— 用于与已占锁记录的 ID 集合求交。</summary>
    public HashSet<Guid> ActiveIds() {
        var ids = new HashSet<Guid>();
        for (var node = this; node is not null; node = node.Parent) {
            if (node.Active) {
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
    public static LeaseFlowNode Enter() {
        var node = new LeaseFlowNode(s_current.Value);
        s_current.Value = node;
        return node;
    }

    /// <summary>当前调用链的活动节点 ID；无上下文时为空集合。</summary>
    public static HashSet<Guid> CurrentIds() => s_current.Value?.ActiveIds() ?? [];
}
