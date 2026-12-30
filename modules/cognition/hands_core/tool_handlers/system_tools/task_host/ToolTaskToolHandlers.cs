namespace Tools.Handlers;

/// <summary>
/// 后台工具任务句柄面（ADR 0173 P5b-B3）—— 查看/取消/列举被托管到后台的工具调用。
/// <para>四个控制面工具只做一件事：把 <see cref="IToolTaskHost"/> 的状态翻译成模型能读的文本。
/// 它们自己也是工具，因此必须登记为 <c>control</c> 执行位（见 tool_execution.yaml），否则查询后台任务会再被后台化。</para>
/// </summary>
[McpToolDispatch(ToolCategory.Task)]
public sealed class ToolTaskToolHandlers {
    private static readonly int DefaultWaitMilliseconds = FeatureFlagCatalog.GetInt("ToolTaskToolHandlers.DefaultWaitMilliseconds"); // yaml默认 30_000
    private static readonly int DefaultPumpMilliseconds = FeatureFlagCatalog.GetInt("ToolTaskToolHandlers.DefaultPumpMilliseconds"); // yaml默认 1_000

    private readonly IToolTaskHost _host;
    private readonly IToolTaskWatchdogMonitor? _watchdog;

    /// <summary>构造函数。</summary>
    /// <param name="host">工具任务宿主。</param>
    /// <param name="watchdog">看门狗监控（可选；提供健康态/票据展示与确认，ADR 0227）。</param>
    public ToolTaskToolHandlers(IToolTaskHost host, IToolTaskWatchdogMonitor? watchdog = null) {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _watchdog = watchdog;
    }

    /// <summary>
    /// 读取一次后台工具调用的当前结果；默认不阻塞，需要等待请用 <c>tool_task_wait</c>。
    /// </summary>
    /// <param name="task_id">托管时返回的句柄（<c>tooltask-*</c>）。</param>
    /// <param name="block">是否等到任务结束（默认 false；等待优先用 tool_task_wait；block=true 仍受控制面硬超时约束）。</param>
    /// <param name="timeout_ms">等待上界（毫秒，默认 30000；实际不超过控制面硬超时）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    [McpTool(ToolTaskNameEnumConstants.Output, "Read the current result of a background tool task; does not wait by default", "system")]
    public async Task<ToolResult> ToolTaskOutputAsync(
        [McpToolParameter("Task id returned when a tool was moved to background (tooltask-*)")] string task_id,
        [McpToolParameter("Wait for the task to finish before returning (optional, default false)", Required = false, DefaultValue = "false")] bool? block = null,
        [McpToolParameter("Max wait in milliseconds when block=true (optional, default 30000)", Required = false)] int? timeout_ms = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(task_id))
            return Error("task_id 不能为空");

        var snapshot = _host.TryGet(TaskId.From(task_id));
        if (snapshot is null)
            return Error($"未知 task_id: {task_id}（可能已被会话收尾清理）");

        if (snapshot.Status != ToolTaskStatus.Running)
            return Describe(snapshot);

        if (block ?? false) {
            var completion = _host.TryGetCompletion(TaskId.From(task_id));
            if (completion is null)
                return Error($"task_id {task_id} 的完成信号不可用");
            var budget = timeout_ms is > 0 ? timeout_ms.Value : DefaultWaitMilliseconds;
            try {
                await completion.WaitAsync(TimeSpan.FromMilliseconds(budget), cancellationToken).ConfigureAwait(false);
            } catch (TimeoutException) {
                // 等待超时不是失败：任务仍在跑，模型可以稍后再查或直接取消。
                return Running(_host.TryGet(TaskId.From(task_id)) ?? snapshot, budget);
            }
        }

        return Describe(_host.TryGet(TaskId.From(task_id)) ?? snapshot);
    }

    /// <summary>
    /// 前台专用等待钩子 —— 只等一个泵送窗口，未完成立即返回进度；不会无限阻塞前台。
    /// </summary>
    /// <param name="task_id">托管时返回的句柄。</param>
    /// <param name="pump_ms">单次泵送窗口（毫秒，默认 1000）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    [McpTool(ToolTaskNameEnumConstants.Wait, "Wait briefly for a background tool task and return progress; bounded, never hangs", "system")]
    public async Task<ToolResult> ToolTaskWaitAsync(
        [McpToolParameter("Task id returned when a tool was moved to background (tooltask-*)")] string task_id,
        [McpToolParameter("Pump window in milliseconds; one window then returns progress (optional, default 1000)", Required = false)] int? pump_ms = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(task_id))
            return Error("task_id 不能为空");

        var snapshot = _host.TryGet(TaskId.From(task_id));
        if (snapshot is null)
            return Error($"未知 task_id: {task_id}（可能已被会话收尾清理）");
        if (snapshot.Status != ToolTaskStatus.Running)
            return Describe(snapshot);

        var completion = _host.TryGetCompletion(TaskId.From(task_id));
        if (completion is null)
            return Error($"task_id {task_id} 的完成信号不可用");

        // AI 明确选择等待：若该任务正处于升级票据待确认态，确认动作 wait（ADR 0227）。
        if (_watchdog?.TryGetTicket(TaskId.From(task_id)) is { State: ToolTaskEscalationState.AwaitingConfirmation })
            _watchdog.TryConfirmTicket(TaskId.From(task_id), "wait");

        var pump = pump_ms is > 0 ? pump_ms.Value : DefaultPumpMilliseconds;
        var slice = Math.Max(1, pump);
        var delay = Task.Delay(TimeSpan.FromMilliseconds(slice), cancellationToken);
        var winner = await Task.WhenAny(completion, delay).ConfigureAwait(false);
        if (winner == completion) {
            await completion.ConfigureAwait(false);
            return Describe(_host.TryGet(TaskId.From(task_id)) ?? snapshot);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Running(_host.TryGet(TaskId.From(task_id)) ?? snapshot, slice);
    }

    /// <summary>
    /// 取消一次仍在后台运行的调用；已终态返回说明而不是报错。
    /// </summary>
    /// <param name="task_id">句柄。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    [McpTool(ToolTaskNameEnumConstants.Cancel, "Cancel a running background tool task", "system")]
    public Task<ToolResult> ToolTaskCancelAsync(
        [McpToolParameter("Task id returned when a tool was moved to background (tooltask-*)")] string task_id,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(task_id))
            return Task.FromResult(Error("task_id 不能为空"));

        var snapshot = _host.TryGet(TaskId.From(task_id));
        if (snapshot is null)
            return Task.FromResult(Error($"未知 task_id: {task_id}（可能已被会话收尾清理）"));
        if (snapshot.Status != ToolTaskStatus.Running)
            return Task.FromResult(Success($"任务 {task_id} 已是终态（{ToolTaskStatusWords.Panel(snapshot.Status)}），无需取消"));

        var cancelled = _host.TryCancel(TaskId.From(task_id));
        if (cancelled)
            _watchdog?.TryConfirmTicket(TaskId.From(task_id), "cancel");
        return Task.FromResult(cancelled
            ? Success($"已取消 {task_id}（{snapshot.ToolName}，已运行 {FormatElapsed(snapshot)}）")
            : Error($"取消 {task_id} 失败：任务可能在取消瞬间已结束，请用 tool_task_wait 确认"));
    }

    /// <summary>
    /// 列举后台工具调用；不给 <paramref name="session_id"/> 时列出本进程全部。
    /// </summary>
    /// <param name="session_id">会话 id（可选）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    [McpTool(ToolTaskNameEnumConstants.List, "List background tool tasks and their status", "system")]
    public Task<ToolResult> ToolTaskListAsync(
        [McpToolParameter("Only list tasks of this session (optional)", Required = false)] string? session_id = null,
        CancellationToken cancellationToken = default) {
        var tasks = _host.List(string.IsNullOrWhiteSpace(session_id) ? null : SessionId.From(session_id));
        if (tasks.Count == 0)
            return Task.FromResult(Success("当前没有后台工具任务"));

        var text = new StringBuilder();
        text.Append("后台工具任务（").Append(tasks.Count).Append("）:");
        foreach (var task in tasks) {
            text.AppendLine()
                .Append("- ").Append(task.TaskId)
                .Append("  ").Append(Label(task))
                .Append("  ").Append(ToolTaskStatusWords.Panel(task.Status))
                .Append("  ").Append(ToolTaskStatusWords.Elapsed(task.Elapsed));
            if (task.Status == ToolTaskStatus.Failed && task.Error is not null)
                text.Append("  ").Append(task.Error);
            if (task.Attempt > 1 || task.LastRetryError is not null || task.RetryMaxAttempts > 1) {
                text.Append("  attempt=").Append(AttemptText(task));
                if (task.LastRetryError is not null)
                    text.Append("  last_retry_error=").Append(task.LastRetryError);
                if (task.NextRetryAt is { } nextRetry)
                    text.Append("  next_retry=").Append(nextRetry.ToLocalTime().ToString("HH:mm:ss"));
            }
            AppendWatchdogBrief(text, task.TaskId);
        }
        return Task.FromResult(Success(text.ToString()));
    }

    private ToolResult Describe(ToolTaskSnapshot snapshot) => snapshot.Status switch {
        ToolTaskStatus.Completed => Success(
            $"任务 {snapshot.TaskId}（{Label(snapshot)}）已完成，用时 {FormatElapsed(snapshot)}：\n" +
            (snapshot.Result?.GetTextContent() ?? "(无文本输出)")),
        ToolTaskStatus.Failed => Error(
            $"任务 {snapshot.TaskId}（{Label(snapshot)}）失败（{FormatElapsed(snapshot)}）：{snapshot.Error}\n" +
            (snapshot.Result?.GetTextContent() ?? string.Empty)),
        ToolTaskStatus.Cancelled => Error(
            $"任务 {snapshot.TaskId}（{Label(snapshot)}）已取消（{FormatElapsed(snapshot)}）"),
        // Abandoned 必须单独说清"不会再有结果"：落进下面的 Running 分支会让模型以为还能等，
        // 于是一直 tool_task_output 轮询一个永远不会完成的句柄。
        ToolTaskStatus.Abandoned => Error(
            $"任务 {snapshot.TaskId}（{Label(snapshot)}）已放弃（{FormatElapsed(snapshot)}）：" +
            "接收结果的宿主已退出，不会再产生结果。需要这个结果请重新发起调用。"),
        _ => Running(snapshot, 0)
    };

    /// <summary>任务标签 — 工具名 + 等待目标（DSG058）；没有目标时只显示工具名。</summary>
    private static string Label(ToolTaskSnapshot snapshot) =>
        string.IsNullOrWhiteSpace(snapshot.Subject)
            ? snapshot.ToolName
            : $"{snapshot.ToolName} · {snapshot.Subject}";

    private ToolResult Running(ToolTaskSnapshot snapshot, int waitedMilliseconds) {
        var waited = waitedMilliseconds > 0
            ? $"，已等待 {FormatDuration(TimeSpan.FromMilliseconds(waitedMilliseconds))}"
            : string.Empty;
        return Success(
            $"任务 {snapshot.TaskId}（{Label(snapshot)}）仍在运行（已运行 {FormatElapsed(snapshot)}{waited}）。\n" +
            RetryLine(snapshot) +
            WatchdogLine(snapshot.TaskId) +
            $"需要结果用 tool_task_wait task_id=\"{snapshot.TaskId}\"（有界泵送）；或 tool_task_cancel 取消。");
    }

    /// <summary>
    /// 托管重试说明（DSG066 L3）— 只在有重试信息时出现：告诉模型"瞬态失败已在后台自动重试，终态前不要重发也不要取消"。
    /// </summary>
    private static string RetryLine(ToolTaskSnapshot snapshot) {
        if (string.IsNullOrWhiteSpace(snapshot.LastRetryError) && snapshot.NextRetryAt is null && snapshot.Attempt <= 1)
            return string.Empty;
        var error = string.IsNullOrWhiteSpace(snapshot.LastRetryError) ? "未知错误" : snapshot.LastRetryError;
        var waiting = snapshot.NextRetryAt is null ? string.Empty : "，正在按退避等待下一次尝试";
        return $"重试：第 {AttemptText(snapshot)} 次尝试{waiting}（上次瞬态失败：{error}）。瞬态失败由托管层自动重试，任务保持运行；终态前不要重发同一调用，也不要用 tool_task_cancel 取消重试中的任务。\n";
    }

    /// <summary>尝试次数展示（DSG066 协议出参）— 可重试工具写成 <c>attempt/max</c>，不重试的工具只写 <c>attempt</c>。</summary>
    private static string AttemptText(ToolTaskSnapshot snapshot) =>
        snapshot.RetryMaxAttempts > 1 ? $"{snapshot.Attempt}/{snapshot.RetryMaxAttempts}" : snapshot.Attempt.ToString();

    private void AppendWatchdogBrief(StringBuilder text, TaskId taskId) {
        if (_watchdog?.TryGetStatus(taskId) is not { } status)
            return;
        text.Append("  health=").Append(HealthWord(status.Health));
        if (status.Ticket is { } ticket) {
            text.Append("  ticket=").Append(ticket.TicketId.Value)
                .Append("（").Append(TicketStateWord(ticket.State));
            if (!string.IsNullOrWhiteSpace(ticket.ConfirmedAction))
                text.Append("，已确认=").Append(ticket.ConfirmedAction);
            text.Append("）");
        }
        text.Append("  action=").Append(status.RecommendedAction);
        if (!string.IsNullOrWhiteSpace(status.RecoveryNote))
            text.Append("  ").Append(status.RecoveryNote);
    }

    private string WatchdogLine(TaskId taskId) {
        if (_watchdog?.TryGetStatus(taskId) is not { } status)
            return string.Empty;
        var ticket = status.Ticket is { } t
            ? $"，升级票据 {t.TicketId.Value} 状态 {TicketStateWord(t.State)}" +
              (string.IsNullOrWhiteSpace(t.ConfirmedAction) ? string.Empty : $"（已确认 {t.ConfirmedAction}）")
            : string.Empty;
        var recovery = string.IsNullOrWhiteSpace(status.RecoveryNote) ? string.Empty : $"，{status.RecoveryNote}";
        return $"看门狗：健康态={HealthWord(status.Health)}{ticket}，恢复建议={status.RecommendedAction}{recovery}。\n";
    }

    private static string HealthWord(ToolTaskHealthState state) => state switch {
        ToolTaskHealthState.Suspect => "suspect",
        ToolTaskHealthState.Diagnosing => "diagnosing",
        ToolTaskHealthState.Escalated => "escalated",
        _ => "running",
    };

    private static string TicketStateWord(ToolTaskEscalationState state) => state switch {
        ToolTaskEscalationState.None => "none",
        ToolTaskEscalationState.AwaitingConfirmation => "awaiting_confirmation",
        ToolTaskEscalationState.Confirmed => "confirmed",
        ToolTaskEscalationState.Closed => "closed",
        _ => "unknown",
    };

    /// <summary>
    /// 展示用时 — 有睡眠/挂起时写成双口径（ADR 0177），避免用户看到"已运行 3 小时"误以为任务真的跑了这么久
    /// </summary>
    private static string FormatElapsed(ToolTaskSnapshot snapshot) =>
        snapshot.Suspended.TotalSeconds < 1
            ? FormatDuration(snapshot.Elapsed)
            : $"{FormatDuration(snapshot.Elapsed)}（其中系统睡眠/挂起 {FormatDuration(snapshot.Suspended)} 未计入）";

    private static string FormatDuration(TimeSpan elapsed) =>
        elapsed.TotalSeconds < 1
            ? $"{elapsed.Milliseconds}ms"
            : elapsed.TotalSeconds < 60
                ? $"{elapsed.TotalSeconds:F0} 秒"
                : elapsed.TotalMinutes < 60
                    ? $"{(int)elapsed.TotalMinutes} 分 {elapsed.Seconds} 秒"
                    : $"{(int)elapsed.TotalHours} 小时 {elapsed.Minutes} 分";

    private static ToolResult Success(string text) =>
        ToolResultBuilder.Success().WithText(text).Build();

    private static ToolResult Error(string text) =>
        ToolResultBuilder.Error().WithText(text).Build();
}

