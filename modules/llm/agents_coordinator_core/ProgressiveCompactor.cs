namespace Core.Agents.Coordinator.Liveness;

/// <summary>
/// 压缩级别 — 渐进式 escalation 三级
/// </summary>
public enum CompactionLevel {
    /// <summary>未压缩</summary>
    [EnumValue("none")]
    None,

    /// <summary>轻度压缩 — 仅剪裁过期大工具结果（FoldNormal）</summary>
    [EnumValue("light")]
    Light,

    /// <summary>激进压缩 — 头部消息摘要化，保留最近 N 轮 + 关键决策点（FoldAggressive）</summary>
    [EnumValue("aggressive")]
    Aggressive,

    /// <summary>退出并输出摘要 — 最后手段（ExitWithSummary）</summary>
    [EnumValue("exitWithSummary")]
    ExitWithSummary,
}

/// <summary>
/// 渐进式压缩结果
/// </summary>
public sealed record CompactionResult {
    /// <summary>子代理 ID</summary>
    public required string AgentId { get; init; }

    /// <summary>最终达到的压缩级别</summary>
    public required CompactionLevel Level { get; init; }

    /// <summary>是否成功压缩</summary>
    public required bool Success { get; init; }

    /// <summary>压缩后的摘要（仅 ExitWithSummary 级别有值）</summary>
    public string? Summary { get; init; }

    /// <summary>折叠结果（Light/Aggressive 级别有值）</summary>
    public ContextFoldResult? FoldResult { get; init; }

    /// <summary>升级链执行轨迹（每档 id 与结果）。</summary>
    public IReadOnlyList<string> Trace { get; init; } = [];

    /// <summary>压缩成功（Light 级别）</summary>
    public static CompactionResult LightSucceeded(string agentId, ContextFoldResult result) => new() {
        AgentId = agentId,
        Level = CompactionLevel.Light,
        Success = true,
        FoldResult = result,
    };

    /// <summary>压缩成功（Aggressive 级别）</summary>
    public static CompactionResult AggressiveSucceeded(string agentId, ContextFoldResult result) => new() {
        AgentId = agentId,
        Level = CompactionLevel.Aggressive,
        Success = true,
        FoldResult = result,
    };

    /// <summary>退出并输出摘要</summary>
    public static CompactionResult ExitedWithSummary(string agentId, string summary) => new() {
        AgentId = agentId,
        Level = CompactionLevel.ExitWithSummary,
        Success = true,
        Summary = summary,
    };
}

/// <summary>
/// 渐进式压缩编排器 — L4 恢复层（ADR 0106）
/// <para>
/// 三级 escalation：
/// 1. Light（FoldNormal）— 仅剪裁过期大工具结果，信息损失小
/// 2. Aggressive（FoldAggressive）— 头部消息摘要化，保留最近 N 轮 + 关键决策点
/// 3. ExitWithSummary — 退出并输出任务摘要
/// 复用 IChatContextManager.FoldIfNeededAsync(decision, agentId) — 已支持 agentId 参数
/// </para>
/// </summary>
public sealed class ProgressiveCompactor {
    private readonly IChatContextManager _contextManager;
    private readonly ILogger? _logger;
    private readonly SubAgentRecoveryData _data;

    /// <summary>
    /// 构造渐进式压缩编排器
    /// </summary>
    public ProgressiveCompactor(IChatContextManager contextManager, ILogger? logger = null)
        : this(contextManager, logger, SubAgentRecoveryData.Default) { }

    internal ProgressiveCompactor(IChatContextManager contextManager, ILogger? logger, SubAgentRecoveryData data) {
        _contextManager = contextManager ?? throw new ArgumentNullException(nameof(contextManager));
        _logger = logger;
        _data = data ?? throw new ArgumentNullException(nameof(data));
    }

    /// <summary>
    /// 渐进式压缩：按 <c>subagent_recovery.yml</c> 声明的升级链逐档尝试，首个成功即短路。
    /// </summary>
    /// <param name="agentId">卡死的子代理 ID</param>
    /// <param name="ct">取消令牌</param>
    public async Task<CompactionResult> CompactProgressiveAsync(string agentId, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(agentId);
        _logger?.LogDebug("[ProgressiveCompactor] 开始渐进式压缩 Agent {AgentId}，链: {Chain}",
            agentId, string.Join(" > ", _data.CompactionChain.Select(s => s.Id)));

        var trace = new List<string>(_data.CompactionChain.Count);
        foreach (var step in _data.CompactionChain) {
            if (step.Kind == SubAgentRecoveryStepKind.Fold) {
                var decision = step.Decision
                    ?? throw new InvalidOperationException($"[RECOVERY-CHAIN] 档位 '{step.Id}' 缺少折叠决策");
                var foldResult = await TryCompactAsync(agentId, decision, ct).ConfigureAwait(false);
                if (foldResult.Folded) {
                    trace.Add($"{step.Id}:folded");
                    _logger?.LogInformation("[ProgressiveCompactor] Agent {AgentId} {Step} 压缩成功", agentId, step.Id);
                    var result = step.ResultLevel == CompactionLevel.Aggressive
                        ? CompactionResult.AggressiveSucceeded(agentId, foldResult)
                        : CompactionResult.LightSucceeded(agentId, foldResult);
                    return result with { Trace = trace };
                }
                trace.Add($"{step.Id}:not-folded");
                _logger?.LogWarning("[ProgressiveCompactor] Agent {AgentId} {Step} 压缩未执行，继续升级", agentId, step.Id);
                continue;
            }

            var summary = await GenerateSummaryAsync(agentId, ct).ConfigureAwait(false);
            trace.Add($"{step.Id}:summary");
            _logger?.LogWarning("[ProgressiveCompactor] Agent {AgentId} ExitWithSummary，摘要长度: {Length}", agentId, summary.Length);
            return CompactionResult.ExitedWithSummary(agentId, summary) with { Trace = trace };
        }

        throw new InvalidOperationException("[RECOVERY-CHAIN] 配置链走完仍未产出终局，拒绝静默返回");
    }

    /// <summary>
    /// 尝试指定级别的压缩
    /// </summary>
    private async Task<ContextFoldResult> TryCompactAsync(string agentId, ContextFoldDecision decision, CancellationToken ct) {
        return await _contextManager.FoldIfNeededAsync(decision, agentId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 生成任务摘要 — ExitWithSummary 级别使用
    /// </summary>
    private async Task<string> GenerateSummaryAsync(string agentId, CancellationToken ct) {
        var messages = await _contextManager.GetMessageListAsync(ct).ConfigureAwait(false);
        var recentMessages = messages.TakeLast(_data.SummaryRecentMessages).ToList();
        var summary = string.Join("\n", recentMessages.Select(m => $"[{m.Role}] {m.Content}"));
        _logger?.LogDebug("[ProgressiveCompactor] Agent {AgentId} 生成摘要，取最近 {Count} 条消息，摘要长度: {Length}",
            agentId, recentMessages.Count, summary.Length);
        return $"[任务摘要 - Agent {agentId}]\n{summary}";
    }
}