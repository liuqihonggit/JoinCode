
namespace JoinCode.Reasoning.Agents;

/// <summary>
/// 推理智能体基类 — 继承 AgentBase，自动获得 Entity 身份 + IChatContextManager 压缩管线
/// 额外提供 LLM 调用 + 消息通信能力
/// 子类: ProsecutorAgent, JudgeAgent, DefenderAgent
/// </summary>
public abstract class ReasoningAgent : AgentBase {
    /// <summary>
    /// 日志记录器
    /// </summary>
    protected new readonly ILogger _logger;

    /// <summary>
    /// 聊天客户端，用于 LLM 调用；为 null 时表示不使用 LLM
    /// </summary>
    protected readonly IChatClient? _chatClient;

    /// <summary>
    /// 消息邮箱，用于 Agent 间通信；为 null 时表示不进行消息通信
    /// </summary>
    protected readonly IMailbox? _messageBroker;

    /// <summary>
    /// 人格提示词 — 定义 Agent 的行为准则和推理策略
    /// </summary>
    public abstract string SystemPrompt { get; }

    /// <summary>
    /// 执行推理 — 接收完整上下文，返回动作
    /// </summary>
    public abstract Task<AgentAction> ReasonAsync(ReasoningContext context, CancellationToken ct);

    /// <summary>
    /// 初始化 ReasoningAgent 实例
    /// </summary>
    /// <param name="queryEngine">查询引擎，用于知识检索</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="role">Agent 角色</param>
    /// <param name="name">Agent 名称</param>
    /// <param name="chatClient">聊天客户端，可选；为 null 时不使用 LLM</param>
    /// <param name="messageBroker">消息邮箱，可选；为 null 时不进行 Agent 间通信</param>
    protected ReasoningAgent(
        IQueryEngine queryEngine,
        ILogger logger,
        AgentRole role,
        string name,
        IChatClient? chatClient = null,
        IMailbox? messageBroker = null)
        : base(new AgentCreateContext { Task = string.Empty, Name = name, Role = role }, options: null, queryEngine: queryEngine, logger: logger) {
        _logger = logger;
        _chatClient = chatClient;
        _messageBroker = messageBroker;
    }

    /// <summary>
    /// 调用LLM获取结构化响应
    /// </summary>
    protected async Task<ReasoningCallResult> CallLlmAsync(string userPrompt, float temperature = 0.3f, int maxTokens = 2000, CancellationToken ct = default) {
        if (_chatClient is null) return new ReasoningCallResult(null, null, 0);

        var estimatedPromptTokens = PromptBudgetEstimator.Estimate(SystemPrompt, userPrompt);

        var chatService = _chatClient.GetChatCompletionService();
        var chatHistory = new MessageList
        {
            new ApiMessage(MessageRole.System, SystemPrompt),
            new ApiMessage(MessageRole.User, userPrompt),
        };

        var options = new ChatOptions { Temperature = temperature, MaxTokens = maxTokens };

        try {
            var results = await chatService.GetApiMessageContentsAsync(chatHistory, options, _chatClient, ct).ConfigureAwait(false);
            var result = results.FirstOrDefault();
            return new ReasoningCallResult(result?.Content, result?.TokenUsage, estimatedPromptTokens);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[{AgentName}] LLM调用失败", Descriptor.Name);
            return new ReasoningCallResult(null, null, estimatedPromptTokens);
        }
    }

    /// <summary>
    /// 向指定Agent发送消息
    /// </summary>
    protected async Task SendMessageAsync(AgentId toAgentId, string messageType, string content, CancellationToken ct = default) {
        if (_messageBroker is null) return;

        var message = new CoordinatorMessage {
            FromAgentId = AgentId.From(Descriptor.Role.ToValue()),
            ToAgentId = toAgentId,
            MessageType = messageType,
            Content = content,
        };

        await _messageBroker.SendAsync(toAgentId, message, ct).ConfigureAwait(false);
        _logger?.LogDebug("[{AgentName}] 发送消息 → {ToAgent}: {Type}", Descriptor.Name, toAgentId, messageType);
    }

    /// <summary>
    /// 广播消息给所有已注册Agent
    /// </summary>
    protected async Task BroadcastAsync(string messageType, string content, CancellationToken ct = default) {
        if (_messageBroker is null) return;

        var message = new CoordinatorMessage {
            FromAgentId = AgentId.From(Descriptor.Role.ToValue()),
            ToAgentId = AgentId.From("broadcast"),
            MessageType = messageType,
            Content = content,
        };

        await _messageBroker.BroadcastAsync(message, ct).ConfigureAwait(false);
        _logger?.LogDebug("[{AgentName}] 广播消息: {Type}", Descriptor.Name, messageType);
    }

    /// <summary>
    /// 从 LLM 输出中提取 JSON 对象
    /// </summary>
    protected static string? ExtractJsonObject(string content, ILogger? logger = null) {
        var json = LlmJsonHelper.ExtractJsonBlock(content);
        if (json is not null) {
            var repairResult = LlmJsonHelper.RepairJson(json, logger);
            return repairResult.Success ? repairResult.RepairedJson : json;
        }

        var inlineJson = LlmJsonHelper.ExtractInlineJson(content);
        if (inlineJson is null)
            return null;

        var inlineRepair = LlmJsonHelper.RepairJson(inlineJson, logger);
        return inlineRepair.Success ? inlineRepair.RepairedJson : inlineJson;
    }

    /// <summary>
    /// 如果 ContextManager 可用且 prompt 超预算，则压缩
    /// </summary>
    protected async Task<string> CompressPromptIfNeededAsync(ReasoningContext context, AgentRole role, string userPrompt, CancellationToken ct) {
        if (ContextManager is null) return userPrompt;

        var estimatedTokens = PromptBudgetEstimator.Estimate(userPrompt);
        if (estimatedTokens <= context.Options.MaxPromptTokens) return userPrompt;

        var decision = ContextManager.DecideAfterUsage(new TokenUsage(estimatedTokens, 0));
        if (decision is ContextFoldDecision.None) return userPrompt;

        await ContextManager.FoldIfNeededAsync(decision, cancellationToken: ct).ConfigureAwait(false);
        var messages = await ContextManager.GetMessageListAsync(ct).ConfigureAwait(false);
        var lastUser = messages.LastOrDefault(m => m.Role == MessageRole.User);
        return lastUser?.Content ?? userPrompt;
    }

    /// <summary>
    /// 解析信任度枚举
    /// </summary>
    protected static TrustLevel ParseTrustLevel(string? value) => value switch {
        "DirectEvidence" => TrustLevel.DirectEvidence,
        "StrongCorroboration" => TrustLevel.StrongCorroboration,
        "Weak" => TrustLevel.Weak,
        "Hearsay" => TrustLevel.Hearsay,
        "Unreliable" => TrustLevel.Unreliable,
        _ => TrustLevel.Moderate,
    };
}

/// <summary>
/// 单次 LLM 调用结果 — 正文、token 用量与估算的提示词 token 数。
/// </summary>
/// <param name="Content">模型返回正文；失败或空响应为 null。</param>
/// <param name="Usage">token 用量；失败为 null。</param>
/// <param name="EstimatedPromptTokens">发出的提示词估算 token 数。</param>
public sealed record ReasoningCallResult(string? Content, TokenUsage? Usage, int EstimatedPromptTokens);