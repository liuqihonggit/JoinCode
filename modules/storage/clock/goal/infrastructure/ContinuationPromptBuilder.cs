
namespace Core.Goal;

/// <summary>
/// 续行提示词构建器 — 目标引擎的续行/预算超限提示词
/// </summary>
public static class ContinuationPromptBuilder {
    /// <summary>
    /// 构建续行提示词 — 引导 LLM 在预算内继续推进目标，并执行完成审计
    /// </summary>
    /// <param name="objective">目标描述</param>
    /// <param name="constraints">约束条件列表</param>
    /// <param name="tokensUsed">已用 Token 数</param>
    /// <param name="tokenBudget">Token 预算上限，可为空</param>
    /// <param name="evaluatorReason">评估器反馈原因</param>
    /// <returns>续行提示词文本</returns>
    public static string BuildContinuationPrompt(
        string objective,
        IReadOnlyList<string> constraints,
        int tokensUsed,
        int? tokenBudget,
        string evaluatorReason) {
        var constraintsText = BuildConstraintsText(constraints);
        var budgetLines = BuildBudgetLines(tokensUsed, tokenBudget);

        return PromptResourceLoader.Default.Render("continuation", new Dictionary<string, string> {
            ["objective"] = objective,
            ["constraints"] = constraintsText,
            ["budget_lines"] = budgetLines,
            ["evaluator_reason"] = evaluatorReason,
        });
    }

    /// <summary>
    /// 构建每轮 Goal 执行提示词 — 每轮重新注入目标、验证方式、约束、进度与上次评估反馈，防止偏移。
    /// </summary>
    /// <param name="goalId">目标标识</param>
    /// <param name="objective">目标描述</param>
    /// <param name="verification">验证方式/验收标准，可为空</param>
    /// <param name="constraints">约束条件列表</param>
    /// <param name="roundNumber">当前轮次（从 1 开始）</param>
    /// <param name="tokensUsed">已用 Token 数</param>
    /// <param name="tokenBudget">Token 预算上限，可为空</param>
    /// <param name="lastEvaluation">最近一次评估结果，可为空</param>
    /// <param name="stagnationAlert">停滞告警文本，可为空</param>
    /// <returns>本轮完整执行提示词</returns>
    public static string BuildRoundPrompt(
        GoalId goalId,
        string objective,
        string verification,
        IReadOnlyList<string> constraints,
        int roundNumber,
        int tokensUsed,
        int? tokenBudget,
        GoalEvaluationResult? lastEvaluation,
        string? stagnationAlert) {
        ArgumentException.ThrowIfNullOrWhiteSpace(goalId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(objective);
        ArgumentNullException.ThrowIfNull(constraints);

        return PromptResourceLoader.Default.RenderBlock("continuation", "round_prompt", new Dictionary<string, string> {
            ["goal_id"] = goalId.Value,
            ["objective"] = objective,
            ["verification"] = string.IsNullOrWhiteSpace(verification)
                ? "未单独指定；以 Objective 的交付结果和可复现验证证据为准"
                : verification,
            ["constraints"] = BuildConstraintsText(constraints),
            ["budget_lines"] = BuildBudgetLines(tokensUsed, tokenBudget),
            ["round_number"] = roundNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["evaluator_reason"] = lastEvaluation?.Reason ?? "无（首轮开始）",
            ["stagnation_alert"] = stagnationAlert?.Trim() ?? string.Empty,
        });
    }

    /// <summary>
    /// 构建蜂群 DAG 子目标节点每轮执行提示词 — 注入总目标、节点目标、上游结果与评估反馈。
    /// </summary>
    /// <param name="goalId">蜂群目标标识</param>
    /// <param name="rootObjective">总目标描述</param>
    /// <param name="nodeId">节点标识</param>
    /// <param name="nodeTitle">节点标题</param>
    /// <param name="objective">子目标描述</param>
    /// <param name="verification">子目标验证方式</param>
    /// <param name="constraints">约束条件列表</param>
    /// <param name="upstreamResults">上游节点结果摘要</param>
    /// <param name="roundNumber">节点当前轮次（从 1 开始）</param>
    /// <param name="tokensUsed">已用 Token 数</param>
    /// <param name="tokenBudget">Token 预算上限，可为空</param>
    /// <param name="lastEvaluation">节点最近一次评估结果，可为空</param>
    /// <returns>节点本轮完整执行提示词</returns>
    public static string BuildSwarmNodePrompt(
        GoalId goalId,
        string rootObjective,
        NodeId nodeId,
        string nodeTitle,
        string objective,
        string verification,
        IReadOnlyList<string> constraints,
        string upstreamResults,
        int roundNumber,
        int tokensUsed,
        int? tokenBudget,
        GoalEvaluationResult? lastEvaluation) {
        ArgumentException.ThrowIfNullOrWhiteSpace(goalId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(rootObjective);
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(objective);
        ArgumentNullException.ThrowIfNull(constraints);

        return PromptResourceLoader.Default.RenderBlock("continuation", "swarm_node_prompt", new Dictionary<string, string> {
            ["goal_id"] = goalId.Value,
            ["root_objective"] = rootObjective,
            ["node_id"] = nodeId.Value,
            ["node_title"] = string.IsNullOrWhiteSpace(nodeTitle) ? nodeId.Value : nodeTitle,
            ["objective"] = objective,
            ["verification"] = string.IsNullOrWhiteSpace(verification)
                ? "未单独指定；以 Node Objective 的交付结果和可复现验证证据为准"
                : verification,
            ["constraints"] = BuildConstraintsText(constraints),
            ["upstream_results"] = string.IsNullOrWhiteSpace(upstreamResults) ? "无（无上游依赖）" : upstreamResults,
            ["budget_lines"] = BuildBudgetLines(tokensUsed, tokenBudget),
            ["round_number"] = roundNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["evaluator_reason"] = lastEvaluation?.Reason ?? "无（首轮开始）",
        });
    }

    /// <summary>
    /// 构造约束文本 — 纯函数,无副作用,确定性输出。
    /// </summary>
    /// <param name="constraints">约束条件列表</param>
    /// <returns>格式化后的约束文本</returns>
    /// <exception cref="ArgumentNullException">constraints 为 null</exception>
    internal static string BuildConstraintsText(IReadOnlyList<string> constraints) {
        ArgumentNullException.ThrowIfNull(constraints);
        return constraints.Count > 0
            ? string.Join("\n", constraints.Select(c => $"- {c}"))
            : "无";
    }

    /// <summary>
    /// 构造预算行文本 — 纯函数,无副作用,确定性输出。
    /// </summary>
    /// <param name="tokensUsed">已用 Token 数</param>
    /// <param name="tokenBudget">Token 预算上限,可为空</param>
    /// <returns>格式化后的预算行文本</returns>
    internal static string BuildBudgetLines(int tokensUsed, int? tokenBudget) =>
        tokenBudget.HasValue
            ? $"- Token budget: {tokenBudget.Value}\n- Budget utilization: {tokensUsed} / {tokenBudget.Value}\n- Tokens remaining: {Math.Max(0, tokenBudget.Value - tokensUsed)}"
            : $"- Tokens used: {tokensUsed}";

    /// <summary>
    /// 构建预算超限提示词 — 通知 LLM 已达预算上限，要求总结进展并给出下一步
    /// </summary>
    /// <param name="objective">目标描述</param>
    /// <param name="tokensUsed">已用 Token 数</param>
    /// <param name="tokenBudget">Token 预算上限</param>
    /// <param name="elapsedSeconds">已耗时秒数</param>
    /// <returns>预算超限提示词文本</returns>
    public static string BuildBudgetLimitPrompt(
        string objective,
        int tokensUsed,
        int tokenBudget,
        int elapsedSeconds) {
        return PromptResourceLoader.Default.RenderBlock("continuation", "budget_limit", new Dictionary<string, string> {
            ["objective"] = objective,
            ["tokens_used"] = tokensUsed.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["token_budget"] = tokenBudget.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["elapsed_seconds"] = elapsedSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
    }

    /// <summary>
    /// 构建停滞告警提示词 — 提示 LLM 上一轮可能空闲或低产，要求重新评估
    /// </summary>
    /// <param name="objective">目标描述</param>
    /// <param name="elapsedSeconds">已耗时秒数</param>
    /// <param name="turnsCompleted">已完成轮数</param>
    /// <returns>停滞告警提示词文本</returns>
    public static string BuildStagnationAlertPrompt(
        string objective,
        int elapsedSeconds,
        int turnsCompleted) {
        var formattedDuration = FormatDuration(elapsedSeconds);
        var avgSecondsPerTurn = turnsCompleted > 0 ? (double)elapsedSeconds / turnsCompleted : elapsedSeconds;

        return PromptResourceLoader.Default.RenderBlock("continuation", "stagnation_alert", new Dictionary<string, string> {
            ["objective"] = objective,
            ["formatted_duration"] = formattedDuration,
            ["turns_completed"] = turnsCompleted.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["avg_seconds_per_turn"] = avgSecondsPerTurn.ToString("F0", System.Globalization.CultureInfo.InvariantCulture),
        });
    }

    private static string FormatDuration(int seconds) {
        if (seconds < 60) return $"{seconds}s";
        if (seconds < 3600) return $"{seconds / 60}m{seconds % 60}s";
        return $"{seconds / 3600}h{(seconds % 3600) / 60}m";
    }

    /// <summary>
    /// 停止再三确认提示词级别 — 60 秒无输出后逐级注入给 AI，三级确认后才允许停止 goal。
    /// </summary>
    public enum StopConfirmationLevel {
        /// <summary>未触发</summary>
        None = 0,
        /// <summary>第 1 级：任务遗漏审核</summary>
        AuditMissingTasks = 1,
        /// <summary>第 2 级：子代理工作核查</summary>
        ReviewSubAgentWork = 2,
        /// <summary>第 3 级：最终确认+补测试</summary>
        FinalConfirmAndTests = 3,
        /// <summary>三级确认完成，允许停止</summary>
        Confirmed = 4,
    }

    /// <summary>
    /// 构建停止再三确认提示词 — 60 秒无输出后逐级注入给 AI。
    /// level=1: 派子代理审核任务遗漏；level=2: 核查子代理工作；level=3: 最终确认+补测试。
    /// </summary>
    /// <param name="level">确认级别 1/2/3</param>
    /// <returns>提示词文本，级别无效返回空串</returns>
    public static string BuildStopConfirmationPrompt(StopConfirmationLevel level) => level switch {
        StopConfirmationLevel.AuditMissingTasks =>
            PromptResourceLoader.Default.GetBlock("continuation", "stop_audit_missing"),
        StopConfirmationLevel.ReviewSubAgentWork =>
            PromptResourceLoader.Default.GetBlock("continuation", "stop_review_subagent"),
        StopConfirmationLevel.FinalConfirmAndTests =>
            PromptResourceLoader.Default.GetBlock("continuation", "stop_final_confirm"),
        _ => string.Empty,
    };
}