namespace Core.Agents;

public sealed partial class AgentServiceImpl {
    /// <summary>
    /// 向指定代理发送消息，通过消息代理路由并记录到 transcript
    /// </summary>
    /// <param name="agentId">目标代理唯一标识</param>
    /// <param name="message">消息内容</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>是否发送成功</returns>
    public async Task<bool> SendMessageToAgentAsync(AgentId agentId, string message, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value, nameof(agentId));
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        if (_deps.MessageBroker is null) {
            _logger?.LogWarning("[AgentServiceImpl] IMailbox 未注册，无法发送消息");
            return false;
        }

        var agentMessage = new CoordinatorAgentMessage {
            FromAgentId = AgentId.From("parent"),
            ToAgentId = agentId,
            MessageType = "user_message",
            Content = message,
            // TASK063 steer — @子代理邮箱转发打断并发送：消息入邮箱同时请求目标代理打断当前轮
            //（用户语义：转发必须打断并提示，不躺着等下轮消费）
            InterruptAndSend = true
        };

        var sent = await _deps.MessageBroker.SendAsync(agentId, agentMessage, cancellationToken).ConfigureAwait(false);

        if (sent) {
            // 打断路由 — 运行中的代理实例直接 RequestSteer（chunk 循环检查点尽快收尾；
            // 未运行实例无轮可打断静默跳过 — 消息仍在邮箱等下轮消费）
            var target = await _lifecycleManager.GetAgentAsync(agentId, cancellationToken).ConfigureAwait(false);
            target?.RequestSteer();
            _logger?.LogInformation("[AgentServiceImpl] 消息已发送给代理 {AgentId}（steer 打断已请求）", agentId);
            await AppendTranscriptEntryAsync(agentId, "user", $"[MESSAGE] {message}", cancellationToken).ConfigureAwait(false);
        }

        return sent;
    }

    /// <summary>
    /// 将用户输入转发给运行中的子代理 — 用户在子代理运行期间追加的输入
    /// 消息入 IAgentInputForwardQueue，由子代理每轮 LLM 调用前主动 TryDrain 消费；
    /// TASK063 steer — 转发同时请求打断当前轮（对齐邮箱路径语义，两条转发链一致）
    /// </summary>
    public async Task<bool> ForwardUserInputToAgentAsync(AgentId agentId, string userInput, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value, nameof(agentId));
        ArgumentException.ThrowIfNullOrWhiteSpace(userInput);

        if (_deps.InputForwardQueue is null) {
            _logger?.LogWarning("[AgentServiceImpl] IAgentInputForwardQueue 未注册，无法转发用户输入");
            return false;
        }

        await _deps.InputForwardQueue.EnqueueAsync(agentId, userInput, cancellationToken).ConfigureAwait(false);

        // steer 打断路由 — 运行中实例打断当前轮（转发消息在检查点收尾后的下轮 TryDrain 消费）
        var target = await _lifecycleManager.GetAgentAsync(agentId, cancellationToken).ConfigureAwait(false);
        target?.RequestSteer();

        _logger?.LogInformation("[AgentServiceImpl] 用户输入已转发给子代理 {AgentId}（steer 打断已请求）", agentId);
        await AppendTranscriptEntryAsync(agentId, "user", $"[USER_FORWARD] {userInput}", cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// 向运行中的代理发送结构化消息 — 对齐 TS SendMessageTool 结构化消息路由
    /// 将结构化消息数据包装为 AgentMessage，通过 AgentMessageBroker 路由
    /// </summary>
    public async Task<bool> SendStructuredMessageAsync(AgentId agentId, StructuredMessageData structuredData, string rawMessage, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value, nameof(agentId));

        if (_deps.MessageBroker is null) {
            _logger?.LogWarning("[AgentServiceImpl] IMailbox 未注册，无法发送结构化消息");
            return false;
        }

        var messageType = structuredData.Type.ToValue();
        var agentMessage = new CoordinatorAgentMessage {
            FromAgentId = AgentId.From("parent"),
            ToAgentId = agentId,
            MessageType = messageType,
            Content = rawMessage,
            StructuredType = structuredData.Type,
            RequestId = structuredData.RequestId,
            Payload = structuredData.Payload
        };

        var sent = await _deps.MessageBroker.SendAsync(agentId, agentMessage, cancellationToken).ConfigureAwait(false);

        if (sent) {
            _logger?.LogInformation("[AgentServiceImpl] 结构化消息({Type})已发送给代理 {AgentId}", messageType, agentId);
            await AppendTranscriptEntryAsync(agentId, "user", $"[{messageType.ToUpperInvariant()}] {rawMessage}", cancellationToken).ConfigureAwait(false);
        }

        return sent;
    }

    /// <summary>
    /// 获取指定代理接收到的所有消息
    /// </summary>
    /// <param name="agentId">代理唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理消息信息集合</returns>
    public async Task<IEnumerable<JoinCode.Abstractions.Interfaces.AgentMessageInfo>> GetAgentMessagesAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId.Value, nameof(agentId));

        if (_deps.MessageBroker is null) {
            _logger?.LogWarning("[AgentServiceImpl] IMailbox 未注册，无法获取消息");
            return [];
        }

        var messages = new List<JoinCode.Abstractions.Interfaces.AgentMessageInfo>();

        await foreach (var msg in _deps.MessageBroker.ReceiveAsync(agentId, cancellationToken).ConfigureAwait(false)) {
            messages.Add(new JoinCode.Abstractions.Interfaces.AgentMessageInfo {
                FromAgentId = msg.FromAgentId,
                MessageType = msg.MessageType,
                Content = msg.Content,
                Timestamp = msg.Timestamp
            });
        }

        return messages;
    }

    private void StartWorkerPermissionResponseRouting(AgentId agentId) {
        if (_deps.MessageBroker is null || _deps.PermissionCallbackService is null) return;

        try {
            _backgroundTaskActor.Tell(new BackgroundTaskCommand($"WorkerPermissionRouting-{agentId}", ct => RouteWorkerPermissionResponsesAsync(agentId, ct)));

            _logger?.LogDebug("[AgentServiceImpl] Worker 权限响应路由已启动: AgentId={AgentId}", agentId);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AgentServiceImpl] 启动 Worker 权限响应路由失败: AgentId={AgentId}", agentId);
        }
    }

    private async Task RouteWorkerPermissionResponsesAsync(AgentId agentId, CancellationToken ct) {
        if (_deps.MessageBroker is null || _deps.PermissionCallbackService is null) return;
        // ct 传入 ReceiveAsync — MailboxBase 底层 ReadAllAsync(ct) 随取消退出；
        // 漏传时无消息场景 Channel 读永不退出（E2E 实测 Host.DisposeAsync WhenAll 永挂 —
        // dumpasync 链：AgentServiceImpl.DisposeAsync → BackgroundTaskActor → 本循环）
        await foreach (var message in _deps.MessageBroker.ReceiveAsync(agentId, ct).ConfigureAwait(false)) {
            if (message.MessageType == SwarmPermissionMessageType.PermissionResponse.ToValue()) {
                await _deps.PermissionCallbackService.ProcessIncomingResponseMessageAsync(message).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 安排一次"子代理到期"探测 — 越过 <see cref="SubAgentExpiryThreshold"/> 时若仍在运行，
    /// 向主代理投递一次 <c>&lt;subagent-expired&gt;</c>（只在没有在途轮次时开轮）。
    /// <para>
    /// 这里**不终止**子代理：执行层的职责是把"还在跑、要不要继续"这个事实交回主代理，
    /// 由它决定继续等 / 暂停 / 终止（ADR 0172）。
    /// </para>
    /// </summary>
    private void ScheduleSubAgentExpiryProbe(IAgent subAgent) {
        if (_deps.AgentWaker is null) return;
        var sessionId = subAgent.Context?.SessionId;
        if (sessionId is null || sessionId.Value.IsEmpty) return;

        var agentId = AgentId.From(subAgent.ObjectId.UniqueId);
        var description = subAgent.Descriptor.Task;
        var threshold = SubAgentExpiryThreshold;
        _backgroundTaskActor.Tell(new BackgroundTaskCommand(
            $"SubAgentExpiry-{agentId}",
            ct => ProbeSubAgentExpiryAsync(agentId, description, sessionId.Value, threshold, ct)));
    }

    /// <summary>到期探测主体 — 到点后先确认"仍在运行"，再投递一次；已结束/已提示过则静默返回</summary>
    private async Task ProbeSubAgentExpiryAsync(AgentId agentId, string description, SessionId sessionId, TimeSpan threshold, CancellationToken cancellationToken) {
        try {
            // ADR 0177: 阈值按活跃时长累计 — 睡眠/挂起期间不推进，
            // 否则合盖几小时后唤醒会立刻投一条"已运行 15m"的假到期。
            if (!await WaitActiveAsync(threshold, cancellationToken).ConfigureAwait(false))
                return;
        } catch (OperationCanceledException) {
            return;
        }

        if (!_runtime.ExpiryNotified.TryAdd(agentId, 0))
            return;

        try {
            // 已经结束就别打扰主代理 —— 完成事件那条通道会负责通知
            if (await GetRunningAgentByIdAsync(agentId, cancellationToken).ConfigureAwait(false) is null)
                return;

            await NotifySubAgentExpiredAsync(agentId, description, sessionId, threshold, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            // 服务释放中，无需提示
        } catch (Exception ex) {
            _logger?.LogDebug(ex, "[AgentServiceImpl] 子代理到期提示投递失败 {AgentId}", agentId);
        }
    }

    /// <summary>
    /// 按活跃时长等待指定预算 — 睡眠/挂起期间不消耗（ADR 0177）
    /// <para>每片最长 30s，片间用 <see cref="ActiveRuntimeClock"/> 只累计真正被调度的时长。</para>
    /// </summary>
    /// <param name="budget">需要的活跃时长</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预算耗尽返回 true；被取消返回 false</returns>
    private static async Task<bool> WaitActiveAsync(TimeSpan budget, CancellationToken ct) {
        var clock = new ActiveRuntimeClock();
        var remaining = budget;
        var maxSlice = FeatureFlagCatalog.GetTimeSpan("AgentServiceImpl.MaxSliceMs");

        while (remaining > TimeSpan.Zero) {
            var slice = remaining < maxSlice ? remaining : maxSlice;
            try {
                await Task.Delay(slice, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                return false;
            }

            var before = clock.Active;
            clock.Advance(slice);
            remaining -= clock.Active - before;
        }

        return true;
    }

    /// <summary>
    /// 向主代理投递一次"子代理仍在运行"的到期事件 — 去重由探测点负责（运行态 ExpiryNotified 集合），
    /// 本方法只负责一次投递
    /// </summary>
    /// <param name="agentId">子代理 ID</param>
    /// <param name="description">任务描述</param>
    /// <param name="sessionId">所属会话</param>
    /// <param name="elapsed">已运行时长</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>投递成功（含已被冷却丢弃）返回 true；无唤醒器返回 false</returns>
    internal async Task<bool> NotifySubAgentExpiredAsync(AgentId agentId, string description, SessionId sessionId, TimeSpan elapsed, CancellationToken cancellationToken = default) {
        var waker = _deps.AgentWaker;
        if (waker is null)
            return false;

        JoinCode.Abstractions.Interfaces.BackgroundEventMetrics.RecordSubAgentExpired();
        var text = JoinCode.Abstractions.Interfaces.BackgroundEventTexts.SubAgentExpired(agentId, description, elapsed);
        var outcome = await waker.WakeAsync(sessionId, JoinCode.Abstractions.Interfaces.WakeReason.SubAgentExpired, text, cancellationToken).ConfigureAwait(false);
        _logger?.LogInformation("[AgentServiceImpl] 子代理 {AgentId} 越过 {Threshold} 仍在运行，已提示主代理决策（{Outcome}）",
            agentId, elapsed, outcome);
        return true;
    }

    private async Task RunBackgroundAgentAsync(IAgent subAgent, TaskCompletionSource<JoinCode.Abstractions.Interfaces.AgentResult> tcs, CancellationToken cancellationToken, IDisposable? permit = null) {
        using var scope = subAgent.Context?.EnterScopeWithCwd(subAgent.Options.WorktreePath);
        try {
            var result = await _lifecycleManager.ExecuteAsync(subAgent, cancellationToken).ConfigureAwait(false);

            var agentResult = MapToResult(result);
            tcs.SetResult(agentResult);

            FireAgentCompleted(subAgent, agentResult);
        } catch (OperationCanceledException) {
            var agentResult = new JoinCode.Abstractions.Interfaces.AgentResult {
                AgentId = AgentId.From(subAgent.ObjectId.UniqueId),
                Success = false,
                Output = string.Empty,
                Error = "Agent was cancelled",
                TokensUsed = subAgent.Context?.TokenUsage.TotalTokens ?? 0
            };
            tcs.SetResult(agentResult);

            FireAgentCompleted(subAgent, agentResult);
        } catch (Exception ex) {
            var agentResult = new JoinCode.Abstractions.Interfaces.AgentResult {
                AgentId = AgentId.From(subAgent.ObjectId.UniqueId),
                Success = false,
                Output = string.Empty,
                Error = ex.Message,
                TokensUsed = subAgent.Context?.TokenUsage.TotalTokens ?? 0
            };
            tcs.SetResult(agentResult);

            FireAgentCompleted(subAgent, agentResult);
        } finally {
            permit?.Dispose();
            GetRuntimeState(AgentId.From(subAgent.ObjectId.UniqueId))?.BackgroundCts?.Dispose();
            UpdateRuntimeState(AgentId.From(subAgent.ObjectId.UniqueId), s => s with { BackgroundCts = null });
            // 后台任务结束即回收无变更 worktree（TASK346）
            if (JccFeatureFlags.WorktreeReclaimOnCompleteEnabled) {
                await CleanupWorktreeIfNeededAsync(AgentId.From(subAgent.ObjectId.UniqueId), CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private void FireAgentCompleted(IAgent subAgent, JoinCode.Abstractions.Interfaces.AgentResult result) {
        try {
            var status = result.Success ? AgentStatus.Completed : AgentStatus.Failed;
            var completion = FinalizeAgentCompletionState(subAgent, result);
            PublishAgentCompletedEvent(subAgent, result, status, completion);
            PublishAgentTaskNotification(subAgent, result, status, completion);
            ScheduleCompletionPersistence(subAgent, result, status);
        } catch (Exception ex) {
            _logger?.LogError(ex, "[AgentServiceImpl] 触发AgentCompleted事件失败: {AgentId}", AgentId.From(subAgent.ObjectId.UniqueId));
        }
    }

    private (long? DurationMs, int? ToolUseCount, int? TokenCount) FinalizeAgentCompletionState(
        IAgent subAgent, JoinCode.Abstractions.Interfaces.AgentResult result) {
        _runtime.ExpiryNotified.TryRemove(AgentId.From(subAgent.ObjectId.UniqueId), out _);
        _deps.InputForwardQueue?.Unregister(AgentId.From(subAgent.ObjectId.UniqueId));
        UnregisterAgentNameIndex(subAgent);

        var runtimeState = GetRuntimeState(AgentId.From(subAgent.ObjectId.UniqueId));
        if (runtimeState?.ProgressTracker is { } tracker && subAgent.Context is not null)
            tracker.RecordTokenUsage(subAgent.Context.TokenUsage.TotalTokens);

        var durationMs = _runtime.StartTimer.TryRemoveDurationMs(AgentId.From(subAgent.ObjectId.UniqueId), _clock.GetUtcNow());
        UpdateRuntimeState(AgentId.From(subAgent.ObjectId.UniqueId), s => s with {
            FinalOutput = result.Output,
            IsSuccess = result.Success,
            ExecutionTimeMs = durationMs,
        });
        runtimeState?.ActivityHistory?.Append(AgentActivityType.Finished, result.Success ? "✓ 完成" : $"✗ {result.Error}", result.Success ? "✓" : "✗", isError: !result.Success);
        return (durationMs, runtimeState?.ProgressTracker?.ToolUseCount, subAgent.Context?.TokenUsage.TotalTokens);
    }

    private void PublishAgentCompletedEvent(
        IAgent subAgent, JoinCode.Abstractions.Interfaces.AgentResult result, AgentStatus status,
        (long? DurationMs, int? ToolUseCount, int? TokenCount) completion) {
        AgentCompleted?.Invoke(this, new JoinCode.Abstractions.Interfaces.AgentCompletedEventArgs {
            AgentId = AgentId.From(subAgent.ObjectId.UniqueId),
            Status = status,
            Description = subAgent.Descriptor.Task,
            Output = result.Output,
            Error = result.Error,
            ExecutionTimeMs = completion.DurationMs,
            Role = subAgent.Options.Role,
            Variant = subAgent.Options.Variant,
            ToolUseId = null,
            WorktreePath = subAgent.Options.WorktreePath,
            WorktreeBranch = subAgent.Options.WorktreeBranch,
            ToolUseCount = completion.ToolUseCount,
            TokenCount = completion.TokenCount
        });
    }

    private void PublishAgentTaskNotification(
        IAgent subAgent, JoinCode.Abstractions.Interfaces.AgentResult result, AgentStatus status,
        (long? DurationMs, int? ToolUseCount, int? TokenCount) completion) {
        var notification = new JoinCode.Abstractions.Interfaces.AgentTaskNotification {
            TaskId = TaskId.From(subAgent.ObjectId.UniqueId),
            Status = status.ToValue(),
            Description = subAgent.Descriptor.Task,
            ToolUseId = null,
            Output = result.Success ? result.Output : null,
            Error = result.Success ? null : result.Error,
            ExecutionTimeMs = completion.DurationMs,
            Role = subAgent.Options.Role,
            Variant = subAgent.Options.Variant,
            ToolUseCount = completion.ToolUseCount,
            TokenCount = completion.TokenCount,
            WorktreePath = subAgent.Options.WorktreePath,
            WorktreeBranch = subAgent.Options.WorktreeBranch
        };
        _notificationQueue?.Enqueue(subAgent.Context?.ParentAgentId, notification.ToXml());

        // ADR 0171: 后台完成事件在会话空闲时开一轮唤醒宿主；轮次在跑时由步首排空消费，
        // AgentWaker 会返回 RunningNoop 而不重复投递。投递走后台 actor，不阻塞完成路径。
        var wakeSessionId = subAgent.Context?.SessionId;
        var waker = _deps.AgentWaker;
        if (waker is not null && wakeSessionId is { IsEmpty: false }) {
            var wakeReason = result.Success
                ? JoinCode.Abstractions.Interfaces.WakeReason.AgentCompleted
                : JoinCode.Abstractions.Interfaces.WakeReason.AgentFailed;
            var wakeText = notification.ToXml();
            try {
                _backgroundTaskActor.Tell(new BackgroundTaskCommand(
                    $"WakeHost-{AgentId.From(subAgent.ObjectId.UniqueId)}",
                    ct => waker.WakeAsync(wakeSessionId.Value, wakeReason, wakeText, ct)));
            } catch (ObjectDisposedException ex) {
                _logger?.LogDebug(ex, "[AgentServiceImpl] 宿主退出与后台唤醒竞态，跳过投递: {AgentId}", AgentId.From(subAgent.ObjectId.UniqueId));
            }
        }
    }

    private void ScheduleCompletionPersistence(
        IAgent subAgent, JoinCode.Abstractions.Interfaces.AgentResult result, AgentStatus status) {
        try {
            _backgroundTaskActor.Tell(new BackgroundTaskCommand($"PersistCompletion-{AgentId.From(subAgent.ObjectId.UniqueId)}", ct => PersistCompletionAsync(subAgent, result, status, ct)));
        } catch (ObjectDisposedException ex) {
            _logger?.LogDebug(ex, "[AgentServiceImpl] 宿主退出与完成落盘竞态，跳过持久化: {AgentId}", AgentId.From(subAgent.ObjectId.UniqueId));
        }
    }

    private async Task PersistCompletionAsync(IAgent subAgent, JoinCode.Abstractions.Interfaces.AgentResult result, AgentStatus status, CancellationToken cancellationToken) {
        if (_deps.TranscriptService is null) return;

        try {
            var role = result.Success ? "assistant" : "error";
            var content = result.Success ? result.Output : $"ERROR: {result.Error}";
            await AppendTranscriptEntryAsync(AgentId.From(subAgent.ObjectId.UniqueId), role, content, cancellationToken).ConfigureAwait(false);

            var durationMs = _runtime.StartTimer.TryRemoveDurationMs(AgentId.From(subAgent.ObjectId.UniqueId), _clock.GetUtcNow());

            await _deps.TranscriptService.SaveMetadataAsync(SubAgentContext.Current?.SessionId ?? global::JoinCode.Abstractions.Ids.SessionId.From(SessionIdFactory.DefaultSessionId), new JoinCode.Abstractions.Interfaces.AgentMetadata {
                AgentId = AgentId.From(subAgent.ObjectId.UniqueId),
                AgentType = subAgent.Options.Variant?.ToValue() ?? subAgent.Options.Role.ToValue(),
                Description = subAgent.Descriptor.Task,
                WorktreePath = subAgent.Options.WorktreePath,
                ModelName = subAgent.Options.ModelName,
                CompletedAt = _clock.GetUtcNow(),
                Status = status.ToValue(),
                ErrorMessage = result.Success ? null : result.Error,
                DurationMs = durationMs
            }, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) { } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AgentServiceImpl] 持久化代理完成记录失败: {AgentId}", AgentId.From(subAgent.ObjectId.UniqueId));
        }
    }

    private async Task CleanupMcpServersIfNeededAsync(AgentId agentId, CancellationToken cancellationToken) {
        if (_deps.McpServerManager is null) return;

        try {
            await _deps.McpServerManager.CleanupAgentMcpServersAsync(agentId, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AgentServiceImpl] Agent {AgentId} MCP 服务器清理失败", agentId);
        }
    }

    private async Task AppendTranscriptEntryAsync(AgentId agentId, string role, string content, CancellationToken cancellationToken = default) {
        if (_deps.TranscriptService is null) return;

        try {
            await _deps.TranscriptService.AppendEntryAsync(SubAgentContext.Current?.SessionId ?? global::JoinCode.Abstractions.Ids.SessionId.From(SessionIdFactory.DefaultSessionId), agentId, new TranscriptEntry {
                SessionId = SubAgentContext.Current?.SessionId ?? global::JoinCode.Abstractions.Ids.SessionId.From(SessionIdFactory.DefaultSessionId),
                Role = role,
                Content = content,
                Timestamp = _clock.GetUtcNow(),
                AgentId = agentId,
                IsSidechain = true
            }, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AgentServiceImpl] 写入代理Transcript失败: {AgentId}", agentId);
        }
    }

    private static JoinCode.Abstractions.Interfaces.AgentInfo MapToAgentInfo(IAgent subAgent, SubAgentResult? result = null) {
        return new JoinCode.Abstractions.Interfaces.AgentInfo {
            Id = subAgent.ObjectId.UniqueId,
            Description = subAgent.Descriptor.Task,
            Role = subAgent.Options.Role,
            Variant = subAgent.Options.Variant,
            Status = subAgent.Status.ToAgentStatus(),
            StartedAt = subAgent.StartedAt,
            CompletedAt = subAgent.CompletedAt,
            Output = result?.Output
        };
    }

    private static JoinCode.Abstractions.Interfaces.AgentResult MapToResult(SubAgentResult result) {
        return new JoinCode.Abstractions.Interfaces.AgentResult {
            AgentId = result.AgentId,
            Success = result.IsSuccess,
            Output = result.Output,
            Error = result.Error,
            TokensUsed = result.TokensUsed
        };
    }

    /// <summary>异步释放资源 — 取消活动任务、清理 worktree、释放服务锁与依赖句柄</summary>
    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _runtime.Disposed, 1) != 0) return;

        _runtime.DisposeCts.CancelAndDisposeSafe(_logger);
        await _backgroundTaskActor.DisposeAsync().ConfigureAwait(false);

        if (_deps.WorktreeManager is not null) {
            try {
                var sessions = await _deps.WorktreeManager.GetAllWorktreeSessionsAsync(CancellationToken.None).ConfigureAwait(false);
                foreach (var agentId in sessions.Keys) {
                    try {
                        await _deps.WorktreeManager.CleanupWorktreeAsync(AgentId.From(agentId), cancellationToken: CancellationToken.None).ConfigureAwait(false);
                    } catch (Exception ex) {
                        _logger?.LogDebug(ex, "OnDispose 清理 worktree {AgentId} 失败", agentId);
                    }
                }
            } catch (Exception ex) {
                _logger?.LogDebug(ex, "OnDispose 获取 worktree sessions 失败");
            }
        }

        foreach (var kvp in _runtime.States) {
            kvp.Value.BackgroundCts?.Cancel();
            kvp.Value.BackgroundCts?.Dispose();
        }
        while (true) {
            var current = _runtime.States;
            if (Interlocked.CompareExchange(ref _runtime.States, ImmutableHamT<AgentId, AgentRuntimeState>.Empty, current) == current) break;
        }
        if (_ownsSpawnPermit && _spawnPermit is IAsyncDisposable ownedPermit) {
            await ownedPermit.DisposeAsync().ConfigureAwait(false);
        }
        await base.DisposeAsync().ConfigureAwait(false);
    }
}
