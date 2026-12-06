namespace NativeTui.Core.Repl;

/// <summary>
/// 跨线程异步结果队列 — 后台任务 Enqueue、主循环 TryDequeue 消费的通用载体。
/// <para>
/// ReplShell 内 bash / 权限解释 / 剪贴板图片 / 外部编辑器 / 导出写盘五组结果此前各自平铺
/// <see cref="ConcurrentQueue{T}"/> 字段；统一类型后共享同一线程安全语义，新增异步结果只加字段。
/// </para>
/// </summary>
internal sealed class AsyncResultQueue<T> {
    private readonly ConcurrentQueue<T> _queue = new();

    /// <summary>后台线程投递结果。</summary>
    public void Enqueue(T item) => _queue.Enqueue(item);

    /// <summary>主循环尝试取出结果。</summary>
    public bool TryDequeue([MaybeNullWhen(false)] out T item) => _queue.TryDequeue(out item);

    /// <summary>是否为空。</summary>
    public bool IsEmpty => _queue.IsEmpty;
}