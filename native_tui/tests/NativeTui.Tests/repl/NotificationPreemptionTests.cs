namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK428 — 通知 High 抢占状态机测试：
/// High 入队可抢占当前较低优先级（Medium/Low）条目 — 原当前条目回队尾（计数/超时/顺序保留），
/// High 立即成为当前并重新计时；Immediate 不被抢占、同级 High 不互踩（FIFO 保持）、
/// 同 key fold 计数合并语义不变；抢占后 Remove/Clear/Tick 出队语义保持既有契约。
/// 全部时间戳注入（纯函数化 — 禁墙钟）。
/// </summary>
public sealed class NotificationPreemptionTests
{
    [Fact]
    public void High_PreemptsMediumCurrent_DisplacedReturnsAfterHighExpires()
    {
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("medium", NotificationPriority.Medium, TimeSpan.FromMilliseconds(8_000));

        notifications.Enqueue("high", NotificationPriority.High, TimeSpan.FromMilliseconds(3_000));

        Assert.Equal("high", notifications.Current);
        Assert.Equal(NotificationPriority.High, notifications.CurrentPriority);
        Assert.Equal("high", notifications.CurrentKey);
        Assert.Equal(1, notifications.QueuedCount);

        // High 3s 内不消失；到期后原 Medium 条目接上（原超时参数保留）
        notifications.Tick(2_999);
        Assert.Equal("high", notifications.Current);
        notifications.Tick(3_000);
        Assert.Equal("medium", notifications.Current);
        Assert.Equal(0, notifications.QueuedCount);

        notifications.Tick(10_999);
        Assert.Equal("medium", notifications.Current);
        notifications.Tick(11_000);
        Assert.Null(notifications.Current);
    }

    [Fact]
    public void High_PreemptsLowCurrent_DisplacedReturnsToQueueTail()
    {
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("low", NotificationPriority.Low, TimeSpan.FromMilliseconds(8_000));
        notifications.Enqueue("high", NotificationPriority.High, TimeSpan.FromMilliseconds(2_000));

        Assert.Equal("high", notifications.Current);
        Assert.Equal(1, notifications.QueuedCount);

        notifications.Tick(2_000);
        Assert.Equal("low", notifications.Current);
    }

    [Fact]
    public void High_DoesNotPreemptImmediateCurrent()
    {
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("urgent", NotificationPriority.Immediate, TimeSpan.FromMilliseconds(8_000));

        notifications.Enqueue("high", NotificationPriority.High);

        Assert.Equal("urgent", notifications.Current);
        Assert.Equal(NotificationPriority.Immediate, notifications.CurrentPriority);
        Assert.Equal(1, notifications.QueuedCount);

        // Immediate 到期 → High 正常出队（不被抢占语义破坏）
        notifications.Tick(8_000);
        Assert.Equal("high", notifications.Current);
    }

    [Fact]
    public void High_SameLevel_KeepsFifo_NoPreempt()
    {
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("h1", NotificationPriority.High, TimeSpan.FromMilliseconds(2_000));
        notifications.Enqueue("h2", NotificationPriority.High, TimeSpan.FromMilliseconds(2_000));

        Assert.Equal("h1", notifications.Current);
        Assert.Equal(1, notifications.QueuedCount);

        notifications.Tick(2_000);
        Assert.Equal("h2", notifications.Current);
    }

    [Fact]
    public void Medium_DoesNotPreemptLowCurrent()
    {
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("low", NotificationPriority.Low);
        notifications.Enqueue("med", NotificationPriority.Medium);

        // 既有排队语义保留：仅 High 具备抢占权
        Assert.Equal("low", notifications.Current);
        Assert.Equal(1, notifications.QueuedCount);

        notifications.Tick(8_000);
        Assert.Equal("med", notifications.Current);
    }

    [Fact]
    public void Fold_SameKeyHighOverMediumCurrent_MergesCountAndTakesHighPriority()
    {
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("msg", NotificationPriority.Medium);

        notifications.Enqueue("msg", NotificationPriority.High);

        Assert.Equal("msg x2", notifications.Current);
        Assert.Equal(NotificationPriority.High, notifications.CurrentPriority);
        Assert.Equal(0, notifications.QueuedCount);
    }

    [Fact]
    public void PreemptedQueue_RemoveAndClear_StillHonorContract()
    {
        var notifications = new ReplNotifications();
        notifications.Tick(0);
        notifications.Enqueue("medium", NotificationPriority.Medium);
        notifications.Enqueue("high", NotificationPriority.High);
        Assert.Equal("high", notifications.Current);
        Assert.Equal(1, notifications.QueuedCount);

        notifications.Remove("medium");
        Assert.Equal(0, notifications.QueuedCount);

        notifications.Enqueue("another", NotificationPriority.Medium);
        notifications.Clear();
        Assert.Null(notifications.Current);
        Assert.Equal(0, notifications.QueuedCount);
    }

    [Fact]
    public void High_WhenNoCurrent_DequeuesImmediately()
    {
        var notifications = new ReplNotifications();
        notifications.Tick(0);

        notifications.Enqueue("high", NotificationPriority.High);

        Assert.Equal("high", notifications.Current);
        Assert.Equal(NotificationPriority.High, notifications.CurrentPriority);
        Assert.Equal(0, notifications.QueuedCount);
    }
}
