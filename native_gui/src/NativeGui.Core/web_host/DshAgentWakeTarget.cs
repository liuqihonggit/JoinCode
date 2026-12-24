namespace JoinCode.Gui.WebHost;

/// <summary>
/// GUI 宿主的唤醒目标（ADR 0171）— 把"该会话能不能开一轮"的判定委托给轮次执行器与流中心。
/// <para>只声明开轮能力：轮内注入仍走引擎的 ISteerInputMailbox，避免两条通道重复投递。</para>
/// </summary>
internal sealed class DshAgentWakeTarget : IAgentWakeTarget {
    private readonly DshTurnRunner _turns;
    private readonly DshSessionStreamHub _streams;

    /// <summary>构造函数</summary>
    /// <param name="turns">轮次执行器</param>
    /// <param name="streams">会话流中心（提供在途轮次查询）</param>
    internal DshAgentWakeTarget(DshTurnRunner turns, DshSessionStreamHub streams) {
        _turns = turns;
        _streams = streams;
    }

    /// <inheritdoc />
    public bool IsTurnRunning(SessionId sessionId) => _streams.RunningTurn(sessionId.Value) != 0;

    /// <inheritdoc />
    public bool TryStartTurn(SessionId sessionId, string text) => _turns.TryWake(sessionId.Value, text);
}
