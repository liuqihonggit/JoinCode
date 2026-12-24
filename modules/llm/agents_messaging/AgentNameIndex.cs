namespace Core.Agents.Coordinator.Core.Messaging;

/// <summary>
/// 子代理名称索引 — 多键映射 name→agentId，O(1) 查找
/// 注册键: agentId、Name、Task(description)、DisplayName（均大小写不敏感）
/// 注销时仅移除属于该 agentId 的键（同名子代理不误删）
/// </summary>
public sealed class AgentNameIndex : IAgentNameIndex {
    private volatile ImmutableHamT<string, AgentId> _index = ImmutableHamT<string, AgentId>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 注册子代理的多个名称键到 agentId
    /// </summary>
    public void Register(AgentId agentId, string name, string task, string? displayName) {
        SetIndex(agentId.Value, agentId);
        if (!string.IsNullOrEmpty(name))
            SetIndex(name, agentId);
        if (!string.IsNullOrEmpty(task))
            SetIndex(task, agentId);
        if (!string.IsNullOrEmpty(displayName))
            SetIndex(displayName, agentId);
    }

    /// <summary>
    /// 注销子代理的名称键 — 仅移除属于该 agentId 的键
    /// </summary>
    public void Unregister(AgentId agentId, string name, string task, string? displayName) {
        TryRemoveIndexIfMatch(agentId.Value, agentId);
        if (!string.IsNullOrEmpty(name))
            TryRemoveIndexIfMatch(name, agentId);
        if (!string.IsNullOrEmpty(task))
            TryRemoveIndexIfMatch(task, agentId);
        if (!string.IsNullOrEmpty(displayName))
            TryRemoveIndexIfMatch(displayName, agentId);
    }

    /// <summary>
    /// 按名称查找 agentId — O(1) 字典查找
    /// </summary>
    public AgentId? Find(string name) {
        return _index.TryGetValue(name, out var agentId) ? agentId : (AgentId?)null;
    }

    private void SetIndex(string key, AgentId value) {
        var current = _index;
        while (true) {
            var updated = current.SetItem(key, value);
            if (Interlocked.CompareExchange(ref _index, updated, current) == current) return;
            current = _index;
        }
    }

    private bool TryRemoveIndexIfMatch(string key, AgentId expectedValue) {
        var current = _index;
        while (current.TryGetValue(key, out var existing) && existing == expectedValue) {
            var updated = current.Remove(key);
            if (Interlocked.CompareExchange(ref _index, updated, current) == current) return true;
            current = _index;
        }
        return false;
    }
}