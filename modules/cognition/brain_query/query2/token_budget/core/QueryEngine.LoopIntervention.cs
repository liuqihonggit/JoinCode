namespace Core.Query;

public sealed partial class QueryEngine {

    /// <summary>循环警告上限 — 达到后强制结束，避免 mainAgent 路径无干预。</summary>
    private static readonly int MaxLoopWarnings = FeatureFlagCatalog.GetInt("QueryEngine.LoopIntervention.MaxLoopWarnings"); // yaml默认 3

    /// <summary>同签名工具连续重复上限 — 覆盖单工具死循环（Guardian 序列检测要求多工具模式）。</summary>
    private static readonly int MaxRepeatedToolCalls = FeatureFlagCatalog.GetInt("QueryEngine.LoopIntervention.MaxRepeatedToolCalls"); // yaml默认 3

    /// <summary>文本循环处理动作。</summary>
    private enum LoopHandling { None, Continue, Stop }

    /// <summary>工具调用循环检测 — 同签名连续重复或策略检测命中时注入警告；达到上限发布强制结束。</summary>
    /// <param name="context">查询上下文。</param>
    /// <param name="batch">本批工具调用。</param>
    /// <param name="loopDetection">循环检测策略（null 时仅做签名重复检测）。</param>
    /// <param name="loopWarningCount">累计警告次数。</param>
    /// <param name="lastToolSignature">上一工具签名（跨批次保持）。</param>
    /// <param name="repeatedToolCount">同签名连续次数。</param>
    /// <returns>true 表示已强制结束。</returns>
    private bool HandleToolCallLoop(
        QueryMiddlewareContext context,
        IReadOnlyList<ScheduledToolCall> batch,
        ILoopDetectionStrategy? loopDetection,
        ref int loopWarningCount,
        ref string lastToolSignature,
        ref int repeatedToolCount) {
        foreach (var scheduled in batch) {
            var signature = $"{scheduled.Call.ToolName}|{scheduled.Call.RawArguments}";
            if (signature == lastToolSignature) {
                repeatedToolCount++;
            } else {
                lastToolSignature = signature;
                repeatedToolCount = 1;
            }

            if (repeatedToolCount >= MaxRepeatedToolCalls) {
                loopWarningCount++;
                _logger?.LogWarning("[QueryEngine] 检测到同签名工具连续重复: {Tool} x{Count}", scheduled.Call.ToolName, repeatedToolCount);
                Diag.WriteLine($"[LOOP-DETECTED] repeated-tool={scheduled.Call.ToolName} count={repeatedToolCount}");
                if (loopWarningCount >= MaxLoopWarnings) {
                    PublishLoopForceStop(context, $"同签名工具连续重复 {repeatedToolCount} 次", loopWarningCount);
                    return true;
                }
                context.ChatHistory.AddUserMessage(BuildRepeatedToolWarning(scheduled.Call.ToolName.Value, repeatedToolCount));
                return false;
            }

            if (loopDetection is null) {
                continue;
            }

            if (!loopDetection.TryGetToolCallLoop(
                    scheduled.Call.ToolName.Value,
                    JsonArgumentParser.Parse(scheduled.Call.RawArguments),
                    out var toolLoop)) {
                continue;
            }

            loopWarningCount++;
            _logger?.LogWarning("[QueryEngine] 检测到工具调用循环: {Reason} (trigger={Trigger}, tools={Tools})",
                toolLoop.Reason, toolLoop.TriggerCount, toolLoop.ToolCallCount);
            Diag.WriteLine($"[LOOP-DETECTED] tool={scheduled.Call.ToolName} reason={toolLoop.Reason}");

            if (loopWarningCount >= MaxLoopWarnings) {
                PublishLoopForceStop(context, toolLoop.Reason, loopWarningCount);
                return true;
            }

            context.ChatHistory.AddUserMessage(BuildLoopWarning(toolLoop));
            return false;
        }
        return false;
    }

    /// <summary>文本循环检测 — 命中时注入警告并返回 true（调用方 continue）；达到上限发布强制结束。</summary>
    /// <param name="context">查询上下文。</param>
    /// <param name="content">本步响应文本。</param>
    /// <param name="loopDetection">循环检测策略（null 不启用）。</param>
    /// <param name="loopWarningCount">累计警告次数。</param>
    /// <returns>处理动作：None=未命中，Continue=已注入警告继续一轮，Stop=已强制结束。</returns>
    private LoopHandling HandleTextLoop(
        QueryMiddlewareContext context,
        string? content,
        ILoopDetectionStrategy? loopDetection,
        ref int loopWarningCount) {
        if (loopDetection is null || !loopDetection.TryGetTextLoop(content ?? string.Empty, out var textLoop)) {
            return LoopHandling.None;
        }

        loopWarningCount++;
        _logger?.LogWarning("[QueryEngine] 检测到文本循环: {Reason} (trigger={Trigger})", textLoop.Reason, textLoop.TriggerCount);
        Diag.WriteLine($"[LOOP-DETECTED] text reason={textLoop.Reason}");

        if (loopWarningCount >= MaxLoopWarnings) {
            PublishLoopForceStop(context, textLoop.Reason, loopWarningCount);
            return LoopHandling.Stop;
        }

        context.ChatHistory.AddUserMessage(BuildLoopWarning(textLoop));
        context.IsQueryComplete = false;
        return LoopHandling.Continue;
    }

    /// <summary>发布循环强制结束输出并标记查询完成。</summary>
    /// <param name="context">查询上下文。</param>
    /// <param name="reason">循环原因。</param>
    /// <param name="warnings">累计警告次数。</param>
    private static void PublishLoopForceStop(QueryMiddlewareContext context, string reason, int warnings) {
        context.PublishOutput(new QueryStreamChunk {
            Type = AgentStreamChunkType.Content,
            Content = $"⚠ 检测到持续循环（{reason}），已达 {warnings} 次警告，本轮强制结束。"
        });
        context.Stopwatch.Stop();
        context.IsQueryComplete = true;
    }

    /// <summary>构建同签名重复警告消息。</summary>
    private static string BuildRepeatedToolWarning(string toolName, int count) =>
        $"⚠ 检测到重复循环：工具 {toolName} 以完全相同的参数连续调用 {count} 次。请立即改变策略或直接给出结论。";

    /// <summary>构建循环警告消息 — 告知模型重复原因并要求改变策略。</summary>
    private static string BuildLoopWarning(LoopInterventionResult loop) =>
        $"⚠ 检测到循环：{loop.Reason}（累计触发 {loop.TriggerCount} 次，工具调用 {loop.ToolCallCount} 次）。" +
        "请立即改变策略，不要重复相同调用；若已无新信息，请直接给出结论。";

    /// <summary>轮次闸门收尾裁决结果</summary>
    private enum RoundGateStopDecision { Allowed, Blocked, Exhausted }

    /// <summary>
    /// TASK102/TASK132 轮次闸门 — 用状态机裁决本次收尾：未过终验时累计拦截次数并返回 Blocked；
    /// 达到拦截上限返回 Exhausted（放行并提示），避免模型死不调用闸门时无限燃烧 token。
    /// </summary>
    /// <param name="required">本查询是否启用闸门。</param>
    /// <param name="session">本轮闸门状态机。</param>
    /// <param name="rejections">已拦截次数（拦截时自增）。</param>
    /// <param name="maxRejections">拦截上限（≤0 表示不限制）。</param>
    /// <param name="verdict">状态机裁决明细（拦截原因）。</param>
    /// <returns>收尾裁决。</returns>
    private RoundGateStopDecision EvaluateRoundGateStop(
        bool required, RoundGateSession session, ref int rejections, out int maxRejections, out RoundGateStopVerdict verdict) {
        maxRejections = RoundGatePolicy.ReadMaxStopRejections();
        verdict = session.EvaluateStop(required);
        if (verdict.Allowed)
            return RoundGateStopDecision.Allowed;

        if (!RoundGatePolicy.CanRejectStop(rejections, maxRejections))
            return RoundGateStopDecision.Exhausted;

        rejections++;
        _logger?.LogWarning("[QueryEngine] 轮次闸门拦截收尾（第 {Count}/{Max} 次）：{Reason}",
            rejections, maxRejections, verdict.Reason ?? "-");
        return RoundGateStopDecision.Blocked;
    }

    /// <summary>
    /// 把闸门状态机提示追加到工具结果 — 让 AI 在本轮就看到"推荐 / 备选 / 申诉 / 熔断"。
    /// </summary>
    /// <param name="result">原始工具结果。</param>
    /// <param name="step">本轮闸门状态快照。</param>
    /// <returns>追加提示后的工具结果。</returns>
    private static ToolResult AppendRoundGateAdvisory(ToolResult result, RoundGateStep step) {
        var content = result.Content.ToList();
        content.Add(new ToolContent {
            Type = ToolContentType.Text,
            Text = RoundGatePrompts.BuildStateAdvisory(step),
        });
        return result with { Content = content };
    }
}
