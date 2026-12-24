namespace Core.Query.Perception;

/// <summary>看门狗重启完成回灌（ADR 0225/0227）— 只读任务恢复成功后重新登记完成唤醒。</summary>
internal sealed class ToolTaskWatchdogCompletionNotifier {
    private readonly IToolTaskHost _host;
    private readonly IAgentWaker? _waker;
    private readonly IAgentNotificationQueue? _mailbox;

    /// <summary>创建重启完成回灌器。</summary>
    /// <param name="host">工具任务宿主。</param>
    /// <param name="waker">后台事件唤醒器（可选）。</param>
    /// <param name="mailbox">代理通知队列（可选）。</param>
    public ToolTaskWatchdogCompletionNotifier(
        IToolTaskHost host, IAgentWaker? waker, IAgentNotificationQueue? mailbox) {
        _host = host;
        _waker = waker;
        _mailbox = mailbox;
    }

    /// <summary>登记重启任务的完成观察；无会话或无唤醒器时跳过。</summary>
    /// <param name="handle">重启出的新任务句柄。</param>
    /// <param name="toolName">原工具名。</param>
    /// <param name="sessionId">会话 id。</param>
    public void Schedule(ToolTaskHandle handle, string toolName, SessionId? sessionId) {
        if (sessionId is not { } sid || sid.IsEmpty || _waker is null)
            return;
        _ = ObserveAsync(handle, toolName, sid);
    }

    private async Task ObserveAsync(ToolTaskHandle handle, string toolName, SessionId sessionId) {
        var waker = _waker;
        if (waker is null)
            return;
        try {
            var result = await handle.Completion.ConfigureAwait(false);
            var snapshot = _host.TryGet(handle.TaskId);
            if (snapshot?.Status is ToolTaskStatus.Cancelled or ToolTaskStatus.Abandoned)
                return;
            var text = BackgroundEventTexts.ToolTaskCompleted(
                toolName, handle.TaskId, snapshot?.Elapsed ?? TimeSpan.Zero, result.GetTextContent(), result.IsError,
                SubAgentContext.Current?.AgentId, snapshot?.Subject, snapshot?.Attempt ?? 1);
            var outcome = await waker.WakeAsync(sessionId, WakeReason.BackgroundTaskCompleted, text, CancellationToken.None)
                .ConfigureAwait(false);
            if (outcome is WakeOutcome.StartedTurn)
                return;
            _mailbox?.EnqueueNotice(
                SubAgentContext.Current?.AgentId.Value, text, $"task:{handle.TaskId}", NoticeKind.Fact, handle.TaskId.Value);
        } catch (Exception ex) {
            Diag.WriteLine($"[WATCHDOG] restarted completion wake failed task={handle.TaskId}: {ex.Message}");
        }
    }
}