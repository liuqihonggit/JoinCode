namespace Core.Hooks.ToolPermission;

/// <summary>
/// 权限上下文 — 封装单次权限检查所需的工具调用信息、日志器和队列操作
/// </summary>
public sealed class PermissionContext {
    private readonly IPermissionLogger _logger;
    private readonly IPermissionQueueOperations? _queueOps;

    /// <summary>
    /// 工具调用标识
    /// </summary>
    public PermissionToolCall ToolCall { get; }

    /// <summary>
    /// 工具名称
    /// </summary>
    public string ToolName => ToolCall.ToolName;

    /// <summary>
    /// 工具输入参数
    /// </summary>
    public Dictionary<string, JsonElement> Input => ToolCall.Input;

    /// <summary>
    /// 消息ID
    /// </summary>
    public MessageId MessageId => ToolCall.MessageId;

    /// <summary>
    /// 工具使用ID
    /// </summary>
    public ToolUseId ToolUseId => ToolCall.ToolUseId;

    /// <summary>
    /// 取消令牌
    /// </summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>
    /// 构造权限上下文
    /// </summary>
    public PermissionContext(
        PermissionToolCall toolCall,
        IPermissionLogger logger,
        IPermissionQueueOperations? queueOps = null,
        CancellationToken cancellationToken = default) {
        ToolCall = toolCall ?? throw new ArgumentNullException(nameof(toolCall));
        _logger = logger;
        _queueOps = queueOps;
        CancellationToken = cancellationToken;
    }

    /// <summary>
    /// 向后兼容的构造函数 — 逐步迁移到 PermissionToolCall 版本
    /// </summary>
    public PermissionContext(
        string toolName,
        Dictionary<string, JsonElement> input,
        MessageId messageId,
        ToolUseId toolUseId,
        IPermissionLogger logger,
        IPermissionQueueOperations? queueOps = null,
        CancellationToken cancellationToken = default)
        : this(new PermissionToolCall { ToolName = toolName, Input = input, MessageId = messageId, ToolUseId = toolUseId }, logger, queueOps, cancellationToken) {
    }

    /// <summary>
    /// 记录权限决策日志
    /// </summary>
    public void LogDecision(PermissionDecisionArgs args, int? permissionPromptStartTimeMs = null) {
        var waitMs = permissionPromptStartTimeMs.HasValue
            ? (int?)(Environment.TickCount - permissionPromptStartTimeMs.Value)
            : null;

        var context = new PermissionLogContext {
            ToolName = ToolName,
            Input = Input,
            MessageId = MessageId,
            ToolUseId = ToolUseId,
            WaitingForUserPermissionMs = waitMs
        };

        _logger.LogPermissionDecision(context, args);
    }

    /// <summary>
    /// 记录权限取消日志
    /// </summary>
    public void LogCancelled() {
        var context = new PermissionLogContext {
            ToolName = ToolName,
            Input = Input,
            MessageId = MessageId,
            ToolUseId = ToolUseId
        };

        _logger.LogPermissionCancelled(context);
    }

    /// <summary>
    /// 若已取消则解析为中止决策 — 返回 true 表示已解析
    /// </summary>
    public bool ResolveIfAborted(Action<PermissionDecision> resolve) {
        if (!CancellationToken.IsCancellationRequested) return false;

        LogCancelled();
        resolve(CancelAndAbort());
        return true;
    }

    /// <summary>
    /// 构造取消并中止的拒绝决策
    /// </summary>
    public PermissionDecision CancelAndAbort(string? feedback = null) {
        var baseMessage = string.IsNullOrEmpty(feedback)
            ? "Permission request cancelled"
            : $"Permission denied: {feedback}";

        return new PermissionDenyDecision {
            Message = baseMessage,
            DecisionReason = new HookDecisionReason {
                HookName = "CancelAndAbort",
                Reason = feedback
            }
        };
    }

    /// <summary>
    /// 构造允许决策
    /// </summary>
    public PermissionDecision BuildAllow(
        Dictionary<string, JsonElement> updatedInput,
        PermissionDecisionReason? decisionReason = null,
        bool userModified = false,
        string? acceptFeedback = null) {
        return new PermissionAllowDecision {
            UpdatedInput = updatedInput,
            DecisionReason = decisionReason,
            UserModified = userModified,
            AcceptFeedback = acceptFeedback
        };
    }

    /// <summary>
    /// 构造拒绝决策
    /// </summary>
    public PermissionDecision BuildDeny(string message, PermissionDecisionReason decisionReason) {
        return new PermissionDenyDecision {
            Message = message,
            DecisionReason = decisionReason
        };
    }

    /// <summary>
    /// 处理用户批准 — 记录日志并构造允许决策
    /// </summary>
    public async Task<PermissionAllowDecision> HandleUserAllowAsync(
        Dictionary<string, JsonElement> updatedInput,
        List<PermissionUpdate> permissionUpdates,
        string? feedback = null,
        int? permissionPromptStartTimeMs = null,
        PermissionDecisionReason? decisionReason = null) {
        LogDecision(
            new AcceptDecisionArgs {
                ApprovalSource = new PermissionApprovalSource {
                    Type = PermissionDecisionSourceType.User,
                    Permanent = permissionUpdates.Count > 0
                }
            },
            permissionPromptStartTimeMs);

        var userModified = !DictionaryEquals(Input, updatedInput);
        var trimmedFeedback = feedback?.Trim();

        return new PermissionAllowDecision {
            UpdatedInput = updatedInput,
            UserModified = userModified,
            DecisionReason = decisionReason,
            AcceptFeedback = trimmedFeedback
        };
    }

    /// <summary>
    /// 处理 Hook 批准 — 记录日志并构造允许决策
    /// </summary>
    public async Task<PermissionAllowDecision> HandleHookAllowAsync(
        Dictionary<string, JsonElement> finalInput,
        List<PermissionUpdate> permissionUpdates,
        int? permissionPromptStartTimeMs = null) {
        LogDecision(
            new AcceptDecisionArgs {
                ApprovalSource = new PermissionApprovalSource {
                    Type = PermissionDecisionSourceType.Hook,
                    Permanent = permissionUpdates.Count > 0,
                    HookName = "PermissionRequest"
                }
            },
            permissionPromptStartTimeMs);

        return new PermissionAllowDecision {
            UpdatedInput = finalInput,
            DecisionReason = new HookDecisionReason {
                HookName = "PermissionRequest"
            }
        };
    }

    /// <summary>
    /// 推入权限队列项
    /// </summary>
    public void PushToQueue(PermissionQueueItem item) => _queueOps?.Push(item);

    /// <summary>
    /// 从权限队列移除当前项
    /// </summary>
    public void RemoveFromQueue() => _queueOps?.Remove(ToolUseId);

    /// <summary>
    /// 更新当前队列项
    /// </summary>
    public void UpdateQueueItem(Action<PermissionQueueItem> patch) => _queueOps?.Update(ToolUseId, patch);

    private static bool DictionaryEquals(Dictionary<string, JsonElement>? a, Dictionary<string, JsonElement>? b) {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null) return false;
        if (a.Count != b.Count) return false;

        foreach (var kvp in a) {
            if (!b.TryGetValue(kvp.Key, out var bValue)) return false;
            if (kvp.Value.ValueKind != bValue.ValueKind) return false;
            if (!JsonElementEquals(kvp.Value, bValue)) return false;
        }

        return true;
    }

    private static bool JsonElementEquals(JsonElement a, JsonElement b) {
        return a.ValueKind switch {
            JsonValueKind.String => a.GetString() == b.GetString(),
            JsonValueKind.Number => a.GetRawText() == b.GetRawText(),
            JsonValueKind.True or JsonValueKind.False => a.GetBoolean() == b.GetBoolean(),
            JsonValueKind.Null => true,
            _ => a.GetRawText() == b.GetRawText()
        };
    }
}
