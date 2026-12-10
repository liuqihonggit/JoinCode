namespace Core.Hooks.ToolPermission;

/// <summary>
/// 一次性解析器 — 确保回调只被解析一次的线程安全包装器
/// </summary>
public sealed class ResolveOnce<T> {
    private bool _claimed;
    private bool _delivered;
    private readonly Action<T> _resolve;

    /// <summary>
    /// 构造一次性解析器
    /// </summary>
    public ResolveOnce(Action<T> resolve) {
        _resolve = resolve;
    }

    /// <summary>
    /// 解析值 — 仅首次调用生效，后续调用为空操作
    /// </summary>
    public void Resolve(T value) {
        if (_delivered) return;
        _delivered = true;
        _claimed = true;
        _resolve(value);
    }

    /// <summary>
    /// 是否已解析
    /// </summary>
    public bool IsResolved() => _claimed;

    /// <summary>
    /// 尝试认领 — 仅首个调用者返回 true，用于独占执行权
    /// </summary>
    public bool Claim() {
        if (Interlocked.CompareExchange(ref _claimed, true, false)) {
            return false;
        }
        return true;
    }
}
