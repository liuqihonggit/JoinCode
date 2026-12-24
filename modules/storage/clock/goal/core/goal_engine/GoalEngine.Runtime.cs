namespace Core.Goal;

public sealed partial class GoalEngine {
    private void StartEngineLoop() {
        _run.EngineCts?.Cancel();
        var runCts = new CancellationTokenSource();
        _run.EngineCts = runCts;
        _run.CompletionTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _run.EngineLoop = Task.Run(() => RunGoalLoopAsync(runCts));
    }

    private async Task RunGoalLoopAsync(CancellationTokenSource runCts) {
        var ct = runCts.Token;
        try {
            var state = _run.State;
            if (state is null)
                return;

            if (state.Mode == GoalMode.Swarm) {
                if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.GoalLoop)
                    || !FeatureFlagCatalog.GetBool(JccFeatureFlag.GoalSwarm)) {
                    throw new InvalidOperationException("GoalSwarm 开关已关闭");
                }
                await RunSwarmLoopAsync(state, ct).ConfigureAwait(false);
                return;
            }

            if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.GoalLoop))
                throw new InvalidOperationException("Goal 开关已关闭");

            while (!ct.IsCancellationRequested) {
                var current = _run.State;
                if (current is null || current.Status != GoalStatus.Pursuing)
                    return;
                if (!await RunSingleGoalRoundAsync(current, ct).ConfigureAwait(false))
                    return;
            }
        } catch (OperationCanceledException) {
            // Pause / Clear / MarkCompleted / MarkUnmet / Dispose 主动取消，状态由对应命令负责落盘。
        } catch (Exception ex) {
            // 循环任务无人 await：异常必须在此显式记录并诚实收口，避免"运行中、轮数 0"静默悬挂（FIX005）。
            _deps.Logger?.LogError(ex, "[GoalEngine] 引擎循环异常退出: {Message}", ex.Message);
            await FailGoalLoopAsync(ex).ConfigureAwait(false);
        } finally {
            if (ReferenceEquals(_run.EngineCts, runCts))
                _run.CompletionTcs?.TrySetResult();
        }
    }

    /// <summary>执行单目标直接轮询闭环：每轮注入上下文并评估，达成后收口。</summary>
    private async Task<bool> RunSingleGoalRoundAsync(GoalState state, CancellationToken ct) {
        if (state.TokenBudget is > 0 && state.TokensUsed >= state.TokenBudget.Value) {
            await MarkBudgetLimitedAsync().ConfigureAwait(false);
            return false;
        }

        var roundNumber = state.TurnsCompleted + 1;
        var stagnationAlert = Interlocked.Exchange(ref _run.PendingStagnationAlert, null);
        var prompt = ContinuationPromptBuilder.BuildRoundPrompt(
            state.GoalId,
            state.Objective,
            state.Verification,
            state.Constraints,
            roundNumber,
            state.TokensUsed,
            state.TokenBudget,
            state.LastEvaluation,
            stagnationAlert);

        _run.ChatHistory.AddUserMessage(prompt);
        var remainingBudget = state.TokenBudget.HasValue
            ? Math.Max(1, state.TokenBudget.Value - state.TokensUsed)
            : (int?)null;
        var roundOutput = await ExecuteGoalRoundAsync(state, roundNumber, prompt, remainingBudget, ct).ConfigureAwait(false);
        if (ct.IsCancellationRequested)
            return false;

        state.TurnsCompleted = roundNumber;
        state.TokensUsed += roundOutput.TokensUsed;
        _run.ChatHistory.AddAssistantMessage(roundOutput.Text);
        await PersistStateAsync(ct).ConfigureAwait(false);

        var evaluation = await EvaluateGoalRoundAsync(state, roundOutput.Text, ct).ConfigureAwait(false);
        if (evaluation.IsCompleted) {
            await MarkCompletedAsync(evaluation.Reason, CancellationToken.None).ConfigureAwait(false);
            return false;
        }

        state.LastEvaluation = evaluation;
        await PersistStateAsync(ct).ConfigureAwait(false);
        return true;
    }

    private async Task<GoalEvaluationResult> EvaluateGoalRoundAsync(GoalState state, string roundOutput, CancellationToken ct) =>
        await EvaluateObjectiveAsync(state.Objective, state.Verification, state.Constraints, roundOutput, ct).ConfigureAwait(false);

    private async Task<GoalRoundOutput> ExecuteGoalRoundAsync(
        GoalState state,
        int roundNumber,
        string prompt,
        int? remainingTokenBudget,
        CancellationToken ct,
        string? description = null,
        IReadOnlyList<ApiMessageDocument>? conversationSnapshot = null,
        string? graphNodeId = null) {
        var serviceProvider = _deps.ServiceProvider
            ?? throw new InvalidOperationException("[GoalEngine] 缺少 IServiceProvider，无法执行目标回合");
        var agentService = serviceProvider.GetService<IAgentService>()
            ?? throw new InvalidOperationException("[GoalEngine] 缺少 IAgentService，无法执行目标回合");

        var options = new AgentSpawnOptions {
            Description = description ?? $"goal-round-{roundNumber}",
            Prompt = prompt,
            Role = AgentRole.Executor,
            Variant = ExecutorVariant.Code,
            GoalId = state.GoalId,
            GraphNodeId = graphNodeId,
            TokenBudget = remainingTokenBudget,
            FreshContext = true,
            PermissionMode = PermissionMode.Unattended.ToValue(),
            ConversationSnapshot = conversationSnapshot,
        };

        var chunks = new List<string>();
        var tokensUsed = 0;
        AgentId? agentId = null;
        await foreach (var chunk in agentService.RunAgentStreamAsync(options, ct).ConfigureAwait(false)) {
            if (agentId is null && !string.IsNullOrEmpty(chunk.AgentId.Value))
                agentId = chunk.AgentId;
            switch (chunk.Type) {
                case AgentStreamChunkType.Content when !string.IsNullOrEmpty(chunk.Content):
                    chunks.Add(chunk.Content);
                    break;
                case AgentStreamChunkType.Error when !string.IsNullOrEmpty(chunk.Content):
                    chunks.Add($"\n[ERROR] {chunk.Content}\n");
                    break;
                case AgentStreamChunkType.Complete when chunk.Usage is not null:
                    tokensUsed += chunk.Usage.TotalTokens;
                    break;
            }
        }

        return new GoalRoundOutput(string.Concat(chunks), tokensUsed, agentId);
    }

    private async Task MarkBudgetLimitedAsync() {
        var state = _run.State;
        if (state is null || state.Status != GoalStatus.Pursuing)
            return;

        state.Status = GoalStatus.BudgetLimited;
        state.AchievedAt = _deps.Clock.GetUtcNow();
        state.LastEvaluation = GoalEvaluationResult.NotCompleted(
            $"Token 预算耗尽: {state.TokensUsed}/{state.TokenBudget}");
        await PersistStateAsync(CancellationToken.None).ConfigureAwait(false);
        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        await RestorePermissionModeAsync(CancellationToken.None).ConfigureAwait(false);
        _run.CompletionTcs?.TrySetResult();
        _deps.Logger?.LogWarning(L.T(StringKey.GoalEngineBudgetExhausted), state.GoalId, state.TokensUsed, state.TokenBudget);
    }

    private async Task FailGoalLoopAsync(Exception ex) {
        var state = _run.State;
        if (state is null || state.Status != GoalStatus.Pursuing)
            return;

        state.Status = GoalStatus.Unmet;
        state.AchievedAt = _deps.Clock.GetUtcNow();
        state.LastEvaluation = GoalEvaluationResult.NotCompleted($"目标循环异常终止: {ex.Message}");
        await PersistStateAsync(CancellationToken.None).ConfigureAwait(false);
        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        await RestorePermissionModeAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private readonly record struct GoalRoundOutput(string Text, int TokensUsed, AgentId? AgentId = null);

    private GoalId GenerateGoalId() {
        var counter = Interlocked.Increment(ref _run.GoalCounter);
        return GoalId.From($"goal_{counter:D4}_{_deps.Clock.GetUtcNow():yyyyMMddHHmmss}");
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

        Interlocked.Exchange(ref _run.PendingStagnationAlert, alertPrompt);
        _run.State.StagnationAlertedAt = _deps.Clock.GetUtcNow();

        _deps.Logger?.LogWarning(
            "Stagnation alert queued for next goal round {GoalId}: elapsed={Elapsed}s, turns={Turns}",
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

        var state = _run.State;
        if (state is { Mode: GoalMode.Swarm }) {
            MarkSwarmNodesStopped(state, "会话已关闭");
            CancelAllSwarmNodeOperations();
            await PersistStateAsync(CancellationToken.None).ConfigureAwait(false);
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

    private async Task RegisterMainAgentAsync(GoalId goalId, string objective, int? tokenBudget) {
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
                c.Reply.SetResult(await HandleStartCommandAsync(c).ConfigureAwait(false));
                break;

            case PauseCmd c:
                await ExecuteLifecycleAsync(c.CancellationToken, PauseViaPipelineAsync, PauseDirectAsync).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case ResumeCmd c:
                await ExecuteLifecycleAsync(c.CancellationToken, ResumeViaPipelineAsync, ResumeDirectAsync).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case StopSwarmCmd c:
                await HandleStopSwarmAsync(c).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case SwarmControlCmd c:
                c.Reply.SetResult(await HandleSwarmControlAsync(c.Request, c.CancellationToken).ConfigureAwait(false));
                break;

            case ClearCmd c:
                await ExecuteLifecycleAsync(c.CancellationToken, ClearViaPipelineAsync, ClearDirectAsync).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case RehydrateCmd c:
                await RehydrateCoreAsync(c.CancellationToken, c.GoalId).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case MarkCompletedCmd c:
                await ExecuteMarkLifecycleAsync(c.Reason, c.CancellationToken, MarkCompletedViaPipelineAsync, MarkCompletedDirectAsync).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;

            case MarkUnmetCmd c:
                await ExecuteMarkLifecycleAsync(c.Reason, c.CancellationToken, MarkUnmetViaPipelineAsync, MarkUnmetDirectAsync).ConfigureAwait(false);
                c.Reply.SetResult(null);
                break;
        }
    }

    private async Task<GoalState> HandleStartCommandAsync(StartCmd c) {
        return _deps.LifecyclePipeline is not null
            ? await StartViaPipelineAsync(c.Objective, c.Constraints, c.TokenBudget, c.SystemPrompt, c.Verification, c.Mode, c.CancellationToken).ConfigureAwait(false)
            : await StartDirectAsync(c.Objective, c.Constraints, c.TokenBudget, c.SystemPrompt, c.Verification, c.Mode, c.CancellationToken).ConfigureAwait(false);
    }

    private async Task ExecuteLifecycleAsync(
        CancellationToken cancellationToken,
        Func<CancellationToken, Task> viaPipeline,
        Func<CancellationToken, Task> direct) {
        if (_deps.LifecyclePipeline is not null) {
            await viaPipeline(cancellationToken).ConfigureAwait(false);
        } else {
            await direct(cancellationToken).ConfigureAwait(false);
        }
        await PersistStateAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ExecuteMarkLifecycleAsync(
        string reason,
        CancellationToken cancellationToken,
        Func<string, CancellationToken, Task> viaPipeline,
        Func<string, CancellationToken, Task> direct) {
        if (_deps.LifecyclePipeline is not null) {
            await viaPipeline(reason, cancellationToken).ConfigureAwait(false);
        } else {
            await direct(reason, cancellationToken).ConfigureAwait(false);
        }
        await PersistStateAsync(cancellationToken).ConfigureAwait(false);
    }

    private abstract class GoalEngineCommand {
        internal TaskCompletionSource<object?> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class StartCmd : GoalEngineCommand {
        internal required string Objective { get; init; }
        internal List<string> Constraints { get; init; } = [];
        internal int? TokenBudget { get; init; }
        internal string? SystemPrompt { get; init; }
        internal string? Verification { get; init; }
        internal GoalMode Mode { get; init; } = GoalMode.Single;
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class PauseCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class StopSwarmCmd : GoalEngineCommand {
        internal string? Reason { get; init; }
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class SwarmControlCmd : GoalEngineCommand {
        internal required SwarmControlRequest Request { get; init; }
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class ResumeCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class ClearCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
    }

    private sealed class RehydrateCmd : GoalEngineCommand {
        internal CancellationToken CancellationToken { get; init; }
        internal GoalId? GoalId { get; init; }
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
