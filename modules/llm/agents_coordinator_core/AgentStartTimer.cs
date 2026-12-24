namespace Core.Agents.Coordinator.Core.Lifecycle;

/// <summary>
/// 子代理启动时间跟踪器 — 记录 agentId→启动时间,支持查询持续时长与移除
/// </summary>
internal sealed class AgentStartTimer {
    private volatile ImmutableHamT<AgentId, DateTime> _startTimes = ImmutableHamT<AgentId, DateTime>.Empty;

    /// <summary>
    /// 记录子代理的启动时间
    /// </summary>
    internal void Record(AgentId agentId, DateTime startTime) {
        SetStartTime(agentId, startTime);
    }

    /// <summary>
    /// 移除并返回持续时长(毫秒);未记录则返回 null
    /// </summary>
    internal long? TryRemoveDurationMs(AgentId agentId, DateTime now) {
        return TryRemoveStartTime(agentId, out var startTime)
            ? (long)(now - startTime).TotalMilliseconds
            : null;
    }

    /// <summary>
    /// 仅移除启动时间记录,不计算时长
    /// </summary>
    internal void Remove(AgentId agentId) {
        TryRemoveStartTime(agentId, out _);
    }

    /// <summary>
    /// 查询启动时间(不移除);未记录则返回 null
    /// </summary>
    internal DateTime? TryGet(AgentId agentId) {
        return _startTimes.TryGetValue(agentId, out var startTime) ? startTime : null;
    }

    private void SetStartTime(AgentId key, DateTime value) {
        var current = _startTimes;
        while (true) {
            var updated = current.SetItem(key, value);
            if (Interlocked.CompareExchange(ref _startTimes, updated, current) == current) return;
            current = _startTimes;
        }
    }

    private bool TryRemoveStartTime(AgentId key, out DateTime value) {
        value = default;
        var current = _startTimes;
        while (current.ContainsKey(key)) {
            value = current[key];
            var updated = current.Remove(key);
            if (Interlocked.CompareExchange(ref _startTimes, updated, current) == current) return true;
            current = _startTimes;
        }
        return false;
    }
}