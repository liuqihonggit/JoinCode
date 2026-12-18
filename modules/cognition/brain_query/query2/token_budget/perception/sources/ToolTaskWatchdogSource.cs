namespace Core.Query.Perception;

/// <summary>
/// 后台任务健康看门狗 — 不自动杀死任务，只把“可能卡住”的证据和下一步选择送给 AI。
/// <para>证据包括：任务运行时长、挂起时长、状态、工具名；推荐动作包括 wait/output/cancel/换工具。</para>
/// </summary>
public sealed class ToolTaskWatchdogSource : IPerceptionSource {
    private readonly IToolTaskHost? _host;
    private readonly ToolTaskWatchdogPolicyChain _policies;
    private readonly ConcurrentDictionary<string, ToolTaskHealthStateMachine> _states = new(StringComparer.Ordinal);

    /// <summary>
    /// 创建看门狗感知源。
    /// </summary>
    /// <param name="host">任务宿主（可选；未装配时源不可用）。</param>
    /// <param name="suspectAfter">超过该活跃时长进入 Suspect。</param>
    /// <param name="escalateAfter">超过该活跃时长进入 Escalated。</param>
    /// <param name="now">当前时间提供器（测试可注假时钟；null=UtcNow）。</param>
    public ToolTaskWatchdogSource(
        IToolTaskHost? host, TimeSpan suspectAfter, TimeSpan escalateAfter, Func<DateTimeOffset>? now = null) {
        _host = host;
        _policies = new ToolTaskWatchdogPolicyChain(suspectAfter, escalateAfter, now);
    }

    /// <inheritdoc />
    public string Name => "tool-task-watchdog";

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.Background;

    /// <inheritdoc />
    public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        if (_host is null)
            return Task.FromResult(PerceptionSourceResult.UnavailableResult);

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
            if (decision is ToolTaskWatchdogDecision.Escalate)
                machine.TryTransit(ToolTaskHealthOperation.Escalate);
            if (decision is ToolTaskWatchdogDecision.Healthy)
                continue;

            events.Add(new PerceptionEvent {
                EventId = $"watchdog:{snapshot.TaskId}",
                Marker = $"watchdog:{snapshot.TaskId}",
                Kind = PerceptionSourceKind.Background,
                Severity = machine.Phase is ToolTaskHealthState.Escalated
                    ? PerceptionEventSeverity.MustNotify
                    : PerceptionEventSeverity.Advisory,
                Text = BuildText(snapshot, machine.Phase),
            });
        }

        return Task.FromResult(new PerceptionSourceResult { Events = events });
    }

    private static string BuildText(ToolTaskSnapshot snapshot, ToolTaskHealthState state) {
        var suspended = snapshot.Suspended > TimeSpan.Zero
            ? $"，其中睡眠/挂起 {Format(snapshot.Suspended)} 已剔除"
            : string.Empty;
        var action = state is ToolTaskHealthState.Escalated
            ? "建议立即检查进程/锁/邮箱/网络证据；确认死锁或进程异常后 tool_task_cancel，或改用其他工具；不要静默重试写入。"
            : "先用 tool_task_wait/output 看进度；若长时间无进展，检查进程/锁/通信是否异常。";
        return $"后台任务 {snapshot.TaskId}（{snapshot.ToolName}）已运行 {Format(snapshot.Elapsed)}{suspended}，" +
               $"健康态 {state}。{action}";
    }

    private static string Format(TimeSpan value) {
        var seconds = (int)Math.Max(0, value.TotalSeconds);
        return seconds < 60 ? $"{seconds}s" : $"{seconds / 60}m{seconds % 60:00}s";
    }
}