namespace McpToolRegistry;

/// <summary>
/// 工具健康评分中间件 — Order=850 — 执行后根据结果更新评分，连续失败时注入提示词提醒LLM换策略
/// 支持黑名单（用户主动禁用）、降权（额外扣分）、超图评分（关联工具共享评分空间）
/// 设计原则：永远不禁用工具，失败多次只注入提示词，由LLM自行决策是否换工具
/// </summary>
public sealed partial class ToolHealthScoringMiddleware : ServiceEntity, IToolExecutionMiddleware {
    private readonly ToolHealthMonitor _monitor;
    private readonly ToolHypergraphScorer _scorer;
    private readonly ILogger<ToolHealthScoringMiddleware> _logger;
    private volatile string? _lastToolName;

    /// <summary>
    /// 构造函数 — 注入健康监控器、超图评分器和日志记录器
    /// </summary>
    /// <param name="monitor">工具健康监控器，负责记录成功/失败与黑名单管理</param>
    /// <param name="scorer">超图评分器，负责关联工具评分共享与链路推荐</param>
    /// <param name="logger">日志记录器实例</param>
    public ToolHealthScoringMiddleware(
        ToolHealthMonitor monitor,
        ToolHypergraphScorer scorer,
        ILogger<ToolHealthScoringMiddleware> logger) {
        _monitor = monitor;
        _scorer = scorer;
        _logger = logger;
    }

    /// <summary>
    /// 错误处理行为 — Continue 表示评分中间件自身不中断管道
    /// </summary>
    public ErrorBehavior OnError => ErrorBehavior.Continue;

    /// <summary>
    /// 检查黑名单→执行工具→根据结果更新健康评分与超图共享评分→连续失败达阈值时注入提示词建议 LLM 换策略
    /// </summary>
    /// <param name="context">工具执行上下文</param>
    /// <param name="next">下一层中间件委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步操作的任务</returns>
    public async Task InvokeAsync(ToolExecutionContext context, MiddlewareDelegate<ToolExecutionContext> next, CancellationToken ct) {
        if (_monitor.IsBlacklisted(context.ToolName)) {
            RejectBlacklisted(context);
            return;
        }

        var recordBefore = await _monitor.GetRecordAsync(context.ToolName, ct).ConfigureAwait(false);
        var consecutiveFailuresBefore = recordBefore?.ConsecutiveFailures ?? 0;

        await next(context, ct).ConfigureAwait(false);

        if (context.Result is null) return;

        // 策略拒绝 / 待用户确认 / 取消是预期结果，不是工具坏了：一次正常删除确认就会把健康分打到
        // 「连续失败 4 次」，既污染评分又给 AI 注入「建议换工具」的错误提示（TASK231 真机）。
        var isExpectedOutcome = context.Result.IsError && ToolErrorCodes.IsExpectedOutcome(context.Result.ErrorCode);

        await RecordOutcomeAsync(context, isExpectedOutcome, ct).ConfigureAwait(false);
        await UpdateScoresAsync(ct).ConfigureAwait(false);

        if (consecutiveFailuresBefore >= _monitor.Config.WarningThreshold && context.Result.IsError && !isExpectedOutcome) {
            InjectSwitchAdvice(context, recordBefore, consecutiveFailuresBefore);
        }
    }

    private void RejectBlacklisted(ToolExecutionContext context) {
        _logger.LogWarning("工具 {ToolName} 已被用户加入黑名单，拒绝执行", context.ToolName);
        context.Result = new ToolResult {
            Content = [new ToolContent
            {
                Type = ToolContentType.Text,
                Text = $"工具 '{context.ToolName}' 已被用户禁用（黑名单）。" +
                       $"如需重新启用，请在 settings.json 的 toolExecution.blacklistedTools 中移除。"
            }],
            IsError = true
        };
    }

    private async Task RecordOutcomeAsync(ToolExecutionContext context, bool isExpectedOutcome, CancellationToken ct) {
        if (context.Result is null) return;
        if (context.Result.IsError && !isExpectedOutcome) {
            var errorMsg = context.Result.GetFirstText();
            await _monitor.RecordFailureAsync(context.ToolName, errorMsg, ct).ConfigureAwait(false);
        } else if (!context.Result.IsError) {
            await _monitor.RecordSuccessAsync(context.ToolName, ct).ConfigureAwait(false);
        }

        var lastTool = _lastToolName;
        if (lastTool is not null && !string.Equals(lastTool, context.ToolName, StringComparison.OrdinalIgnoreCase)) {
            await _monitor.RecordTransitionAsync(lastTool, context.ToolName, ct).ConfigureAwait(false);
        }
        _lastToolName = context.ToolName;
    }

    private async Task UpdateScoresAsync(CancellationToken ct) {
        var allRecords = await _monitor.GetAllRecordsAsync(ct).ConfigureAwait(false);
        _scorer.UpdateSharedScores(allRecords);
    }

    private void InjectSwitchAdvice(ToolExecutionContext context, ToolHealthRecord? recordBefore, int consecutiveFailuresBefore) {
        var healthCooldownKey = $"health-warn-{context.ToolName}";
        if (!CooldownService.ShouldTrigger(healthCooldownKey)) return;
        CooldownService.RecordTrigger(healthCooldownKey);

        var effectiveScore = _scorer.CalculateFinalScore(context.ToolName, recordBefore?.Score ?? 0);
        _logger.LogWarning("工具 {ToolName} 连续失败{Count}次（评分{EffectiveScore}），注入提示词",
            context.ToolName, consecutiveFailuresBefore, effectiveScore);

        var warning = new JoinCode.Abstractions.LLM.Chat.ApiMessage(
            JoinCode.Abstractions.LLM.Chat.MessageRole.User,
            $"[系统提示] 工具 '{context.ToolName}' 已连续失败 {consecutiveFailuresBefore} 次" +
            $"（评分: {effectiveScore}）。建议尝试替代工具或换一种方式完成任务。");

        if (context.Result is not { } result) return;
        context.Result = result with {
            InjectedMessages = [.. (result.InjectedMessages ?? []), warning]
        };
    }
}