namespace JoinCode.Abstractions.Interfaces;

/// <summary>后台通知队列扩展 — 统一排空并格式化通知文本，供各宿主注入模型上下文。</summary>
public static class AgentNotificationQueueExtensions {
    /// <summary>
    /// 排空待处理通知并格式化为可注入模型的文本（shell 任务原样 XML，子代理通知加完成前缀）。
    /// </summary>
    /// <param name="queue">通知队列</param>
    /// <param name="currentAgentId">当前消费方 AgentId；null 表示顶层消费者（排空所有目标桶）；非 null 时只消费广播桶 + 自己的桶</param>
    /// <returns>格式化后的通知文本（无通知时为空列表）</returns>
    public static IReadOnlyList<string> DrainFormatted(this IAgentNotificationQueue queue, AgentId? currentAgentId = null) {
        ArgumentNullException.ThrowIfNull(queue);

        var pending = queue.DequeueAll(currentAgentId);
        var texts = new List<string>(pending.Count);
        foreach (var notification in pending)
            texts.Add(Format(notification));

        return texts;
    }

    /// <summary>
    /// 单条通知格式化 — drain 后可能先经过压实（DSG058），再逐条转文本，故单独暴露。
    /// </summary>
    /// <param name="notification">通知条目。</param>
    /// <returns>可注入模型的文本。</returns>
    public static string Format(QueuedNotification notification) {
        ArgumentNullException.ThrowIfNull(notification);

        var isShellNotification = notification.Xml.Contains("<task-notification>", StringComparison.OrdinalIgnoreCase);
        return isShellNotification
            ? notification.Xml
            : $"A background agent completed a task:\n{notification.Xml}";
    }
}
