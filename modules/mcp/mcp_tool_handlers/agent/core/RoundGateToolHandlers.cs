namespace McpToolDispatch;

/// <summary>
/// 轮次闸门工具处理器 — 强制 AI 在收尾前选择下一步并注入对应工作流提示词。
/// <para>
/// 本工具不等待用户输入，只返回选项对应的注入文本；是否允许结束回合由运行时
/// （QueryEngine 持有的 <see cref="RoundGateSession"/>）按状态机统一裁决。
/// </para>
/// <para>
/// 选择"2 TODO 继续"时，若 <see cref="ITodoService"/> 可用，会把真实就绪 TODO 追加到注入文本，
/// 让 AI 直接拿下一项执行，而不是只收到泛化提示。
/// </para>
/// </summary>
[McpToolDispatch(ToolCategory.Agent, Kind = ToolKind.System)]
public class RoundGateToolHandlers {
    private readonly ITodoService? _todoService;
    private readonly ILogger<RoundGateToolHandlers>? _logger;
    private readonly JoinCode.Abstractions.Interfaces.IBackgroundStatusDigest? _backgroundDigest;

    /// <summary>
    /// 初始化轮次闸门工具处理器。
    /// </summary>
    /// <param name="todoService">待办服务（可选；能力关闭时为 null，回退为通用提示）。</param>
    /// <param name="logger">日志记录器（可选）。</param>
    /// <param name="backgroundDigest">后台现状投影（可选；null 时跳过闸门 6 句柄校验，保持旧行为，ADR 0198）。</param>
    public RoundGateToolHandlers(
        ITodoService? todoService = null,
        ILogger<RoundGateToolHandlers>? logger = null,
        JoinCode.Abstractions.Interfaces.IBackgroundStatusDigest? backgroundDigest = null) {
        _todoService = todoService;
        _logger = logger;
        _backgroundDigest = backgroundDigest;
    }

    /// <summary>
    /// 通过闸门并声明下一步 — 收尾前必须调用；只有出口选项可能停止本轮，且 5 完成需先有 3 自验通过。
    /// </summary>
    /// <param name="choice">下一步选项：0 阻塞上报 / 1 直接继续 / 2 TODO 继续 / 3 自验 / 4 用户验收 / 5 完成 / 6 等候后台 / 7 重新规划 / 8 回退修正 / 9 降级交付 / 10 求助升级。</param>
    /// <param name="note">一句话说明下一步将做什么；偏离推荐时写申诉理由（可选）。</param>
    /// <param name="evidence">本轮可验证证据摘要（命令输出/文件/测试结果）；为空会累计空转（可选）。</param>
    /// <param name="subject">缺陷/子项标识，用于同一缺陷返工计数（可选）。</param>
    /// <param name="verdict">choice=3 的自验结论：pass 通过 / fail 不通过（选择 3 时必填）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>对应选项的工作流提示词；非法选项/非法结论返回带允许值与正确写法的报错。</returns>
    [McpTool(SystemToolNameEnumConstants.RoundGate,
        "Mandatory round gate at turn end. Pick the next step: 1=continue, 2=next TODO, 3=self-accept (needs verdict), " +
        "4=user accept, 5=done (needs a passed 3), 6=await background, 7=replan, 8=rework, 9=degrade, 10=escalate, " +
        "11=abandon (needs note + a recorded fail), 0=blocked. " +
        "Only 4/5/6/9/10/11/0 can end the turn. The chosen option's prompt is injected into the result (no other option is preloaded).",
        MessageRoleEnumConstants.System)]
    public async Task<ToolResult> RoundGateAsync(
        [McpToolParameter("Next step (0=blocked, 1=continue, 2=next TODO, 3=self-accept, 4=user accept, 5=done, 6=await, 7=replan, 8=rework, 9=degrade, 10=escalate, 11=abandon)")] int choice,
        [McpToolParameter("One-line next action, or the reason for deviating from the recommendation (optional)", Required = false)] string? note = null,
        [McpToolParameter("Verifiable evidence for this round (optional; empty counts as idle)", Required = false)] string? evidence = null,
        [McpToolParameter("Defect/subject id for rework counting (optional)", Required = false)] string? subject = null,
        [McpToolParameter("Verdict for choice=3: pass|fail (required when choice=3)", Required = false)] string? verdict = null,
        CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();

        if (!RoundGatePolicy.TryFromNumber(choice, out var parsed)) {
            return ToolResultBuilder.Error()
                .WithText(RoundGatePrompts.BuildInvalidChoiceMessage(choice))
                .Build();
        }

        if (!RoundGatePolicy.TryParseVerdict(verdict, out var parsedVerdict)) {
            return ToolResultBuilder.Error()
                .WithText(RoundGatePrompts.BuildInvalidVerdictMessage(verdict))
                .Build();
        }

        if (parsed == RoundGateChoice.SelfAccept && parsedVerdict == RoundGateVerdict.None) {
            return ToolResultBuilder.Error()
                .WithText(RoundGatePrompts.BuildInvalidVerdictMessage(null))
                .Build();
        }

        if (parsed == RoundGateChoice.Abandon && string.IsNullOrWhiteSpace(note)) {
            return ToolResultBuilder.Error()
                .WithText(RoundGatePrompts.BuildAbandonNoteRequiredMessage())
                .Build();
        }

        // ADR 0198 / DSG058 — 闸门 6 必须有真实后台句柄：
        // 无句柄的空等会变成无人叫醒的悬空轮；点名了句柄则必须真实在跑（写错 id 同样等不到信号）。
        var (awaitError, awaitCheck) = parsed == RoundGateChoice.AwaitBackground && _backgroundDigest is not null
            ? await ValidateAwaitAsync(evidence, note, cancellationToken).ConfigureAwait(false)
            : (null, null);
        if (awaitError is not null)
            return awaitError;

        var text = RoundGatePrompts.ForChoice(parsed);
        if (parsed == RoundGateChoice.NextTodo)
            text = await AppendReadyTodosAsync(text, cancellationToken).ConfigureAwait(false);

        // 三问护栏按需注入 — 只有本轮没提交证据时才提醒，避免每次调用都常驻一段说明
        if (string.IsNullOrWhiteSpace(evidence))
            text = $"{text}\n\n{RoundGatePrompts.EvidenceGuardrail}";

        text = AppendInvocationEcho(text, note, evidence, subject, parsedVerdict, awaitCheck?.Matched);

        _logger?.LogInformation("[RoundGate] choice={Choice} verdict={Verdict} subject={Subject} evidence={HasEvidence}",
            choice, parsedVerdict.ToValue(), subject ?? "-", string.IsNullOrWhiteSpace(evidence) ? "no" : "yes");
        return ToolResultBuilder.Success().WithText(text).Build();
    }

    /// <summary>
    /// 闸门 6 句柄校验 — 返回错误结果或命中的句柄；扁平卫语句，避免三层嵌套（JCC1009）。
    /// </summary>
    private async Task<(ToolResult? Error, AwaitHandleCheck? Check)> ValidateAwaitAsync(
        string? evidence, string? note, CancellationToken cancellationToken) {
        var digest = _backgroundDigest;
        if (digest is null)
            return (null, null);

        if (!JccFeatureFlags.BackgroundWaitTargetEnabled) {
            var hasRunning = await digest.HasRunningHandleAsync(cancellationToken).ConfigureAwait(false);
            return hasRunning
                ? (null, null)
                : (ToolResultBuilder.Error().WithText(RoundGatePrompts.BuildAwaitWithoutHandleMessage()).Build(), null);
        }

        var check = await digest
            .CheckAwaitHandlesAsync(evidence, note, cancellationToken)
            .ConfigureAwait(false);
        if (!check.AnyRunning)
            return (ToolResultBuilder.Error().WithText(RoundGatePrompts.BuildAwaitWithoutHandleMessage()).Build(), null);
        if (check.Unmatched.Count > 0) {
            return (ToolResultBuilder.Error()
                .WithText(RoundGatePrompts.BuildAwaitHandleMismatchMessage(check.Unmatched, check.Running))
                .Build(), null);
        }
        return (null, check);
    }

    private static string AppendInvocationEcho(
        string text, string? note, string? evidence, string? subject, RoundGateVerdict verdict,
        IReadOnlyList<RunningHandle>? awaiting = null) {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(note))
            lines.Add($"（你的下一步说明：{note}）");
        if (!string.IsNullOrWhiteSpace(evidence))
            lines.Add($"（本轮证据：{evidence}）");
        if (!string.IsNullOrWhiteSpace(subject))
            lines.Add($"（缺陷标识：{subject}）");
        if (verdict != RoundGateVerdict.None)
            lines.Add($"（自验结论：{verdict.ToValue()}）");
        if (awaiting is { Count: > 0 })
            lines.Add($"（本轮挂起：{FormatAwaiting(awaiting)}）");

        return lines.Count == 0 ? text : $"{text}\n\n{string.Join("\n", lines)}";
    }

    /// <summary>挂起回执 — 目标 + 句柄 + 已等时长；同一目标的重复句柄只提示一次"可关/替/留"。</summary>
    private static string FormatAwaiting(IReadOnlyList<RunningHandle> awaiting) {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = new List<string>();
        foreach (var handle in awaiting) {
            if (!seen.Add(handle.Handle))
                continue;
            var duplicate = handle.SameTargetCount > 1 ? $"（同目标 {handle.SameTargetCount} 路，可关/替/留）" : string.Empty;
            parts.Add($"{handle.Subject} · {handle.Handle} 已等 {handle.ElapsedText}{duplicate}");
        }
        return string.Join("；", parts);
    }

    private async Task<string> AppendReadyTodosAsync(string text, CancellationToken cancellationToken) {
        if (_todoService is null)
            return text;

        try {
            var ready = await _todoService.GetReadyTodosAsync(cancellationToken).ConfigureAwait(false);
            if (ready.Count == 0)
                return $"{text}\n\n当前没有就绪 TODO：请改选 7 重新规划，或 1 直接继续。";

            var lines = ready
                .Take(5)
                .Select((todo, index) => $"{index + 1}) {todo.Content}（id={todo.Id}，priority={todo.Priority}）");
            return $"{text}\n\n当前就绪 TODO：\n{string.Join("\n", lines)}";
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[RoundGate] 读取就绪 TODO 失败，回退为通用提示");
            return text;
        }
    }
}
