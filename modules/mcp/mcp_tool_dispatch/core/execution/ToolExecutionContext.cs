
namespace McpToolRegistry;

/// <summary>
/// 工具执行中间件共享上下文 — 在管道各阶段间传递状态
/// </summary>
public sealed class ToolExecutionContext {
    /// <summary>工具名称</summary>
    public required string ToolName { get; init; }

    /// <summary>工具参数 — 可被中间件修改（如参数修复）</summary>
    public required Dictionary<string, JsonElement> Arguments { get; set; }

    /// <summary>工具处理器 — 由获取阶段设置</summary>
    public IToolHandler? Handler { get; set; }

    /// <summary>进度回调</summary>
    public ToolProgressCallback? OnProgress { get; init; }

    /// <summary>当前 Agent 权限模式</summary>
    public PermissionMode AgentMode { get; init; } = PermissionMode.Auto;

    /// <summary>当前子代理允许的工具白名单 — 来自 <c>SubAgentContext.AllowedTools</c>；空集合表示无白名单限制</summary>
    public IReadOnlySet<string> AllowedTools { get; init; } = FrozenSet<string>.Empty;

    /// <summary>当前子代理拒绝的工具集合 — 来自 <c>SubAgentContext.DeniedTools</c>；空集合表示无代理级拒绝</summary>
    public IReadOnlySet<string> DeniedTools { get; init; } = FrozenSet<string>.Empty;

    /// <summary>执行结果 — 由终端执行器或短路中间件设置</summary>
    public ToolResult? Result { get; set; }

    /// <summary>是否已短路 — 中间件设置 Result 后应标记为 true</summary>
    public bool IsShortCircuited => Result is not null;

    /// <summary>权限决策结果 — 权限中间件设置,替代异常传播。默认 Allowed</summary>
    public PermissionDecision PermissionDecision { get; set; } = PermissionDecision.Allowed;

    /// <summary>权限拒绝原因 — PermissionDecision 为 Denied 时填充</summary>
    public string? PermissionDenyReason { get; set; }

    /// <summary>
    /// 单次执行票据 — 用户刚对“本次调用”确认允许，仅本次管道重跑跳过权限检查（TASK161）。
    /// 由 <c>PermissionAwareToolExecutor</c> 在确认后的 retry 上下文置位，不持久化、不跨调用复用。
    /// </summary>
    public bool IsPermissionApprovedOnce { get; init; }

    /// <summary>权限确认提示 — PermissionDecision 为 PendingConfirmation 时填充</summary>
    public string? PermissionConfirmationPrompt { get; set; }

    /// <summary>权限确认规则内容 — WebFetch 等 domain:hostname 格式,用于域名级白名单持久化</summary>
    public string? PermissionRuleContent { get; set; }

    /// <summary>遥测 Span</summary>
    public ITelemetrySpan? Span { get; set; }

    /// <summary>工具执行实体 — 长时间运行工具的 Entity 实例，与 LoggingScopeMiddleware (w3) 配合</summary>
    public ToolExecutionEntity? ExecutionEntity { get; set; }

    /// <summary>
    /// 拒绝执行 — 设置权限决策为 Denied,填充错误结果并短路管道(不调 next)
    /// </summary>
    /// <param name="reason">拒绝原因</param>
    /// <param name="errorType">错误类型枚举，默认 PermissionDenied</param>
    /// <param name="errorCode">精确错误码（可选）</param>
    public void Deny(string reason, ToolErrorType errorType = ToolErrorType.PermissionDenied, ToolErrorCode? errorCode = null) {
        PermissionDecision = PermissionDecision.Denied;
        PermissionDenyReason = reason;
        // 拒绝必须带结构化错误码：消费方（崩溃快照过滤、CLI permission_denials、GUI 拒绝卡片）只认码，
        // 无码的拒绝会被当成「缺陷」记快照并打断健康评分（TASK231 真机：删除拦截打出一条 [CrashStore]）。
        var code = errorCode ?? (errorType == ToolErrorType.PermissionDenied ? ToolErrorCode.PermissionDeniedByPolicy : null);
        Result = ToolErrorJsonBuilder.ToToolResult(errorType, reason, ToolName, code);
        Result.PermissionDecision = PermissionDecision.Denied;
    }

    /// <summary>
    /// 要求确认 — 设置权限决策为 PendingConfirmation,填充提示信息并短路管道(不调 next)
    /// Result 带 PendingConfirmation 标记,由 PermissionAwareToolExecutor 返回给上层触发确认流程
    /// </summary>
    public void RequireConfirmation(string prompt, string? ruleContent = null) {
        PermissionDecision = PermissionDecision.PendingConfirmation;
        PermissionConfirmationPrompt = prompt;
        PermissionRuleContent = ruleContent;
        Result = ToolErrorJsonBuilder.ToToolResult(ToolErrorType.PermissionRequired, $"工具 '{ToolName}' 需要确认: {prompt}", ToolName, ToolErrorCode.PermissionRequiredPendingConfirmation);
        Result.PermissionDecision = PermissionDecision.PendingConfirmation;
        Result.ConfirmationPrompt = prompt;
        Result.PermissionRuleContent = ruleContent;
    }
}