namespace JoinCode.Abstractions.LLM.Execution;

/// <summary>
/// 重试通知载荷（TASK070 E2/DSG046 — QueryEngine 指数退避静默重试的感知上屏回调数据）。
/// </summary>
/// <param name="Reason">触发重试的异常摘要（ex.Message）。</param>
/// <param name="Attempt">即将进行的重试序号（1 基）。</param>
/// <param name="MaxRetries">最大重试次数（QueryEngineConfig.Retry.MaxRetries）。</param>
/// <param name="DelayMs">本次退避等待毫秒数（指数退避计算结果）。</param>
public sealed record QueryRetryNotification(string Reason, int Attempt, int MaxRetries, int DelayMs);

public sealed class QueryOptions {
    /// <summary>获取允许的工具列表。</summary>
    public IReadOnlyList<string> AllowedTools { get; init; } = [];
    /// <summary>获取拒绝的工具列表。</summary>
    public IReadOnlyList<string> DeniedTools { get; init; } = [];
    /// <summary>获取内容替换状态。</summary>
    public ContentReplacementState? ContentReplacementState { get; init; }
    /// <summary>获取会话标识。</summary>
    public SessionId? SessionId { get; init; }
    /// <summary>获取不持久化的工具集合。</summary>
    public HashSet<string> NeverPersistTools { get; init; } = [];
    /// <summary>获取写入转录回调。</summary>
    public Action<IReadOnlyList<ContentReplacementRecord>>? WriteToTranscript { get; init; }
    /// <summary>获取重试感知回调（TASK070 E2/DSG046 — QueryEngine 指数退避重试前触发；
    /// 主代理路径由 AgentBase.RetryNotifier 透传，SessionController 绑定 consumer.OnRetry 上屏。null = 静默重试旧行为）。</summary>
    public Action<QueryRetryNotification>? OnRetry { get; init; }

    /// <summary>本次查询 Token 预算（TASK071 query2-④ — 对齐 TS taskBudget：AgentBase 从 SubAgentOptions.TokenBudget
    /// 透传；QueryEngine 查询开始时 AllocateBudgetAsync 注入 — 驱动 HistorySnip 历史裁剪（旧零调用死代码）。
    /// null/≤0 = 不设预算（GetRemaining 恒 MaxValue，不裁剪）。</summary>
    public int? TokenBudget { get; init; }
    /// <summary>获取缓存安全参数。</summary>
    public CacheSafeParams? CacheSafeParams { get; init; }
    /// <summary>循环检测策略 — AgentBase 从运行时端口透传；null = 不启用循环检测。</summary>
    public ILoopDetectionStrategy? LoopDetectionStrategy { get; init; }
    /// <summary>获取进度跟踪器。</summary>
    public IProgressTracker? ProgressTracker { get; init; }
    /// <summary>获取推理努力级别。</summary>
    public EffortLevel? EffortLevel { get; init; }
    /// <summary>获取模型标识。</summary>
    public string? ModelId { get; init; }

    /// <summary>
    /// 是否启用轮次闸门 — 主代理收尾前必须调用 round_gate 选择下一步，未选择 5（结束）则运行时拦截并继续。
    /// 由 AgentBase 按 JCC_ROUND_GATE 与角色解析；子代理恒为 false。
    /// </summary>
    public bool RequireRoundGate { get; init; }

    /// <summary>
    /// 跳过 D-ToT 确定性前置检查 — 斜杠命令的一次性内部提示词不是用户任务输入，
    /// 不应被意图追问门截断，也不能写入会话的 D-ToT 快照污染后续对话。
    /// </summary>
    public bool SkipDToTPreCheck { get; init; }

    /// <summary>
    /// 执行设置覆盖 — TASK103：ChatService 路由到 QueryEngine 时透传原 ChatOptionsFactory 的产物
    /// （温度/反思开关/延迟工具等），避免灰度后端丢失聊天侧执行设置。null = 使用 QueryEngineConfig。
    /// </summary>
    public ChatOptions? ExecutionOverrides { get; init; }

    /// <summary>
    /// 迭代开始回调 — 每次 LLM 请求前触发，参数为实时对话历史。
    /// TASK103：ChatService 查询后端在此把轮内 steer 注入写入历史（对齐 chat 循环步首 drain）。
    /// </summary>
    public Func<MessageList, CancellationToken, Task>? OnIterationStart { get; init; }

    /// <summary>
    /// 是否存在待注入的轮内输入 — 收尾前检查；true 时不结束查询，继续下一轮让注入进入上下文。
    /// </summary>
    public Func<bool>? HasPendingIterationInput { get; init; }

    private HashSet<string> _deniedSet = [];
    private HashSet<string> _allowedSet = [];

    /// <summary>判断指定工具是否被允许。</summary>
    public bool IsToolAllowed(string toolName) {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);

        if (DeniedTools.Count > 0) {
            if (_deniedSet.Count == 0)
                _deniedSet = new HashSet<string>(DeniedTools);
            if (_deniedSet.Contains(toolName))
                return false;
        }

        if (AllowedTools.Count > 0) {
            if (_allowedSet.Count == 0)
                _allowedSet = new HashSet<string>(AllowedTools);
            return _allowedSet.Contains(toolName);
        }

        return true;
    }
}