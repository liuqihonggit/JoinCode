
namespace Core.Agents.Coordinator;

/// <summary>
/// Swarm 权限请求数据 — Worker 向 Leader 发起的工具权限请求
/// </summary>
public sealed partial class SwarmPermissionRequestData {
    /// <summary>
    /// 请求唯一标识
    /// </summary>
    public required RequestId RequestId { get; init; }
    /// <summary>
    /// 工具名称
    /// </summary>
    public required string ToolName { get; init; }
    /// <summary>
    /// 工具调用唯一标识
    /// </summary>
    public required ToolUseId ToolUseId { get; init; }
    /// <summary>
    /// 工具调用描述
    /// </summary>
    public required string Description { get; init; }
    /// <summary>
    /// 发起请求的 Worker 智能体标识
    /// </summary>
    public required AgentId WorkerAgentId { get; init; }
}

/// <summary>
/// Swarm 权限响应数据 — Leader 对 Worker 权限请求的回复
/// </summary>
public sealed partial class SwarmPermissionResponseData {
    /// <summary>
    /// 对应请求的唯一标识
    /// </summary>
    public required RequestId RequestId { get; init; }
    /// <summary>
    /// 权限行为（allow/deny）
    /// </summary>
    public required string Behavior { get; init; }
    /// <summary>
    /// 反馈信息（拒绝时使用）
    /// </summary>
    public string? Feedback { get; init; }
    /// <summary>
    /// 更新后的工具输入参数
    /// </summary>
    public Dictionary<string, JsonElement> UpdatedInput { get; init; } = [];
    /// <summary>
    /// 权限更新列表
    /// </summary>
    public List<SwarmPermissionUpdateData> PermissionUpdates { get; init; } = [];
}

/// <summary>
/// Swarm 权限更新数据 — 单个工具的权限变更条目
/// </summary>
public sealed partial class SwarmPermissionUpdateData {
    /// <summary>
    /// 工具名称
    /// </summary>
    public required string ToolName { get; init; }
    /// <summary>
    /// 权限行为（允许或拒绝）
    /// </summary>
    public required PermissionBehavior Action { get; init; }
}

/// <summary>Swarm 权限回调服务 — 管理权限请求的回调注册与触发，处理权限决策结果的通知分发</summary>
public sealed partial class SwarmPermissionCallbackService : ServiceEntity, ISwarmPermissionCallbackHandler {
    private readonly IMailbox _messageBroker;
    private readonly ILogger<SwarmPermissionCallbackService>? _logger;
    private readonly ISubAgentContextAccessor _subAgentContextAccessor;
    private readonly IClockService _clock;
    private readonly TimeSpan _pendingTimeout;
    private volatile ImmutableHamT<RequestId, SwarmPermissionCallback> _pendingCallbacks = ImmutableHamT<RequestId, SwarmPermissionCallback>.Empty;
    private volatile ImmutableHamT<RequestId, SwarmPermissionRequest> _pendingRequests = ImmutableHamT<RequestId, SwarmPermissionRequest>.Empty;
    private volatile ImmutableHamT<RequestId, DateTimeOffset> _pendingRequestTimes = ImmutableHamT<RequestId, DateTimeOffset>.Empty;

    /// <summary>
    /// 初始化 Swarm 权限回调服务
    /// </summary>
    /// <param name="messageBroker">消息邮箱</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="subAgentContextAccessor">子智能体上下文访问器</param>
    /// <param name="clock">时钟服务，用于超时清理判定（可选，默认系统时钟）</param>
    public SwarmPermissionCallbackService(
        IMailbox messageBroker,
        ILogger<SwarmPermissionCallbackService>? logger = null,
        ISubAgentContextAccessor? subAgentContextAccessor = null,
        IClockService? clock = null) {
        _messageBroker = messageBroker ?? throw new ArgumentNullException(nameof(messageBroker));
        _logger = logger;
        _subAgentContextAccessor = subAgentContextAccessor ?? new SubAgentContextAccessor();
        _clock = clock ?? SystemClockService.Instance;
        _pendingTimeout = FeatureFlagCatalog.GetTimeSpan("SwarmWorkerHandler.LeaderResponseTimeoutMs");
    }

    /// <summary>
    /// 创建权限请求并加入待处理队列
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="toolUseId">工具调用唯一标识</param>
    /// <param name="input">工具输入参数</param>
    /// <param name="description">工具调用描述</param>
    /// <param name="suggestions">权限建议列表</param>
    /// <returns>创建的权限请求</returns>
    public SwarmPermissionRequest CreatePermissionRequest(
        ToolName toolName,
        ToolUseId toolUseId,
        Dictionary<string, JsonElement> input,
        string description,
        List<PermissionUpdate>? suggestions) {
        PruneExpiredPending();
        var request = new SwarmPermissionRequest {
            Id = RequestId.New(),
            ToolName = toolName,
            ToolUseId = toolUseId,
            Input = input,
            Description = description,
            PermissionSuggestions = suggestions
        };

        SetPendingRequest(request.Id, request);
        SetPendingRequestTime(request.Id, _clock.GetUtcNow());

        _logger?.LogDebug("创建权限请求: RequestId={RequestId}, Tool={ToolName}", request.Id, toolName);

        return request;
    }

    /// <summary>
    /// 异步通过邮箱发送权限请求到 Leader
    /// </summary>
    /// <param name="request">权限请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>表示异步操作的任务</returns>
    public async Task SendPermissionRequestViaMailboxAsync(
        SwarmPermissionRequest request,
        CancellationToken cancellationToken = default) {
        var workerAgentId = AgentId.From(_subAgentContextAccessor.Current?.AgentId.Value ?? "unknown");
        var leaderAgentId = _subAgentContextAccessor.Current?.ParentAgentId ?? AgentId.From(AgentRole.Coordinator.ToValue());

        var data = new SwarmPermissionRequestData {
            RequestId = request.Id,
            ToolName = request.ToolName.Value,
            ToolUseId = request.ToolUseId,
            Description = request.Description,
            WorkerAgentId = workerAgentId
        };

        var content = JsonSerializer.Serialize(data, SwarmJsonContext.Default.SwarmPermissionRequestData);

        var message = new CoordinatorAgentMessage {
            FromAgentId = workerAgentId,
            ToAgentId = leaderAgentId,
            MessageType = SwarmPermissionMessageType.PermissionRequest.ToValue(),
            Content = content
        };

        await _messageBroker.SendAsync(leaderAgentId, message, cancellationToken).ConfigureAwait(false);

        _logger?.LogInformation(
            "权限请求已发送到 Leader: RequestId={RequestId}, Tool={ToolName}, Leader={LeaderId}",
            request.Id, request.ToolName, leaderAgentId);
    }

    /// <summary>
    /// 注册权限回调，等待 Leader 响应
    /// </summary>
    /// <param name="callback">权限回调</param>
    public void RegisterPermissionCallback(SwarmPermissionCallback callback) {
        PruneExpiredPending();
        if (!_pendingRequestTimes.TryGetValue(callback.RequestId, out _)) {
            SetPendingRequestTime(callback.RequestId, _clock.GetUtcNow());
        }
        SetPendingCallback(callback.RequestId, callback);

        _logger?.LogDebug("注册权限回调: RequestId={RequestId}", callback.RequestId);
    }

    /// <summary>
    /// 异步处理权限响应，触发对应回调的允许或拒绝分支
    /// </summary>
    /// <param name="requestId">请求唯一标识</param>
    /// <param name="allowed">是否允许</param>
    /// <param name="updatedInput">更新后的工具输入</param>
    /// <param name="permissionUpdates">权限更新列表</param>
    /// <param name="feedback">反馈信息</param>
    /// <returns>表示异步操作的任务</returns>
    public async Task HandlePermissionResponseAsync(
        RequestId requestId,
        bool allowed,
        Dictionary<string, JsonElement>? updatedInput,
        List<PermissionUpdate>? permissionUpdates,
        string? feedback) {
        PruneExpiredPending();
        if (!TryRemovePendingCallback(requestId, out var callback)) {
            _logger?.LogWarning("未找到权限回调: RequestId={RequestId}", requestId);
            return;
        }

        TryRemovePendingRequest(requestId, out _);
        TryRemovePendingRequestTime(requestId, out _);

        _logger?.LogInformation(
            "处理权限响应: RequestId={RequestId}, Allowed={Allowed}",
            requestId, allowed);

        if (allowed) {
            await callback.OnAllow(updatedInput, permissionUpdates, feedback).ConfigureAwait(false);
        } else {
            await callback.OnReject(feedback).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 获取指定请求的待处理权限请求
    /// </summary>
    /// <param name="requestId">请求唯一标识</param>
    /// <returns>待处理权限请求，不存在则返回 null</returns>
    public SwarmPermissionRequest? GetPendingRequest(RequestId requestId) {
        PruneExpiredPending();
        return _pendingRequests.GetValueOrDefault(requestId);
    }

    /// <summary>
    /// 异步处理收到的权限响应消息，反序列化后调用 HandlePermissionResponseAsync
    /// </summary>
    /// <param name="message">收到的协调器消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步操作的任务</returns>
    public async Task ProcessIncomingResponseMessageAsync(CoordinatorAgentMessage message, CancellationToken ct = default) {
        if (message.MessageType != SwarmPermissionMessageType.PermissionResponse.ToValue()) {
            return;
        }

        try {
            var data = RelaxedJsonSerializer.Deserialize(
                message.Content,
                SwarmJsonContext.Default.SwarmPermissionResponseData);

            if (data == null) {
                _logger?.LogWarning("无法反序列化权限响应: From={FromId}", message.FromAgentId);
                return;
            }

            var allowed = data.Behavior == PermissionBehaviorEnumConstants.Allow;

            List<PermissionUpdate>? permissionUpdates = null;
            if (data.PermissionUpdates is { Count: > 0 } swarmUpdates) {
                permissionUpdates = [];
                foreach (var pu in swarmUpdates) {
                    // 外部回传工具名按宽松边界解析，非法条目丢弃，不抛出未处理异常。
                    if (!ToolName.TryParse(pu.ToolName, out var toolName)) continue;
                    permissionUpdates.Add(new PermissionUpdate {
                        ToolName = toolName,
                        Action = pu.Action.ToValue(),
                        Destination = "session"
                    });
                }
            }

            await HandlePermissionResponseAsync(
                data.RequestId,
                allowed,
                data.UpdatedInput,
                permissionUpdates,
                data.Feedback).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogError(ex, "处理权限响应消息失败: From={FromId}", message.FromAgentId);
        }
    }

    /// <summary>
    /// 清理超过 Leader 响应超时的 pending 请求与回调，返回清理条数。
    /// </summary>
    public int PruneExpiredPending() {
        var now = _clock.GetUtcNow();
        var expired = _pendingRequestTimes
            .Where(kv => now - kv.Value >= _pendingTimeout)
            .Select(kv => kv.Key)
            .ToList();
        foreach (var requestId in expired) {
            TryRemovePendingCallback(requestId, out _);
            TryRemovePendingRequest(requestId, out _);
            TryRemovePendingRequestTime(requestId, out _);
            _logger?.LogWarning("权限请求等待超时，已清理 pending 回调: RequestId={RequestId}, Timeout={Timeout}",
                requestId, _pendingTimeout);
        }
        return expired.Count;
    }

    /// <summary>当前待处理权限请求的数量（访问前惰性清理超时项）。</summary>
    public int PendingRequestCount {
        get {
            PruneExpiredPending();
            return _pendingRequests.Count;
        }
    }

    /// <summary>当前待处理权限回调的数量（访问前惰性清理超时项）。</summary>
    public int PendingCallbackCount {
        get {
            PruneExpiredPending();
            return _pendingCallbacks.Count;
        }
    }

    private void SetPendingCallback(RequestId key, SwarmPermissionCallback value) {
        var current = _pendingCallbacks;
        while (true) {
            var updated = current.SetItem(key, value);
            if (Interlocked.CompareExchange(ref _pendingCallbacks, updated, current) == current) return;
            current = _pendingCallbacks;
        }
    }

    private void SetPendingRequest(RequestId key, SwarmPermissionRequest value) {
        var current = _pendingRequests;
        while (true) {
            var updated = current.SetItem(key, value);
            if (Interlocked.CompareExchange(ref _pendingRequests, updated, current) == current) return;
            current = _pendingRequests;
        }
    }

    private void SetPendingRequestTime(RequestId key, DateTimeOffset value) {
        var current = _pendingRequestTimes;
        while (true) {
            var updated = current.SetItem(key, value);
            if (Interlocked.CompareExchange(ref _pendingRequestTimes, updated, current) == current) return;
            current = _pendingRequestTimes;
        }
    }

    private bool TryRemovePendingRequestTime(RequestId key, [NotNullWhen(true)] out DateTimeOffset? value) {
        value = null;
        var current = _pendingRequestTimes;
        while (current.TryGetValue(key, out var existing)) {
            value = existing;
            var updated = current.Remove(key);
            if (Interlocked.CompareExchange(ref _pendingRequestTimes, updated, current) == current) return true;
            current = _pendingRequestTimes;
        }
        return false;
    }

    private bool TryRemovePendingCallback(RequestId key, [NotNullWhen(true)] out SwarmPermissionCallback? value) {
        value = null;
        var current = _pendingCallbacks;
        while (current.TryGetValue(key, out var existing)) {
            value = existing;
            var updated = current.Remove(key);
            if (Interlocked.CompareExchange(ref _pendingCallbacks, updated, current) == current) return true;
            current = _pendingCallbacks;
        }
        return false;
    }

    private bool TryRemovePendingRequest(RequestId key, [NotNullWhen(true)] out SwarmPermissionRequest? value) {
        value = null;
        var current = _pendingRequests;
        while (current.TryGetValue(key, out var existing)) {
            value = existing;
            var updated = current.Remove(key);
            if (Interlocked.CompareExchange(ref _pendingRequests, updated, current) == current) return true;
            current = _pendingRequests;
        }
        return false;
    }
}