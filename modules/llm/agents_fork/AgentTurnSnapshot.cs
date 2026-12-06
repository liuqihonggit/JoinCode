namespace Core.Agents.Coordinator;

/// <summary>
/// Agent 单轮查询完成后的消息快照 — 供主代理路径回写工具轮次（assistant tool_call / tool result）。
/// <para>
/// 把「本轮完整历史」与「基线数量」绑定成一个不可分语义：两者单独存在时容易配错，
/// 消费方只能通过 <see cref="EnumerateDelta"/> 取增量，避免外部自行 +1/越界。
/// </para>
/// </summary>
/// <param name="ChatHistory">本轮查询后的完整消息列表。</param>
/// <param name="BaseCount">查询前置基线数量 — QueryEngine 从 BaseCount 开始重新加入当前用户消息，增量从其后开始。</param>
public sealed record AgentTurnSnapshot(MessageList ChatHistory, int BaseCount) {
    /// <summary>枚举本轮新增消息 — 跳过 QueryEngine 重新加入的当前用户消息（已由预处理落库）。</summary>
    public IEnumerable<ApiMessage> EnumerateDelta() {
        for (var i = BaseCount + 1; i < ChatHistory.Count; i++) {
            yield return ChatHistory[i];
        }
    }
}