namespace Core.Agents.Coordinator;

public sealed partial class AgentCoordinator {
    /// <summary>
    /// 执行单个 Agent — 记录执行起止时间与结果到执行上下文
    /// </summary>
    /// <param name="agent">要执行的 Agent</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>执行结果</returns>
    public async Task<SubAgentResult> ExecuteAsync(IAgent agent, CancellationToken cancellationToken = default) {
        var agentId = AgentId.From(agent.ObjectId.UniqueId);
        if (!_executionContexts.TryGetValue(agentId, out var context)) {
            context = new AgentExecutionContext {
                AgentId = agentId,
                Task = agent.Descriptor.Task,
                SpawnedAt = _clock.GetUtcNow(),
                RetryCount = 0
            };
            SetExecutionContext(agentId, context);
        }

        context = UpdateExecutionContext(agentId, ctx => ctx with { LastExecutionStart = _clock.GetUtcNow() }) ?? context;

        try {
            var result = await _lifecycleManager.ExecuteAsync(agent, cancellationToken).ConfigureAwait(false);

            context = UpdateExecutionContext(agentId, ctx => ctx with {
                LastExecutionEnd = _clock.GetUtcNow(),
                Outcome = result.IsSuccess ? AgentOutcome.Succeeded : AgentOutcome.Failed
            }) ?? context;

            if (result.IsSuccess) {
                _logger?.LogInformation("[AgentCoordinator] Agent {AgentId} 执行成功", agent.ObjectId.UniqueId);
            } else {
                _logger?.LogWarning("[AgentCoordinator] Agent {AgentId} 执行失败: {Error}", agent.ObjectId.UniqueId, result.Error);
            }

            return result;
        } catch (Exception ex) {
            context = UpdateExecutionContext(agentId, ctx => ctx with {
                LastExecutionEnd = _clock.GetUtcNow(),
                Outcome = AgentOutcome.Failed
            }) ?? context;
            _logger?.LogError(ex, "[AgentCoordinator] Agent {AgentId} 执行异常", agent.ObjectId.UniqueId);
            throw;
        }
    }

    /// <summary>
    /// 暂停指定 Agent，委托给生命周期管理器
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否成功暂停</returns>
    public Task<bool> PauseAgentAsync(AgentId agentId, CancellationToken ct = default) {
        _logger?.LogInformation("[AgentCoordinator] 暂停Agent {AgentId}", agentId);
        return _lifecycleManager.PauseAgentAsync(agentId, ct);
    }

    /// <summary>
    /// 恢复指定 Agent，委托给生命周期管理器
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否成功恢复</returns>
    public Task<bool> ResumeAgentAsync(AgentId agentId, CancellationToken ct = default) {
        _logger?.LogInformation("[AgentCoordinator] 恢复Agent {AgentId}", agentId);
        return _lifecycleManager.ResumeAgentAsync(agentId, ct);
    }

    /// <summary>
    /// 取消指定 Agent，同时标记执行上下文为已取消
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否成功取消</returns>
    public async Task<bool> CancelAgentAsync(AgentId agentId, CancellationToken ct = default) {
        _logger?.LogInformation("[AgentCoordinator] 取消Agent {AgentId}", agentId);

        UpdateExecutionContext(agentId, ctx => ctx with { Outcome = AgentOutcome.Cancelled });

        return await _lifecycleManager.CancelAgentAsync(agentId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 取消所有 Agent，同时将所有执行上下文标记为已取消
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public async Task CancelAllAsync(CancellationToken ct = default) {
        _logger?.LogInformation("[AgentCoordinator] 取消所有Agent");

        foreach (var context in _executionContexts.Values) {
            UpdateExecutionContext(context.AgentId, ctx => ctx with { Outcome = AgentOutcome.Cancelled });
        }

        await _lifecycleManager.CancelAllAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 使用默认重试策略重试指定 Agent
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>重试结果；找不到上下文或达到最大重试次数时返回 null</returns>
    public async Task<SubAgentResult?> RetryAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        return await RetryWithPolicyAsync(agentId, RetryPolicy.Default, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 使用指定策略重试Agent
    /// </summary>
    public async Task<SubAgentResult?> RetryWithPolicyAsync(AgentId agentId, RetryPolicy policy, CancellationToken cancellationToken = default) {
        if (!_executionContexts.TryGetValue(agentId, out var context)) {
            _logger?.LogWarning("[AgentCoordinator] 无法找到Agent {AgentId} 的执行上下文", agentId);
            return null;
        }

        if (context.RetryCount >= policy.MaxRetries) {
            _logger?.LogWarning("[AgentCoordinator] Agent {AgentId} 已达到最大重试次数 {MaxRetries}", agentId, policy.MaxRetries);
            return null;
        }

        context = UpdateExecutionContext(agentId, ctx => ctx with { RetryCount = ctx.RetryCount + 1 }) ?? context;
        var delay = policy.GetDelay(context.RetryCount);

        _logger?.LogInformation("[AgentCoordinator] 等待 {DelayMs}ms 后重试Agent {AgentId} (第{RetryCount}次)",
            delay.TotalMilliseconds, agentId, context.RetryCount);

        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);

        var result = await _lifecycleManager.RetryAsync(agentId, cancellationToken).ConfigureAwait(false);

        if (result != null) {
            context = UpdateExecutionContext(agentId, ctx => ctx with { Outcome = result.IsSuccess ? AgentOutcome.Succeeded : AgentOutcome.Failed }) ?? context;
            if (result.IsSuccess) {
                _logger?.LogInformation("[AgentCoordinator] Agent {AgentId} 重试成功", agentId);
            } else if (context.RetryCount < policy.MaxRetries) {
                _logger?.LogWarning("[AgentCoordinator] Agent {AgentId} 重试失败，还可重试 {Remaining} 次",
                    agentId, policy.MaxRetries - context.RetryCount);
            }
        }

        return result;
    }

    /// <summary>
    /// 执行Agent并在失败时自动重试
    /// </summary>
    public async Task<SubAgentResult> ExecuteWithRetryAsync(AgentBase agent, RetryPolicy? policy = null, CancellationToken cancellationToken = default) {
        policy ??= RetryPolicy.Default;
        var agentId = AgentId.From(agent.ObjectId.UniqueId);
        var result = await ExecuteAsync(agent, cancellationToken).ConfigureAwait(false);

        while (!result.IsSuccess && !cancellationToken.IsCancellationRequested) {
            if (!_executionContexts.TryGetValue(agentId, out var context)) {
                break;
            }

            if (context.RetryCount >= policy.MaxRetries) {
                break;
            }

            var retryResult = await RetryWithPolicyAsync(agentId, policy, cancellationToken).ConfigureAwait(false);
            if (retryResult == null) {
                break;
            }

            result = retryResult;
        }

        return result;
    }

    /// <summary>
    /// 释放指定 Agent 资源 — 触发 SubagentStop Hook 后执行释放管道并清理执行上下文
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task DisposeAgentAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        _logger?.LogInformation("[AgentCoordinator] 释放Agent {AgentId} 资源", agentId);

        await _stopHookRunner.OnSubagentStopHookAsync(agentId, cancellationToken).ConfigureAwait(false);

        var ctx = new AgentDisposeContext {
            AgentId = agentId,
            CancellationToken = cancellationToken,
        };
        await _disposePipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);

        TryRemoveExecutionContext(agentId, out _);
        _agentStartTimer.Remove(agentId);
    }



    /// <summary>
    /// 并行执行多个 Agent，委托给执行引擎
    /// </summary>
    /// <param name="agents">要执行的 Agent 集合</param>
    /// <param name="options">并行执行选项</param>
    /// <param name="clusterOptions">集群执行选项</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>各 Agent 的执行结果列表</returns>
    public async Task<IReadOnlyList<SubAgentResult>> ExecuteParallelAsync(
        IEnumerable<IAgent> agents,
        ParallelOptions? options = null,
        ClusterExecutionOptions? clusterOptions = null,
        CancellationToken cancellationToken = default) {
        var agentList = agents.ToList();
        _logger?.LogInformation("[AgentCoordinator] 并行执行 {Count} 个Agent", agentList.Count);

        foreach (var agent in agentList) {
            UpdateExecutionContext(AgentId.From(agent.ObjectId.UniqueId), ctx => ctx with { ExecutionMode = AgentExecutionMode.Parallel });
        }

        return await _executionEngine.ExecuteParallelAsync(agentList, options, clusterOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 串行执行多个 Agent，委托给执行引擎
    /// </summary>
    /// <param name="agents">要执行的 Agent 集合</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>各 Agent 的执行结果列表</returns>
    public async Task<IReadOnlyList<SubAgentResult>> ExecuteSequentialAsync(
        IEnumerable<IAgent> agents,
        CancellationToken cancellationToken = default) {
        var agentList = agents.ToList();
        _logger?.LogInformation("[AgentCoordinator] 串行执行 {Count} 个Agent", agentList.Count);

        foreach (var agent in agentList) {
            UpdateExecutionContext(AgentId.From(agent.ObjectId.UniqueId), ctx => ctx with { ExecutionMode = AgentExecutionMode.Sequential });
        }

        return await _executionEngine.ExecuteSequentialAsync(agentList, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 执行主Agent，失败时依次尝试备用Agent
    /// </summary>
    public async Task<FallbackExecutionResult> ExecuteWithFallbackAsync(
        IAgent primaryAgent,
        IEnumerable<IAgent> fallbackAgents,
        CancellationToken cancellationToken = default) {
        var fallbacks = fallbackAgents.ToList();
        _logger?.LogInformation("[AgentCoordinator] 执行主Agent {AgentId}，准备 {FallbackCount} 个备用Agent",
            primaryAgent.ObjectId.UniqueId, fallbacks.Count);

        var results = new List<SubAgentResult>();
        var primaryResult = await ExecuteAsync(primaryAgent, cancellationToken).ConfigureAwait(false);
        results.Add(primaryResult);

        if (primaryResult.IsSuccess) {
            return new FallbackExecutionResult {
                AllResults = results,
                SuccessfulResult = primaryResult,
                SuccessAgentId = AgentId.From(primaryAgent.ObjectId.UniqueId),
                AttemptCount = 1
            };
        }

        _logger?.LogWarning("[AgentCoordinator] 主Agent {AgentId} 失败，尝试备用Agent", primaryAgent.ObjectId.UniqueId);

        foreach (var fallback in fallbacks) {
            if (cancellationToken.IsCancellationRequested) {
                break;
            }

            var fallbackResult = await ExecuteAsync(fallback, cancellationToken).ConfigureAwait(false);
            results.Add(fallbackResult);

            if (fallbackResult.IsSuccess) {
                _logger?.LogInformation("[AgentCoordinator] 备用Agent {AgentId} 执行成功", fallback.ObjectId.UniqueId);
                return new FallbackExecutionResult {
                    AllResults = results,
                    SuccessfulResult = fallbackResult,
                    SuccessAgentId = AgentId.From(fallback.ObjectId.UniqueId),
                    AttemptCount = results.Count
                };
            }
        }

        _logger?.LogError("[AgentCoordinator] 所有备用Agent均失败");
        return new FallbackExecutionResult {
            AllResults = results,
            SuccessfulResult = null,
            SuccessAgentId = null,
            AttemptCount = results.Count
        };
    }



    /// <summary>
    /// 向指定 Agent 发送消息；Agent 不存在或已终止时返回 false
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="message">要发送的消息</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>是否成功投递</returns>
    public async Task<bool> SendMessageAsync(AgentId agentId, CoordinatorAgentMessage message, CancellationToken cancellationToken = default) {
        var agent = await _lifecycleManager.GetAgentAsync(agentId, cancellationToken).ConfigureAwait(false);
        if (agent == null) {
            _logger?.LogWarning("[AgentCoordinator] 无法向不存在的Agent {AgentId} 发送消息", agentId);
            return false;
        }

        if (agent.Status.IsTerminal()) {
            _logger?.LogWarning("[AgentCoordinator] Agent {AgentId} 已结束，无法接收消息", agentId);
            return false;
        }

        return await _messageBroker.SendAsync(agentId, message, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 向所有活跃 Agent 广播消息
    /// </summary>
    /// <param name="message">要广播的消息</param>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task BroadcastAsync(CoordinatorAgentMessage message, CancellationToken cancellationToken = default) {
        var allAgents = await _lifecycleManager.GetAllAgentsAsync(cancellationToken).ConfigureAwait(false);
        var activeAgentCount = allAgents?.Count(a => !a.Status.IsTerminal()) ?? 0;

        _logger?.LogInformation("[AgentCoordinator] 广播消息给 {Count} 个活跃Agent", activeAgentCount);

        await _messageBroker.BroadcastAsync(message, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 读取指定 Agent 的消息流
    /// </summary>
    /// <param name="agentId">目标 Agent 标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>消息异步枚举流</returns>
    public IAsyncEnumerable<CoordinatorAgentMessage> ReadMessagesAsync(AgentId agentId, CancellationToken cancellationToken = default) {
        return _messageBroker.ReceiveAsync(agentId, cancellationToken);
    }




}
