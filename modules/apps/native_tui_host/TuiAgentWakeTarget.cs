namespace NativeTui.Host;

/// <summary>
/// TUI 唤醒目标 — 把后台事件（工具到期 / 子代理完成 / 硬上限确认）变成 TUI 的一次新轮（ADR 0171 / 0177）
/// <para>
/// 没有它时 <see cref="IAgentWaker.WakeAsync"/> 在 TUI 恒返回 <c>NoTarget</c>：事件只进无人消费的邮箱，
/// 主代理永远不会被叫醒做"继续等 / 停止"的决策。注册后空闲会话会被开一轮，文本作为该轮输入。
/// </para>
/// </summary>
internal sealed class TuiAgentWakeTarget : IAgentWakeTarget {
    private readonly EngineTurnClient _client;

    /// <summary>构造函数</summary>
    /// <param name="client">TUI 回合客户端（提交查询 = 开一轮）</param>
    internal TuiAgentWakeTarget(EngineTurnClient client) {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    /// <inheritdoc />
    public bool IsTurnRunning(SessionId sessionId) => _client.IsTurnRunning;

    /// <inheritdoc />
    public bool TryStartTurn(SessionId sessionId, string text) {
        // 通用竞态兜底：AgentWaker 先问 IsTurnRunning 再调用这里，两步之间可能已有新查询进来
        if (_client.IsTurnRunning)
            return false;

        _client.Submit(text);
        return true;
    }
}
