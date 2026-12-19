namespace Core.Query.Perception;

/// <summary>
/// 看门狗状态仓（ADR 0227 D6）— 集中持有健康态/票据状态机、恢复建议与会话映射，
/// 对外提供状态、票据查询/确认与终态清理；Monitor 不直接操作内部字典。
/// </summary>
internal sealed class ToolTaskWatchdogRegistry {
    private readonly ConcurrentDictionary<string, ToolTaskHealthStateMachine> _states = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, EscalationInfo> _escalations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _recommendations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string?> _taskSessions = new(StringComparer.Ordinal);

    /// <summary>票据号格式 — 与工具面/真机探针约定一致。</summary>
    public static string TicketIdFor(string taskId) => $"escalation:{taskId}";

    /// <summary>取或建任务健康态状态机。</summary>
    public ToolTaskHealthStateMachine GetOrAddHealth(string taskId) =>
        _states.GetOrAdd(taskId, static _ => new ToolTaskHealthStateMachine());

    /// <summary>记录任务最近恢复建议动作。</summary>
    public void SetRecommendation(string taskId, ToolTaskRecoveryAction action) =>
        _recommendations[taskId] = action.ToString();

    /// <summary>记录任务所属会话（会话清理用）。</summary>
    public void SetSession(string taskId, string? sessionId) => _taskSessions[taskId] = sessionId;

    /// <summary>取或建升级票据条目。</summary>
    public EscalationInfo GetOrAddEscalation(string taskId, DateTimeOffset raisedAt) =>
        _escalations.GetOrAdd(taskId, _ => new EscalationInfo(raisedAt));

    /// <summary>查询某任务的升级票据条目。</summary>
    public bool TryGetEscalation(string taskId, out EscalationInfo? escalation) =>
        _escalations.TryGetValue(taskId, out escalation);

    /// <summary>读取任务当前看门狗状态（无记录返回 null）。</summary>
    public ToolTaskWatchdogStatus? TryGetStatus(string taskId) {
        if (string.IsNullOrWhiteSpace(taskId))
            return null;
        _states.TryGetValue(taskId, out var health);
        _escalations.TryGetValue(taskId, out var escalation);
        if (health is null && escalation is null)
            return null;
        var healthState = health?.Phase ?? ToolTaskHealthState.Running;
        var ticket = escalation is null ? null : BuildTicket(taskId, escalation);
        var action = _recommendations.TryGetValue(taskId, out var rec) ? rec : ToolTaskRecoveryAction.Inspect.ToString();
        return new ToolTaskWatchdogStatus(taskId, healthState, action, ticket, escalation?.RecoveryNote);
    }

    /// <summary>查询某任务的升级票据；未升级或已关单返回 null。</summary>
    public ToolTaskEscalationTicket? TryGetTicket(string taskId) {
        if (string.IsNullOrWhiteSpace(taskId) || !_escalations.TryGetValue(taskId, out var escalation))
            return null;
        return BuildTicket(taskId, escalation);
    }

    /// <summary>显式确认升级票据；票据不存在或已确认返回 false。</summary>
    public bool TryConfirmTicket(string taskId, string action) {
        if (string.IsNullOrWhiteSpace(taskId) || string.IsNullOrWhiteSpace(action))
            return false;
        if (!_escalations.TryGetValue(taskId, out var escalation) || !escalation.Machine.TryConfirm(action))
            return false;

        Diag.WriteLine($"[WATCHDOG] escalation confirmed task={taskId} action={action}");
        return true;
    }

    /// <summary>任务终态：清健康态/建议/会话映射并取出票据条目供关单。</summary>
    public EscalationInfo? TakeTerminal(string taskId) {
        _states.TryRemove(taskId, out _);
        _recommendations.TryRemove(taskId, out _);
        _taskSessions.TryRemove(taskId, out _);
        return _escalations.TryRemove(taskId, out var escalation) ? escalation : null;
    }

    /// <summary>清空指定会话的全部监控状态（不负责取消宿主任务）。</summary>
    public void ClearSession(string sessionId) {
        if (string.IsNullOrWhiteSpace(sessionId))
            return;
        foreach (var pair in _taskSessions) {
            if (!string.Equals(pair.Value, sessionId, StringComparison.Ordinal))
                continue;
            RemoveTask(pair.Key);
        }
    }

    /// <summary>清空全部监控状态。</summary>
    public void ClearAll() {
        _states.Clear();
        _escalations.Clear();
        _recommendations.Clear();
        _taskSessions.Clear();
    }

    private void RemoveTask(string taskId) {
        _states.TryRemove(taskId, out _);
        _escalations.TryRemove(taskId, out _);
        _recommendations.TryRemove(taskId, out _);
        _taskSessions.TryRemove(taskId, out _);
    }

    private static ToolTaskEscalationTicket BuildTicket(string taskId, EscalationInfo escalation) =>
        new(TicketIdFor(taskId), taskId, escalation.Machine.Phase, escalation.Machine.ConfirmedAction, escalation.RaisedAt);

    /// <summary>进行中的升级票据状态机、升级时间与最近恢复备注。</summary>
    internal sealed class EscalationInfo(DateTimeOffset raisedAt) {
        /// <summary>票据状态机。</summary>
        public ToolTaskEscalationStateMachine Machine { get; } = new();

        /// <summary>升级首次发生时间。</summary>
        public DateTimeOffset RaisedAt { get; } = raisedAt;

        /// <summary>自动恢复结果备注。</summary>
        public string? RecoveryNote { get; set; }
    }
}