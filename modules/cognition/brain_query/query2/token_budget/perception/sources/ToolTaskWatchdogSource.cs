namespace Core.Query.Perception;

/// <summary>
/// 后台任务健康看门狗 — 不自动杀死任务，只把“可能卡住”的证据和下一步选择送给 AI。
/// <para>证据包括：任务运行时长、挂起时长、状态、工具名；推荐动作包括 wait/output/cancel/换工具。</para>
/// </summary>
public sealed class ToolTaskWatchdogSource : IPerceptionSource {
    private readonly IToolTaskHost? _host;
    private readonly ISystemActuatorRegistry? _systemActuator;
    private readonly IAgentNotificationQueue? _mailbox;
    private readonly ToolTaskWatchdogPolicyChain _policies;
    private readonly ConcurrentDictionary<string, ToolTaskHealthStateMachine> _states = new(StringComparer.Ordinal);

    /// <summary>
    /// 创建看门狗感知源。
    /// </summary>
    /// <param name="host">任务宿主（可选；未装配时源不可用）。</param>
    /// <param name="suspectAfter">超过该活跃时长进入 Suspect。</param>
    /// <param name="escalateAfter">超过该活跃时长进入 Escalated。</param>
    /// <param name="now">当前时间提供器（测试可注假时钟；null=UtcNow）。</param>
    /// <param name="systemActuator">系统执行器任务表（可选；shell 任务状态证据）。</param>
    /// <param name="mailbox">代理通知队列（可选；邮箱待处理证据）。</param>
    public ToolTaskWatchdogSource(
        IToolTaskHost? host, TimeSpan suspectAfter, TimeSpan escalateAfter,
        Func<DateTimeOffset>? now = null,
        ISystemActuatorRegistry? systemActuator = null,
        IAgentNotificationQueue? mailbox = null) {
        _host = host;
        _policies = new ToolTaskWatchdogPolicyChain(suspectAfter, escalateAfter, now);
        _systemActuator = systemActuator;
        _mailbox = mailbox;
    }

    /// <inheritdoc />
    public string Name => "tool-task-watchdog";

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.Background;

    /// <inheritdoc />
    public async Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        if (_host is null)
            return PerceptionSourceResult.UnavailableResult;

        var events = new List<PerceptionEvent>();
        foreach (var snapshot in _host.List()) {
            if (snapshot.Status != ToolTaskStatus.Running) {
                _states.TryRemove(snapshot.TaskId, out _);
                continue;
            }

            var machine = _states.GetOrAdd(snapshot.TaskId, static _ => new ToolTaskHealthStateMachine());
            var decision = _policies.Evaluate(snapshot);
            if (decision is not ToolTaskWatchdogDecision.Healthy) {
                machine.TryTransit(ToolTaskHealthOperation.MarkSuspect);
                machine.TryTransit(ToolTaskHealthOperation.Diagnose);
            }
            var escalatedNow = decision is ToolTaskWatchdogDecision.Escalate
                && machine.TryTransit(ToolTaskHealthOperation.Escalate);
            if (decision is ToolTaskWatchdogDecision.Healthy)
                continue;

            var text = await BuildTextAsync(snapshot, machine.Phase, cancellationToken).ConfigureAwait(false);
            events.Add(new PerceptionEvent {
                EventId = $"watchdog:{snapshot.TaskId}",
                Marker = $"watchdog:{snapshot.TaskId}",
                Kind = PerceptionSourceKind.Background,
                Severity = machine.Phase is ToolTaskHealthState.Escalated
                    ? PerceptionEventSeverity.MustNotify
                    : PerceptionEventSeverity.Advisory,
                Text = text,
            });

            if (escalatedNow && _mailbox is not null) {
                var action = ToolTaskRecoveryAdvisor.Recommend(snapshot, machine.Phase);
                _mailbox.EnqueueNotice(
                    SubAgentContext.Current?.AgentId,
                    $"<watchdog task_id=\"{snapshot.TaskId}\" action=\"{action}\">{System.Security.SecurityElement.Escape(text)}</watchdog>",
                    $"watchdog:{snapshot.TaskId}",
                    NoticeKind.HardLimit,
                    snapshot.TaskId);
            }
        }

        return new PerceptionSourceResult { Events = events };
    }

    private async Task<string> BuildTextAsync(
        ToolTaskSnapshot snapshot, ToolTaskHealthState state, CancellationToken cancellationToken) {
        var suspended = snapshot.Suspended > TimeSpan.Zero
            ? $"，其中睡眠/挂起 {Format(snapshot.Suspended)} 已剔除"
            : string.Empty;
        var action = state is ToolTaskHealthState.Escalated
            ? "建议立即检查进程/锁/邮箱/网络证据；确认死锁或进程异常后 tool_task_cancel，或改用其他工具；不要静默重试写入。"
            : "先用 tool_task_wait/output 看进度；若长时间无进展，检查进程/锁/通信是否异常。";
        var evidence = await CollectEvidenceAsync(snapshot, cancellationToken).ConfigureAwait(false);
        var recommendation = ToolTaskRecoveryAdvisor.Recommend(snapshot, state);
        return $"后台任务 {snapshot.TaskId}（{snapshot.ToolName}）已运行 {Format(snapshot.Elapsed)}{suspended}，" +
               $"健康态 {state}。{evidence}。恢复建议={recommendation}（仅建议，不自动执行）。{action}";
    }

    private async Task<string> CollectEvidenceAsync(ToolTaskSnapshot snapshot, CancellationToken cancellationToken) {
        var parts = new List<string>();
        if (snapshot.LastProgress is { } progress)
            parts.Add($"progress={progress.ProgressType} {Truncate(progress.Message, 120)}");

        if (snapshot.LastProgress is { Extra: var extra }
            && extra.TryGetValue("taskId", out var taskIdElement)
            && taskIdElement.GetString() is { Length: > 0 } shellTaskId
            && _systemActuator is not null) {
            var task = await _systemActuator.GetTaskAsync(shellTaskId, cancellationToken).ConfigureAwait(false);
            if (task is not null) {
                parts.Add($"shell={task.Status} active={Format(task.ActiveElapsed)} exit={task.ExitCode} " +
                          $"stderr={Truncate(task.Stderr, 80)}");
            }
        }

        if (snapshot.LastProgress is { Extra: var mcpExtra }
            && mcpExtra.TryGetValue("serverName", out var server)
            && server.GetString() is { Length: > 0 } serverName) {
            var status = mcpExtra.TryGetValue("status", out var statusElement) ? statusElement.GetString() : null;
            parts.Add($"mcp={serverName} status={status}");
        }

        if (_mailbox?.HasPendingNotifications == true)
            parts.Add("agent-mailbox=pending");

        if (parts.Count == 0)
            parts.Add("暂无工具级进程/锁/网络探针");

        return "证据: " + string.Join("; ", parts);
    }

    private static string Truncate(string? text, int max) =>
        string.IsNullOrEmpty(text) ? "-" : text.Length <= max ? text : text[..max] + "…";

    private static string Format(TimeSpan value) {
        var seconds = (int)Math.Max(0, value.TotalSeconds);
        return seconds < 60 ? $"{seconds}s" : $"{seconds / 60}m{seconds % 60:00}s";
    }
}