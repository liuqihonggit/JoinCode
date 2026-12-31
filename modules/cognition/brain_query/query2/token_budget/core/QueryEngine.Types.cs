namespace Core.Query;

/// <summary>
/// QueryEngine.Create 方法的参数封装
/// </summary>
/// <param name="Kernel">LLM 客户端</param>
/// <param name="ToolRegistry">工具注册表</param>
/// <param name="Config">查询引擎配置（可选）</param>
/// <param name="Logger">日志记录器（可选）</param>
public sealed record QueryEngineOptions(
    IChatClient Kernel,
    IToolRegistry ToolRegistry,
    QueryEngineConfig? Config = null,
    ILogger<QueryEngine>? Logger = null);
/// <summary>
/// 已调度的工具调用 — 携带原始下标（取消时从该下标起补写 aborted）。
/// </summary>
internal sealed record ScheduledToolCall(ToolCallRequest Call, int OriginalIndex);
/// <summary>
/// 工具调用请求
/// </summary>
internal sealed class ToolCallRequest {
    /// <summary>获取或设置工具名称</summary>
    public ToolName ToolName { get; set; } = ToolName.Empty;
    /// <summary>获取或设置工具调用 ID</summary>
    public ToolCallId? ToolCallId { get; set; }
    /// <summary>获取或设置原始参数字符串</summary>
    public string? RawArguments { get; set; }
    /// <summary>获取或设置解析后的参数字典</summary>
    public Dictionary<string, JsonElement> Arguments { get; set; } = new();
}
/// <summary>
/// 迭代执行结果
/// </summary>
internal sealed class QueryIterationResult {
    /// <summary>获取迭代输出内容</summary>
    public string? Content { get; init; }
    /// <summary>获取首个工具调用（存在时）</summary>
    public ToolCallRequest? ToolCall => ToolCalls.Count > 0 ? ToolCalls[0] : null;
    /// <summary>获取本轮所有工具调用列表</summary>
    public List<ToolCallRequest> ToolCalls { get; init; } = new();
    /// <summary>获取输入 Token 数</summary>
    public int InputTokens { get; init; }
    /// <summary>获取输出 Token 数</summary>
    public int OutputTokens { get; init; }
    /// <summary>获取本轮完整 TokenUsage（含缓存命中/创建/推理 token — P7 透传至 Done 事件）</summary>
    public JoinCode.Abstractions.LLM.Chat.TokenUsage? Usage { get; init; }
    /// <summary>获取本轮 LLM finish_reason（stop/length/content_filter/tool_calls），null=未知</summary>
    public string? FinishReason { get; init; }
    /// <summary>获取本轮实际使用的模型标识（从流式 chunk ModelId 提取；null = 未提供）</summary>
    public string? ModelId { get; init; }
    /// <summary>是否需要立即再执行一轮 — 异常输出已注入纠正提示，不进入收尾判定。</summary>
    public bool RequestsAnotherTurn { get; init; }
}
/// <summary>
/// Token 成本追踪接口 — 仅用于 Query 层内部的简单 Token 计数
/// 注意: 与 JoinCode.Abstractions.Interfaces.ICostTracker（完整成本追踪）不同
/// </summary>
public interface ITokenCostTracker {
    /// <summary>
    /// 追踪一次 Token 使用
    /// </summary>
    /// <param name="inputTokens">输入 Token 数</param>
    /// <param name="outputTokens">输出 Token 数</param>
    void TrackUsage(int inputTokens, int outputTokens);

    /// <summary>
    /// 获取总成本（美元）
    /// </summary>
    /// <returns>总成本</returns>
    decimal GetTotalCost();

    /// <summary>
    /// 获取累计使用情况
    /// </summary>
    /// <returns>累计使用快照(输入 Token 数、输出 Token 数、成本)</returns>
    TokenCostUsage GetUsage();
}
/// <summary>
/// 空 Token 成本追踪器
/// </summary>
public partial class NullTokenCostTracker : ITokenCostTracker {
    /// <summary>
    /// 空实现 — 不追踪任何使用
    /// </summary>
    /// <param name="inputTokens">输入 Token 数</param>
    /// <param name="outputTokens">输出 Token 数</param>
    public void TrackUsage(int inputTokens, int outputTokens) { }

    /// <summary>
    /// 返回零成本
    /// </summary>
    /// <returns>零</returns>
    public decimal GetTotalCost() => 0m;

    /// <summary>
    /// 返回零使用
    /// </summary>
    /// <returns>零使用快照</returns>
    public TokenCostUsage GetUsage() => new(0, 0, 0m);
}
/// <summary>
/// Token 成本追踪器实现
/// </summary>
public partial class TokenCostTracker : ITokenCostTracker {
    private readonly CostTrackingConfig _config;
    private int _totalInputTokens;
    private int _totalOutputTokens;

    /// <summary>
    /// 构造函数 — 注入成本追踪配置
    /// </summary>
    /// <param name="config">成本追踪配置</param>
    public TokenCostTracker(CostTrackingConfig config) {
        _config = config;
    }

    /// <summary>
    /// 追踪一次 Token 使用 — 累加到总计数
    /// </summary>
    /// <param name="inputTokens">输入 Token 数</param>
    /// <param name="outputTokens">输出 Token 数</param>
    public void TrackUsage(int inputTokens, int outputTokens) {
        if (!_config.Enabled) return;

        Interlocked.Add(ref _totalInputTokens, inputTokens);
        Interlocked.Add(ref _totalOutputTokens, outputTokens);
    }

    /// <summary>
    /// 获取总成本（美元）— 按输入/输出单价计算
    /// </summary>
    /// <returns>总成本</returns>
    public decimal GetTotalCost() {
        if (!_config.Enabled) return 0m;

        var inputCost = (_totalInputTokens / 1000m) * _config.InputTokenCostPer1K;
        var outputCost = (_totalOutputTokens / 1000m) * _config.OutputTokenCostPer1K;
        return inputCost + outputCost;
    }

    /// <summary>
    /// 获取累计使用情况
    /// </summary>
    /// <returns>累计使用快照(输入 Token 数、输出 Token 数、成本)</returns>
    public TokenCostUsage GetUsage() {
        var cost = GetTotalCost();
        return new TokenCostUsage(_totalInputTokens, _totalOutputTokens, cost);
    }
}
/// <summary>
/// Token 累计使用快照 — 输入 Token 数、输出 Token 数、累计成本
/// </summary>
/// <param name="InputTokens">累计输入 Token 数</param>
/// <param name="OutputTokens">累计输出 Token 数</param>
/// <param name="Cost">累计成本(美元)</param>
public sealed record TokenCostUsage(int InputTokens, int OutputTokens, decimal Cost);
