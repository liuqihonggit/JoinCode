namespace Core.DependencyInjection;

/// <summary>
/// 工具超时通知器实现 — 把超时事件投递给宿主 AI 决策（ADR 0153 + ADR 0171）
/// <para>
/// 投递按会话状态分档：轮次在跑 → steer 邮箱（下一个步首消费）；会话空闲 → 直接开一轮 wakeup turn；
/// 没有唤醒目标 → 回退到邮箱（历史通道，不丢告警）。同一句提示不会既进邮箱又进新轮，避免双投递。
/// </para>
/// </summary>
public sealed class ToolTimeoutNotifier : IToolTimeoutNotifier {
    private readonly ISteerInputMailbox _mailbox;
    private readonly JoinCode.Abstractions.Interfaces.IAgentWaker? _waker;
    private readonly ILogger<ToolTimeoutNotifier>? _logger;

    /// <summary>
    /// 构造工具超时通知器
    /// </summary>
    /// <param name="mailbox">steer 轮内注入邮箱（ADR 0146）</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="waker">后台事件唤醒器（ADR 0171）；未装配时始终走邮箱</param>
    public ToolTimeoutNotifier(
        ISteerInputMailbox mailbox,
        ILogger<ToolTimeoutNotifier>? logger = null,
        JoinCode.Abstractions.Interfaces.IAgentWaker? waker = null) {
        _mailbox = mailbox ?? throw new ArgumentNullException(nameof(mailbox));
        _logger = logger;
        _waker = waker;
    }

    /// <inheritdoc />
    public async Task NotifyWarningAsync(ToolTimeoutInfo info, CancellationToken ct = default) {
        // ADR 0171: 会话身份优先取生命周期条目随行带出的 SessionId。
        // 监控循环跑在 hosted service 的 Task.Run 里，ExecutionContext 中没有子代理作用域，
        // 只能作兜底（历史上工具在有作用域的调用栈内被通知时才会命中）。
        var sessionId = info.SessionId ?? SubAgentContext.Current?.SessionId;
        if (string.IsNullOrEmpty(sessionId)) {
            _logger?.LogWarning("[ToolTimeoutNotifier] 工具条目无会话归因，无法唤醒宿主（ADR 0171 需补 SessionId）: {ToolName} 实例={Instance} PID={Pid}",
                info.ToolName, info.InstanceId ?? "-", info.ProcessId);
            return;
        }

        var prompt = BuildWarningPrompt(info);
        await DeliverAsync(sessionId, JoinCode.Abstractions.Interfaces.WakeReason.ToolWarning, prompt, ct).ConfigureAwait(false);
        _logger?.LogInformation("[ToolTimeoutNotifier] 工具超时已投递: {ToolName} 已运行 {Elapsed}s PID={Pid} Session={Session} Agent={Agent}",
            info.ToolName, (int)info.Elapsed.TotalSeconds, info.ProcessId, sessionId, info.AgentId ?? "main");
    }

    /// <inheritdoc />
    public async Task NotifyKillAsync(ToolTimeoutInfo info, CancellationToken ct = default) {
        _logger?.LogWarning("[ToolTimeoutNotifier] 工具到达 KillThreshold 强制杀死: {ToolName} 已运行 {Elapsed}s PID={Pid} Agent={Agent}",
            info.ToolName, (int)info.Elapsed.TotalSeconds, info.ProcessId, info.AgentId ?? "main");

        var sessionId = info.SessionId ?? SubAgentContext.Current?.SessionId;
        if (string.IsNullOrEmpty(sessionId))
            return;

        await DeliverAsync(sessionId, JoinCode.Abstractions.Interfaces.WakeReason.ToolKilled, BuildKilledPrompt(info), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 按会话状态投递：空闲开轮 / 运行中进邮箱 / 无目标回退邮箱 / 冷却中丢弃（ADR 0171）
    /// </summary>
    private async Task DeliverAsync(string sessionId, JoinCode.Abstractions.Interfaces.WakeReason reason, string prompt, CancellationToken ct) {
        if (_waker is null) {
            _mailbox.Enqueue(sessionId, prompt);
            return;
        }

        var outcome = await _waker.WakeAsync(sessionId, reason, prompt, ct).ConfigureAwait(false);
        switch (outcome) {
            case JoinCode.Abstractions.Interfaces.WakeOutcome.StartedTurn:
                // 文本已经是新轮的输入，再进邮箱会在下一步重复出现
                return;
            case JoinCode.Abstractions.Interfaces.WakeOutcome.Throttled:
                // 冷却窗口内已有同类投递，丢弃即去重
                _logger?.LogDebug("[ToolTimeoutNotifier] 冷却中丢弃同类事件 session={Session} reason={Reason}", sessionId, reason);
                return;
            default:
                // RunningNoop / NoTarget / Rejected：邮箱是唯一的保底通道
                _mailbox.Enqueue(sessionId, prompt);
                return;
        }
    }

    private static string BuildKilledPrompt(ToolTimeoutInfo info) {
        var elapsed = (int)info.Elapsed.TotalSeconds;
        return $"<tool-killed>\n工具 \"{info.ToolName}\" 已运行 {elapsed} 秒（PID={info.ProcessId}），超过 KillThreshold 被终止。\n请决定下一步：重新运行（缩小范围/加超时参数）、改用别的方案，或结束该任务。\n</tool-killed>";
    }

    private static string BuildWarningPrompt(ToolTimeoutInfo info) {
        var elapsed = (int)info.Elapsed.TotalSeconds;
        var killThreshold = (int)info.KillThreshold.TotalSeconds;
        return $"<tool-timeout-warning>\n工具 \"{info.ToolName}\" 已运行 {elapsed} 秒（PID={info.ProcessId}）。\n请决定:\n- 回复\"继续\" — 工具继续运行，下次警报在 {killThreshold} 秒\n- 回复\"结束\" — 终止工具进程，返回已收集的输出\n</tool-timeout-warning>";
    }
}
