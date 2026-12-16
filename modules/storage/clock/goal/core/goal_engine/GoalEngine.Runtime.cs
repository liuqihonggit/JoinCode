namespace Core.Goal;

public sealed partial class GoalEngine {
    private async Task RunGoalLoopAsync(CancellationToken ct) {
        try {
            if (_run.GoalGraph is null || _run.GraphEngine is null || _run.State is null) {
                throw new InvalidOperationException("GoalGraph 未构建 — BuildDefaultGraphIfAbsent 应确保 Graph 总是可用");
            }

            _deps.Logger?.LogInformation("[GoalEngine] 使用 Graph 引擎执行: {GraphName}", _run.GoalGraph.Name);
            _run.State = await _run.GraphEngine.ExecuteAsync(_run.GoalGraph, _run.State, _run.ChatHistory, ct).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            // 循环任务无人 await：异常必须在此显式记录，否则 /goal 会以"运行中、轮数 0"静默悬挂（FIX005）。
            _deps.Logger?.LogError(ex, "[GoalEngine] 引擎循环异常退出: {Message}", ex.Message);
            throw;
        } finally {
            _run.CompletionTcs?.TrySetResult();
        }
    }

    private string GenerateGoalId() {
        var counter = Interlocked.Increment(ref _run.GoalCounter);
        return $"goal_{counter:D4}_{_deps.Clock.GetUtcNow():yyyyMMddHHmmss}";
    }

    private ValueTask OnHeartbeatAsync(CancellationToken cancellationToken) {
        _deps.Logger?.LogDebug(L.T(StringKey.GoalEngineHeartbeatTriggered),
            _run.State?.GoalId, _run.State?.TurnsCompleted);

        CheckStagnationAndAlert();

        return ValueTask.CompletedTask;
    }

    private static readonly int StagnationElapsedThresholdSeconds = FeatureFlagCatalog.GetInt("GoalEngine.Runtime.StagnationElapsedThresholdSeconds"); // yaml默认 60
    private static readonly int StagnationMaxTurnsThreshold = FeatureFlagCatalog.GetInt("GoalEngine.Runtime.StagnationMaxTurnsThreshold"); // yaml默认 3
    private static readonly int StagnationCooldownSeconds = FeatureFlagCatalog.GetInt("GoalEngine.StagnationCooldownSeconds"); // yaml默认 60

    private void CheckStagnationAndAlert() {
        if (_run.State is null || _run.State.Status != GoalStatus.Pursuing)
            return;

        var elapsedSeconds = (int)_run.State.Elapsed.TotalSeconds;
        if (elapsedSeconds < StagnationElapsedThresholdSeconds)
            return;

        if (_run.State.TurnsCompleted >= StagnationMaxTurnsThreshold)
            return;

        if (_run.State.LastEvaluation is { IsCompleted: true })
            return;

        if (_run.State.StagnationAlertedAt.HasValue) {
            var sinceLastAlert = (_deps.Clock.GetUtcNow() - _run.State.StagnationAlertedAt.Value).TotalSeconds;
            if (sinceLastAlert < StagnationCooldownSeconds)
                return;
        }

        var alertPrompt = ContinuationPromptBuilder.BuildStagnationAlertPrompt(
            _run.State.Objective,
            elapsedSeconds,
            _run.State.TurnsCompleted);

        _run.ChatHistory.AddSystemMessage(alertPrompt);
        _run.State.StagnationAlertedAt = _deps.Clock.GetUtcNow();

        _deps.Logger?.LogWarning(
            "Stagnation alert injected for goal {GoalId}: elapsed={Elapsed}s, turns={Turns}",
            _run.State.GoalId, elapsedSeconds, _run.State.TurnsCompleted);
    }

    /// <summary>
    /// 异步释放 — 取消引擎循环、重置心跳并释放资源
    /// </summary>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _run.Disposed, 1) != 0) return;

        _commandChannel.Writer.TryComplete();
        try {
            await (_run.ConsumerTask ?? Task.CompletedTask).ConfigureAwait(false);
        } catch (OperationCanceledException) {
        }

        _run.EngineCts?.Cancel();
        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);

        if (_run.EngineLoop != null) {
            try {
                await _run.EngineLoop.ConfigureAwait(false);
            } catch (OperationCanceledException) {
            }
        }

        if (_run.SavedPermissionMode.HasValue) {
            await RestorePermissionModeAsync(CancellationToken.None).ConfigureAwait(false);
        }

        await _deps.Heartbeat.DisposeAsync().ConfigureAwait(false);
        _run.EngineCts?.Dispose();
        _run.EngineCts = null;
        var graphEngine = _run.GraphEngine;
        if (graphEngine is not null) await graphEngine.DisposeAsync().ConfigureAwait(false);
        _run.GraphEngine = null;
        _run.CompletionTcs?.TrySetCanceled();
    }

    private async Task SwitchToGoalPermissionModeAsync(CancellationToken cancellationToken) {
        if (_deps.PermissionManager == null) return;

        try {
            var currentMode = await _deps.PermissionManager.GetCurrentModeAsync(cancellationToken).ConfigureAwait(false);
            if (currentMode is PermissionMode.Bypass or PermissionMode.Unattended) {
                _deps.Logger?.LogInformation("[GoalEngine] 当前权限模式为 {Mode}，跳过切换到 Unattended", currentMode);
                return;
            }

            _run.SavedPermissionMode = currentMode;
            await _deps.PermissionManager.SetPermissionModeAsync(PermissionMode.Unattended, cancellationToken).ConfigureAwait(false);
            _deps.Logger?.LogInformation(L.T(StringKey.PermissionModeSwitched), _run.SavedPermissionMode, PermissionMode.Unattended);
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, L.T(StringKey.PermissionModeSwitchFailed));
            _run.SavedPermissionMode = null;
        }
    }

    private async Task RestorePermissionModeAsync(CancellationToken cancellationToken) {
        if (_deps.PermissionManager == null || !_run.SavedPermissionMode.HasValue) return;

        try {
            await _deps.PermissionManager.SetPermissionModeAsync(_run.SavedPermissionMode.Value, cancellationToken).ConfigureAwait(false);
            _deps.Logger?.LogInformation(L.T(StringKey.PermissionModeRestored), _run.SavedPermissionMode.Value);
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, L.T(StringKey.PermissionModeRestoreFailed));
        } finally {
            _run.SavedPermissionMode = null;
        }
    }

    private async Task RegisterMainAgentAsync(string goalId, string objective, int? tokenBudget) {
        var mainAgents = Core.Agents.Coordinator.AgentBase.GetMainAgents();
        if (mainAgents.Count > 0) {
            _deps.Logger?.LogInformation("[GoalEngine] mainAgent 已存在: {AgentId}, 跳过注册", mainAgents[0].Id);
            return;
        }

        if (_deps.ServiceProvider is null) {
            _deps.Logger?.LogWarning("[GoalEngine] IServiceProvider 未注入，无法创建 mainAgent，Goal={GoalId}", goalId);
            return;
        }

        var queryEngine = _deps.ServiceProvider.GetService<IQueryEngine>();
        if (queryEngine is null) {
            _deps.Logger?.LogWarning("[GoalEngine] IQueryEngine 未注入，无法创建 mainAgent，Goal={GoalId}", goalId);
            return;
        }

        var agentFactory = _deps.ServiceProvider.GetService<IAgentFactory>();
        if (agentFactory is null) {
            _deps.Logger?.LogWarning("[GoalEngine] IAgentFactory 未注入，无法创建 mainAgent，Goal={GoalId}", goalId);
            return;
        }

        var mainAgent = agentFactory.Create(
            task: objective,
            options: new SubAgentOptions { DisplayName = "mainAgent", Role = AgentRole.Coordinator },
            queryEngine: queryEngine,
            logger: _deps.Logger,
            clock: _deps.Clock,
            name: "mainAgent",
            role: AgentRole.Coordinator,
            goalId: goalId);

        // 队长(main agent)侧延迟邮件注入 — 与 ForkSpawnMiddleware 给 fork 注入对齐
        // main agent 不走 ForkSpawnMiddleware, 需在此显式注入; Agent 空闲时立即读取邮件
        var deferredMailService = _deps.ServiceProvider.GetService<JoinCode.Abstractions.Interfaces.IDeferredMailService>();
        if (deferredMailService is not null) {
            mainAgent.Ports.DeferredMailService = deferredMailService;
        }

        var spawnPipeline = _deps.ServiceProvider.GetService<Infrastructure.Pipeline.MiddlewarePipeline<Core.Agents.UnifiedSpawnContext>>();
        if (spawnPipeline is not null) {
            try {
                var context = new Core.Agents.UnifiedSpawnContext {
                    Task = objective,
                    IsMainAgent = true,
                    Agent = mainAgent,
                };
                await spawnPipeline.ExecuteAsync(context, default).ConfigureAwait(false);
            } catch (Exception ex) {
                _deps.Logger?.LogWarning(ex, "[GoalEngine] 主代理走统一管道失败，回退到直接创建");
            }
        }

        _deps.Logger?.LogInformation("[GoalEngine] mainAgent 创建并注册到 SessionScope: {AgentId}, Goal={GoalId}", mainAgent.ObjectId.UniqueId, goalId);
    }

    private async Task ConsumeCommandsAsync() {
        await foreach (var cmd in _commandChannel.Reader.ReadAllAsync()) {
            try {
                await ProcessCommandAsync(cmd).ConfigureAwait(false);
            } catch (Exception ex) {
                cmd.Reply.TrySetException(ex);
            }
        }
    }

    private async Task ProcessCommandAsync(GoalEngineCommand cmd) {
        switch (cmd) {
            case StartCmd c:
                BuildDefaultGraphIfAbsent(c.Objective, c.TokenBudget);
                GoalState startResult;
                if (_deps.LifecyclePipeline is not null) {
                    startResult = await StartViaPipelineAsync(c.Objective, c.Constraints, c.TokenBudget, c.SystemPrompt, c.CancellationToken).ConfigureAwait(false);
                } else {
                    startResult = await StartDirectAsync(c.Objective, c.Constraints, c.TokenBudget, c.SystemPrompt, c.CancellationToken).ConfigureAwait(false);
                }
                c.Reply.SetResult(startResult);
                break;

            case PauseCmd c:
                if (_deps.LifecyclePipeline is not null) {
                    await PauseViaPipelineAsync(c.CancellationToken).ConfigureAwait(false);
                } else {
                    await PauseDirectAsync(c.CancellationToken).ConfigureAwait(false);
                }
                await PersistStateAsync(c.CancellationToken).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case ResumeCmd c:
                if (_deps.LifecyclePipeline is not null) {
                    await ResumeViaPipelineAsync(c.CancellationToken).ConfigureAwait(false);
                } else {
                    await ResumeDirectAsync(c.CancellationToken).ConfigureAwait(false);
                }
                await PersistStateAsync(c.CancellationToken).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case ClearCmd c:
                if (_deps.LifecyclePipeline is not null) {
                    await ClearViaPipelineAsync(c.CancellationToken).ConfigureAwait(false);
                } else {
                    await ClearDirectAsync(c.CancellationToken).ConfigureAwait(false);
                }
                await PersistStateAsync(c.CancellationToken).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case ResetCmd c:
                if (_deps.LifecyclePipeline is not null) {
                    await ResetViaPipelineAsync(c.CancellationToken).ConfigureAwait(false);
                } else {
                    await ResetDirectAsync(c.CancellationToken).ConfigureAwait(false);
                }
                await PersistStateAsync(c.CancellationToken).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case RehydrateCmd c:
                await RehydrateCoreAsync(c.CancellationToken, c.GoalId).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case MarkCompletedCmd c:
                if (_deps.LifecyclePipeline is not null) {
                    await MarkCompletedViaPipelineAsync(c.Reason, c.CancellationToken).ConfigureAwait(false);
                } else {
                    await MarkCompletedDirectAsync(c.Reason, c.CancellationToken).ConfigureAwait(false);
                }
                await PersistStateAsync(c.CancellationToken).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case MarkUnmetCmd c:
                if (_deps.LifecyclePipeline is not null) {
                    await MarkUnmetViaPipelineAsync(c.Reason, c.CancellationToken).ConfigureAwait(false);
                } else {
                    await MarkUnmetDirectAsync(c.Reason, c.CancellationToken).ConfigureAwait(false);
                }
                await PersistStateAsync(c.CancellationToken).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;
        }
    }

    private abstract class GoalEngineCommand {
        internal TaskCompletionSource<object?> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class StartCmd : GoalEngineCommand {
        internal required string Objective { get; init; }
        internal List<string> Constraints { get; init; } = [];
        internal int? TokenBudget { get; init; }
        internal string? SystemPrompt { get; init; }
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class PauseCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class ResumeCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class ClearCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class ResetCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class RehydrateCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
        internal string? GoalId { get; init; }
    }

    private sealed class MarkCompletedCmd : GoalEngineCommand {
        internal required string Reason { get; init; }
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class MarkUnmetCmd : GoalEngineCommand {
        internal required string Reason { get; init; }
        internal CancellationToken CancellationToken { get; init; }
    }
}
