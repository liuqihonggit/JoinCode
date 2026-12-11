namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 系统通知压实（DSG058 §4.5）— 在 drain 注入前做最后一道"断言是否仍为真"的复核。
/// <para>
/// 队列内的结构压实（事实覆盖断言）只在同键时生效；但同一任务的两条通道可能给出不同句柄
/// （告警带 PID、完成带 task_id）。这一层按句柄查一次运行集合：进程/任务已经结束，
/// "它还在跑"就是假命题 —— 不投递，也不改写已投递的历史。
/// </para>
/// </summary>
public static class NotificationCompaction {
    /// <summary>
    /// 丢弃已不成立的断言；事实永远保留。
    /// </summary>
    /// <param name="items">待投递通知（按 drain 顺序）。</param>
    /// <param name="runningHandles">当前运行中句柄集合；null 表示未知（探测失败），必须原样放行。</param>
    /// <param name="onDrop">丢弃回调（写 <c>[NOTIFY-COMPACT]</c> 日志/指标）。</param>
    /// <returns>可投递的通知。</returns>
    public static IReadOnlyList<QueuedNotification> DropStaleAssertions(
        IReadOnlyList<QueuedNotification> items,
        IReadOnlySet<string>? runningHandles,
        Action<QueuedNotification>? onDrop = null) {
        if (runningHandles is null || items.Count == 0)
            return items;

        var result = new List<QueuedNotification>(items.Count);
        foreach (var item in items) {
            var stale = item.Kind != NoticeKind.Fact
                && item.Handle is { Length: > 0 } handle
                && !runningHandles.Contains(handle);
            if (stale) {
                onDrop?.Invoke(item);
                continue;
            }
            result.Add(item);
        }
        return result;
    }
}
