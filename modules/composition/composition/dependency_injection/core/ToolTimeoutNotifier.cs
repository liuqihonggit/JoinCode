namespace Core.DependencyInjection;

/// <summary>
/// 工具超时通知器实现 — 把超时事件投递给宿主 AI 决策（ADR 0153 + ADR 0171 + DSG058）
/// <para>
/// 投递按会话状态分档：轮次在跑 → 通知队列（下一个步首消费）；会话空闲 → 直接开一轮 wakeup turn；
/// 没有唤醒目标 → 回退到通知队列（历史通道，不丢告警）。同一句提示不会既进队列又进新轮，避免双投递。
/// </para>
/// <para>
/// DSG058：超时提示是**断言**（"它现在还在跑"），入队列时带 <c>pid</c> 键与句柄；
/// 同一任务的完成事实到达后，断言在 drain 时被作废 —— 模型只看到"已完成"，不会对死任务做决定。
/// </para>
/// </summary>
public sealed class ToolTimeoutNotifier : IToolTimeoutNotifier {
    private readonly ISteerInputMailbox _mailbox;
    private readonly JoinCode.Abstractions.Interfaces.IAgentWaker? _waker;
    private readonly JoinCode.Abstractions.Interfaces.IToolDurationHistory? _durations;
    private readonly JoinCode.Abstractions.Interfaces.IAgentNotificationQueue? _notifications;
    private readonly ILogger<ToolTimeoutNotifier>? _logger;

    /// <summary>
    /// 构造工具超时通知器
    /// </summary>
    /// <param name="mailbox">steer 轮内注入邮箱（ADR 0146）；通知队列未装配时的回退通道</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="waker">后台事件唤醒器（ADR 0171）；未装配时始终走邮箱</param>
    /// <param name="durations">命令历史耗时（ADR 0172）；未装配时提示里不给数字</param>
    /// <param name="notifications">通知队列（DSG058）；装配后断言带键入队，可被完成事实压实</param>
    public ToolTimeoutNotifier(
        ISteerInputMailbox mailbox,
        ILogger<ToolTimeoutNotifier>? logger = null,
        JoinCode.Abstractions.Interfaces.IAgentWaker? waker = null,
        JoinCode.Abstractions.Interfaces.IToolDurationHistory? durations = null,
        JoinCode.Abstractions.Interfaces.IAgentNotificationQueue? notifications = null) {
        _mailbox = mailbox ?? throw new ArgumentNullException(nameof(mailbox));
        _logger = logger;
        _waker = waker;
        _durations = durations;
        _notifications = notifications;
    }

    /// <inheritdoc />
    public async Task<ToolNoticeReceipt> NotifyWarningAsync(ToolTimeoutInfo info, CancellationToken ct = default) {
        // ADR 0171: 会话身份优先取生命周期条目随行带出的 SessionId。
        // 监控循环跑在 hosted service 的 Task.Run 里，ExecutionContext 中没有子代理作用域，
        // 只能作兜底（历史上工具在有作用域的调用栈内被通知时才会命中）。
        var sessionIdOrNull = info.SessionId ?? SubAgentContext.Current?.SessionId;
        if (sessionIdOrNull is not { } sessionId || sessionId.IsEmpty) {
            _logger?.LogWarning("[ToolTimeoutNotifier] 工具条目无会话归因，无法唤醒宿主（ADR 0171 需补 SessionId）: {ToolName} 实例={Instance} PID={Pid}",
                info.ToolName, info.InstanceId ?? "-", info.ProcessId);
            return ToolNoticeReceipt.Undeliverable;
        }

        var prompt = BuildWarningPrompt(info);
        var receipt = await DeliverAsync(
            sessionId, JoinCode.Abstractions.Interfaces.WakeReason.ToolWarning, prompt,
            NoticeKind.Warning, NoticeKey(info), info.ProcessId.ToString(), info.AgentId, ct).ConfigureAwait(false);
        _logger?.LogInformation("[ToolTimeoutNotifier] 工具超时已投递（{Receipt}）: {ToolName} 已运行 {Elapsed}s PID={Pid} Session={Session} Agent={Agent}",
            receipt, info.ToolName, (int)info.Elapsed.TotalSeconds, info.ProcessId, sessionId, info.AgentId is { } timeoutAgentId ? timeoutAgentId.Value : "main");
        return receipt;
    }

    /// <inheritdoc />
    public async Task<ToolNoticeReceipt> NotifyKillAsync(ToolTimeoutInfo info, CancellationToken ct = default) {
        // ADR 0172: 越过 KillThreshold 不再意味着"已死"——执行层不再处决，只是把决定权交回来。
        // 提示语必须如实说"仍在运行"，否则主代理会以为任务没了而去重跑（编译类任务重跑等于清零）。
        _logger?.LogWarning("[ToolTimeoutNotifier] 工具到期待决（未终止）: {ToolName} 已运行 {Elapsed}s PID={Pid} Agent={Agent}",
            info.ToolName, (int)info.Elapsed.TotalSeconds, info.ProcessId, info.AgentId is { } timeoutAgentId ? timeoutAgentId.Value : "main");

        var sessionIdOrNull = info.SessionId ?? SubAgentContext.Current?.SessionId;
        if (sessionIdOrNull is not { } sessionId || sessionId.IsEmpty)
            return ToolNoticeReceipt.Undeliverable;

        return await DeliverAsync(
            sessionId, JoinCode.Abstractions.Interfaces.WakeReason.ToolKilled, BuildKilledPrompt(info),
            NoticeKind.Expired, NoticeKey(info), info.ProcessId.ToString(), info.AgentId, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ToolNoticeReceipt> NotifyHardLimitAsync(ToolTimeoutInfo info, CancellationToken ct = default) {
        // ADR 0172: 兜底终止前的最后一次提醒——不提醒就杀，等于把"硬上限"变成一次静默处决
        _logger?.LogWarning("[ToolTimeoutNotifier] 工具即将越过硬上限: {ToolName} 已运行 {Elapsed}s PID={Pid}",
            info.ToolName, (int)info.Elapsed.TotalSeconds, info.ProcessId);

        var sessionIdOrNull = info.SessionId ?? SubAgentContext.Current?.SessionId;
        if (sessionIdOrNull is not { } sessionId || sessionId.IsEmpty)
            return ToolNoticeReceipt.Undeliverable;

        return await DeliverAsync(
            sessionId, JoinCode.Abstractions.Interfaces.WakeReason.ToolHardLimit, BuildHardLimitPrompt(info),
            NoticeKind.HardLimit, NoticeKey(info), info.ProcessId.ToString(), info.AgentId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 按会话状态投递：空闲开轮 / 运行中入通知队列 / 无目标回退队列 / 冷却中仍入队（ADR 0171 + DSG058）
    /// <para>ADR 0177：只有主代理一定会看到的两条路径返回 Delivered，其余一律 Undeliverable —— 未送达不处决。</para>
    /// </summary>
    private async Task<ToolNoticeReceipt> DeliverAsync(
        SessionId sessionId, JoinCode.Abstractions.Interfaces.WakeReason reason, string prompt,
        NoticeKind kind, string key, string handle, AgentId? agentId, CancellationToken ct) {
        if (_waker is null) {
            Enqueue(sessionId, kind, key, handle, agentId, prompt);
            return ToolNoticeReceipt.Undeliverable;
        }

        var outcome = await _waker.WakeAsync(sessionId, reason, prompt, ct).ConfigureAwait(false);
        switch (outcome) {
            case JoinCode.Abstractions.Interfaces.WakeOutcome.StartedTurn:
                // 文本已经是新轮的输入，再入队会在下一步重复出现
                return ToolNoticeReceipt.Delivered;
            case JoinCode.Abstractions.Interfaces.WakeOutcome.RunningNoop:
                // 会话正在跑：带键入队，当前轮的下一个 step 消费；完成事实到达时本条会被作废
                Enqueue(sessionId, kind, key, handle, agentId, prompt);
                return ToolNoticeReceipt.Delivered;
            case JoinCode.Abstractions.Interfaces.WakeOutcome.Throttled:
                // DSG058：冷却只压"开新轮"，不能吞掉断言 —— 入队后由压实决定是否还值得投递
                _logger?.LogDebug("[ToolTimeoutNotifier] 冷却窗口内仍入队 session={Session} reason={Reason}", sessionId, reason);
                Enqueue(sessionId, kind, key, handle, agentId, prompt);
                return ToolNoticeReceipt.Delivered;
            default:
                // NoTarget / Rejected：队列是保底通道，但没人消费 → 不能据此终止任务
                Enqueue(sessionId, kind, key, handle, agentId, prompt);
                return ToolNoticeReceipt.Undeliverable;
        }
    }

    /// <summary>把断言放进通知队列；未装配队列时回退 steer 邮箱（旧行为）。</summary>
    private void Enqueue(SessionId sessionId, NoticeKind kind, string key, string handle, AgentId? agentId, string prompt) {
        if (_notifications is not null && JccFeatureFlags.NotifyCompactionEnabled) {
            _notifications.EnqueueNotice(agentId, prompt, key, kind, handle);
            return;
        }
        _mailbox.Enqueue(sessionId, prompt);
    }

    /// <summary>断言身份 — 同一进程的 warning/expired/hard-limit 落在同一个键上，只留最新一条。</summary>
    private static string NoticeKey(ToolTimeoutInfo info) => $"pid:{info.ProcessId}";

    private string BuildKilledPrompt(ToolTimeoutInfo info) {
        var elapsed = (int)info.Elapsed.TotalSeconds;
        var instance = info.InstanceId ?? info.ToolName;
        // ADR 0172 终止面：命令已转后台时句柄随行带出，提示里直接给可复制的调用，别让模型去猜
        var stopLine = info.BackgroundTaskId is { IsEmpty: false } taskId
            ? $"- 停止：shell_background_cancel task_id=\"{taskId.Value}\""
            : "- 停止：结束该任务（尚未转入后台任务表，暂无 task_id 可兑换）";
        // ADR 0172 时长记忆：把"这类命令历史上要多久"直接给出来，模型不需要凭上下文记忆
        var historyLine = BuildHistoryLine(info.CommandSignature);
        var suspendedLine = BuildSuspendedLine(info);
        return $"""
            <tool-expired>
            工具 "{info.ToolName}" 已运行 {elapsed} 秒（PID={info.ProcessId}，实例={instance}），越过阈值但**仍在运行**。
            {suspendedLine}
            执行层不再自动终止，决定权在你：
            - 继续等：什么都不用做，进程不会被打断；
            {stopLine}
            - 换方案：缩小范围、拆分步骤或改后台执行。
            {historyLine}
            判断依据请以"这个任务历史通常要多久"为准，不要用一次超时就推翻整个方案。
            </tool-expired>
            """;
    }

    /// <summary>
    /// 硬上限二次确认提示 — 必须给出"续期"这条活路，否则二次确认只是延迟处决
    /// </summary>
    /// <param name="info">工具超时信息</param>
    /// <returns>注入文本</returns>
    private string BuildHardLimitPrompt(ToolTimeoutInfo info) {
        var elapsed = (int)info.Elapsed.TotalSeconds;
        var target = info.BackgroundTaskId is { IsEmpty: false } taskId
            ? $"task_id=\"{taskId.Value}\""
            : $"pid={info.ProcessId}";
        return $"""
            <tool-hard-limit>
            工具 "{info.ToolName}" 已运行 {elapsed} 秒（PID={info.ProcessId}），即将越过硬上限。宽限期过后会被兜底终止，这是终止前最后一次提醒。
            {BuildSuspendedLine(info)}
            - 还要跑：shell_background_extend {target} extend_minutes=10
            - 现在就停：shell_background_cancel {target}
            - 不再需要：什么都不做，宽限期后自动终止
            </tool-hard-limit>
            """;
    }

    /// <summary>
    /// 挂起时长行 — 睡眠超过阈值时如实标注，避免把"睡着的 3 小时"读成"跑了 3 小时"（ADR 0177）
    /// </summary>
    /// <param name="info">工具超时信息</param>
    /// <returns>提示行；挂起不足 1 分钟时为空串（不污染正常提示）</returns>
    private static string BuildSuspendedLine(ToolTimeoutInfo info) =>
        info.Suspended >= FeatureFlagCatalog.GetTimeSpan("ToolTimeoutNotifier.InfoThresholdMs")
            ? $"- 其中系统睡眠/挂起 {FormatDuration((int)info.Suspended.TotalMilliseconds)} 未计入活跃时长（预算未被睡眠消费）"
            : string.Empty;

    /// <summary>
    /// 历史耗时行 — 有样本才给数字，并顺带给出下次应显式传入的 timeout_ms
    /// </summary>    /// <param name="signature">命令耗时特征键</param>
    /// <returns>提示行（无样本时退化为一句原则说明）</returns>
    private string BuildHistoryLine(string? signature) {
        if (string.IsNullOrWhiteSpace(signature) || _durations is null)
            return "- 历史耗时：暂无样本，本次耗时结束后会被记住";

        var typical = _durations.TypicalMs(signature);
        if (typical is null)
            return "- 历史耗时：暂无样本，本次耗时结束后会被记住";

        var suggested = _durations.SuggestTimeoutMs(signature, (int)FeatureFlagCatalog.GetTimeSpan("ToolTimeoutNotifier.TimeoutMs").TotalMilliseconds);
        return $"- 历史耗时：同类命令中位 {FormatDuration(typical.Value)}；下次请显式给 timeout_ms≥{suggested}，不要等它再次到期";
    }

    /// <summary>毫秒 → 人读时长（4m10s / 42s）</summary>
    private static string FormatDuration(int ms) {
        var totalSeconds = ms / 1000;
        var minutes = totalSeconds / 60;
        var seconds = totalSeconds % 60;
        return minutes > 0 ? $"{minutes}m{seconds}s" : $"{seconds}s";
    }

    private static string BuildWarningPrompt(ToolTimeoutInfo info) {
        var elapsed = (int)info.Elapsed.TotalSeconds;
        var killThreshold = (int)info.KillThreshold.TotalSeconds;
        // ADR 0172: 到点不再由执行层处决，"回复结束"不再等于杀进程——只能说"仍在运行"和"怎么真停"
        var stopLine = info.BackgroundTaskId is { IsEmpty: false } taskId
            ? $"- 想提前停：shell_background_cancel task_id=\"{taskId.Value}\""
            : "- 想提前停：结束该任务（尚未转入后台任务表，暂无 task_id 可兑换）";
        return $"""
            <tool-timeout-warning>
            工具 "{info.ToolName}" 已运行 {elapsed} 秒（PID={info.ProcessId}），越过 {killThreshold} 秒只会再提醒一次，**不会自动终止**。
            请决定:
            - 继续等：什么都不用做，进程不会被打断
            {stopLine}
            - 判断依据：同类命令的历史耗时（若有）见下一次 <tool-expired>
            </tool-timeout-warning>
            """;
    }
}
