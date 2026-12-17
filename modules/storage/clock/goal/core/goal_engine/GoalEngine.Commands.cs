namespace Core.Goal;

public sealed partial class GoalEngine {
    /// <summary>
    /// 异步启动目标 — 设置状态为 Pursuing 并进入目标循环
    /// </summary>
    /// <param name="objective">目标描述</param>
    /// <param name="constraints">约束条件列表，可选</param>
    /// <param name="tokenBudget">Token 预算上限，可选</param>
    /// <param name="systemPrompt">系统提示词，可选</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>初始目标状态</returns>
    public async Task<GoalState> StartAsync(
        string objective,
        List<string>? constraints = null,
        int? tokenBudget = null,
        string? systemPrompt = null,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(objective);
        var cmd = new StartCmd {
            Objective = objective,
            Constraints = constraints ?? [],
            TokenBudget = tokenBudget,
            SystemPrompt = systemPrompt,
            CancellationToken = cancellationToken,
        };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        var reply = await cmd.Reply.Task.ConfigureAwait(false);
        return reply is GoalState state ? state : throw new InvalidOperationException("StartAsync reply was not a GoalState");
    }

    private void BuildDefaultGraphIfAbsent(string objective, int? tokenBudget) {
        if (_run.GoalGraph is not null && _run.GraphEngine is not null)
            return;

        ArgumentNullException.ThrowIfNull(_deps.ServiceProvider);

        _run.GraphEngine = new GoalGraphEngine(
            _deps.Kernel,
            _deps.Evaluator,
            _deps.ServiceProvider,
            logger: null,
            heartbeat: _deps.Heartbeat,
            clock: _deps.Clock);

        if (_deps.TemplateRegistry is not null && _deps.TemplateRegistry.TryFindMatch(objective, out var template)) {
            _run.GoalGraph = template.BuildGraph(_run.GraphEngine, objective);
            _deps.Logger?.LogInformation("[GoalEngine] 匹配到 Graph 模板: {TemplateName} → {GraphName}", template.Name, _run.GoalGraph.Name);
            return;
        }

        _run.GoalGraph = BuildDefaultGraph(objective, tokenBudget);
        _deps.Logger?.LogInformation("[GoalEngine] 自动构建 agent→reviewer Graph: {Objective}", objective);
    }

    private static GoalGraph BuildDefaultGraph(string objective, int? tokenBudget) {
        var dag = new Dag<GoalNodePayload>();

        dag.AddNode(new DagNode<GoalNodePayload> {
            Id = "agent",
            Payload = new GoalNodePayload {
                Kind = GoalNodeKind.Agent,
                Name = AgentRole.Executor.ToValue(),
                Role = AgentRole.Executor,
                Instruction = objective,
                TokenBudget = tokenBudget,
            },
        });

        dag.AddNode(new DagNode<GoalNodePayload> {
            Id = "reviewer",
            Payload = new GoalNodePayload {
                Kind = GoalNodeKind.Agent,
                Name = "reviewer",
                Role = AgentRole.Coordinator,
                SystemPrompt = "You are an independent reviewer. Evaluate the following work output objectively. You must determine if the task was completed successfully. Reply with PASS if the work meets the requirements, or FAIL with specific issues if it does not. Do not assume context you were not given — judge only by what you see.",
                Instruction = "Review the following work output and determine if it successfully completes the task. Be objective and thorough.",
                FreshContext = true,
                TokenBudget = tokenBudget.HasValue ? tokenBudget.Value / 4 : null,
            },
        });

        dag.AddEdge(new DagEdge { Id = "e-agent-reviewer", FromId = "agent", ToId = "reviewer" });

        const string backEdgeId = "e-reviewer-agent";
        dag.TryAddEdge(new DagEdge { Id = backEdgeId, FromId = "reviewer", ToId = "agent", Label = "FAIL" });
        dag.Nodes["agent"].InEdgeIds.Remove(backEdgeId);

        return new GoalGraph {
            Name = objective,
            Dag = dag,
            StartNodeId = "agent",
            EndNodeIds = FrozenSet.Create("reviewer"),
        };
    }

    private async Task<GoalState> StartViaPipelineAsync(
        string objective,
        List<string>? constraints,
        int? tokenBudget,
        string? systemPrompt,
        CancellationToken cancellationToken) {

        if (_run.State != null && _run.State.Status == GoalStatus.Pursuing) {
            throw new InvalidOperationException(L.T(StringKey.GoalEngineAlreadyRunning));
        }

        var goalId = GenerateGoalId();
        _run.State = new GoalState {
            GoalId = goalId,
            Objective = objective,
            Status = GoalStatus.Pursuing,
            Constraints = constraints ?? [],
            TokenBudget = tokenBudget
        };

        _run.ChatHistory.Clear();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            _run.ChatHistory.AddSystemMessage(systemPrompt);
        _run.ChatHistory.AddUserMessage(objective);


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.Start,
            Objective = objective,
            Constraints = constraints ?? [],
            TokenBudget = tokenBudget,
            CancellationToken = cancellationToken,
            State = _run.State,
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
            SavedPermissionMode = _run.SavedPermissionMode,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is null) {
            return _run.State;
        }

        await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);

        _run.SavedPermissionMode = ctx.SavedPermissionMode;

        await RegisterMainAgentAsync(_run.State.GoalId, objective, tokenBudget).ConfigureAwait(false);

        if (ctx.ShouldStartEngineLoop) {
            _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineStarting),
                _run.State.GoalId, objective, tokenBudget?.ToString() ?? L.T(StringKey.GoalEngineBudgetUnlimited));

            // 自主循环必须活过启动它的回合：turn token 在回合收尾/用户 interrupt 时会被取消，
            // 链接它会让 /goal 随单轮结束而静默死亡（与 Resume 路径的独立 CTS 语义对齐）。
            // 生命周期由 Pause/Clear/MarkCompleted/MarkUnmet 与容器 Dispose 显式管理。
            _run.EngineCts = new CancellationTokenSource();
            _run.CompletionTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _run.EngineLoop = Task.Run(() => RunGoalLoopAsync(_run.EngineCts.Token));
        }

        return SnapshotOf(_run.State);
    }

    /// <summary>创建 GoalState 快照 — 避免后台 RunGoalLoopAsync 并发修改 _run.State.Status 导致调用方读到竞态值</summary>
    private static GoalState SnapshotOf(GoalState s) => new() {
        GoalId = s.GoalId, Objective = s.Objective, Status = s.Status,
        Constraints = s.Constraints, TokenBudget = s.TokenBudget, TurnBudget = s.TurnBudget,
        TokensUsed = s.TokensUsed, TurnsCompleted = s.TurnsCompleted, CreatedAt = s.CreatedAt,
        PausedAt = s.PausedAt, AchievedAt = s.AchievedAt, LastEvaluation = s.LastEvaluation,
        StagnationAlertedAt = s.StagnationAlertedAt, SessionId = s.SessionId, PersistedHistory = s.PersistedHistory,
    };

    private async Task<GoalState> StartDirectAsync(
        string objective,
        List<string>? constraints,
        int? tokenBudget,
        string? systemPrompt,
        CancellationToken cancellationToken) {

        if (_run.State != null && _run.State.Status == GoalStatus.Pursuing) {
            throw new InvalidOperationException(L.T(StringKey.GoalEngineAlreadyRunning));
        }

        var goalId = GenerateGoalId();
        _run.State = new GoalState {
            GoalId = goalId,
            Objective = objective,
            Status = GoalStatus.Pursuing,
            Constraints = constraints ?? [],
            TokenBudget = tokenBudget
        };

        _run.ChatHistory.Clear();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            _run.ChatHistory.AddSystemMessage(systemPrompt);
        _run.ChatHistory.AddUserMessage(objective);


        await SwitchToGoalPermissionModeAsync(cancellationToken).ConfigureAwait(false);

        await RegisterMainAgentAsync(_run.State.GoalId, objective, tokenBudget).ConfigureAwait(false);

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineStarting),
            _run.State.GoalId, objective, tokenBudget?.ToString() ?? L.T(StringKey.GoalEngineBudgetUnlimited));

        // 与 StartViaPipelineAsync 同理：引擎循环不链接 turn token，避免单轮取消杀死自主循环。
        _run.EngineCts = new CancellationTokenSource();
        _run.CompletionTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _run.EngineLoop = Task.Run(() => RunGoalLoopAsync(_run.EngineCts.Token));

        await PersistStateAsync(cancellationToken).ConfigureAwait(false);

        return SnapshotOf(_run.State);
    }

    /// <summary>
    /// 异步暂停目标 — 状态转为 Paused 并停止引擎循环
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task PauseAsync(CancellationToken cancellationToken = default) {
        var cmd = new PauseCmd { CancellationToken = cancellationToken };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task PauseViaPipelineAsync(CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        GoalStateTransitions.Transit(_run.State, GoalOperation.Pause);
        _run.State.PausedAt = _deps.Clock.GetUtcNow();


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.Pause,
            CancellationToken = cancellationToken,
            State = _run.State ?? new GoalState { GoalId = string.Empty, Objective = string.Empty, Status = GoalStatus.Paused },
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        if (ctx.ShouldResetHeartbeat) {
            await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        }

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEnginePaused), _run.State?.GoalId);
    }

    private async Task PauseDirectAsync(CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        GoalStateTransitions.Transit(_run.State, GoalOperation.Pause);
        _run.State.PausedAt = _deps.Clock.GetUtcNow();


        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        _deps.Logger?.LogInformation(L.T(StringKey.GoalEnginePaused), _run.State?.GoalId);
    }

    /// <summary>
    /// 异步恢复目标 — 状态转为 Pursuing 并重启引擎循环
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task ResumeAsync(CancellationToken cancellationToken = default) {
        var cmd = new ResumeCmd { CancellationToken = cancellationToken };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task ResumeViaPipelineAsync(CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Paused) return;

        GoalStateTransitions.Transit(_run.State, GoalOperation.Resume);
        _run.State.PausedAt = null;


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.Resume,
            CancellationToken = cancellationToken,
            State = _run.State ?? new GoalState { GoalId = string.Empty, Objective = string.Empty, Status = GoalStatus.Pursuing },
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        if (ctx.ShouldStartEngineLoop) {
            var continuationPrompt = ContinuationPromptBuilder.BuildContinuationPrompt(
                _run.State?.Objective ?? throw new InvalidOperationException("GoalState is not initialized."),
                _run.State.Constraints,
                _run.State.TokensUsed,
                _run.State.TokenBudget,
                _run.State.LastEvaluation?.Reason ?? L.T(StringKey.GoalEngineUserResumeReason));

            _run.ChatHistory.AddSystemMessage(continuationPrompt);

            _run.EngineCts?.Cancel();
            _run.EngineCts?.Dispose();
            _run.EngineCts = new CancellationTokenSource();
            _run.CompletionTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _run.EngineLoop = Task.Run(() => RunGoalLoopAsync(_run.EngineCts.Token));
        }

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineResumed), _run.State?.GoalId);
    }

    private async Task ResumeDirectAsync(CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Paused) return;

        GoalStateTransitions.Transit(_run.State, GoalOperation.Resume);
        _run.State.PausedAt = null;


        var continuationPrompt = ContinuationPromptBuilder.BuildContinuationPrompt(
            _run.State?.Objective ?? throw new InvalidOperationException("GoalState is not initialized."),
            _run.State.Constraints,
            _run.State.TokensUsed,
            _run.State.TokenBudget,
            _run.State.LastEvaluation?.Reason ?? L.T(StringKey.GoalEngineUserResumeReason));

        _run.ChatHistory.AddSystemMessage(continuationPrompt);

        _run.EngineCts?.Cancel();
        _run.EngineCts?.Dispose();
        _run.EngineCts = new CancellationTokenSource();
        _run.CompletionTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _run.EngineLoop = Task.Run(() => RunGoalLoopAsync(_run.EngineCts.Token));
        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineResumed), _run.State?.GoalId);
    }

    /// <summary>
    /// 异步清除目标 — 状态转为 Unmet 并停止引擎循环
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task ClearAsync(CancellationToken cancellationToken = default) {
        var cmd = new ClearCmd { CancellationToken = cancellationToken };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task ClearViaPipelineAsync(CancellationToken cancellationToken) {

        if (_run.State == null) return;

        GoalStateTransitions.Transit(_run.State, GoalOperation.Clear);
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.Clear,
            CancellationToken = cancellationToken,
            State = _run.State ?? new GoalState { GoalId = string.Empty, Objective = string.Empty, Status = GoalStatus.Unmet },
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
            SavedPermissionMode = _run.SavedPermissionMode,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        _run.SavedPermissionMode = ctx.SavedPermissionMode;

        if (ctx.ShouldCancelEngineLoop) {
            _run.EngineCts?.Cancel();
        }

        if (ctx.ShouldResetHeartbeat) {
            await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        }

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineCleared), _run.State?.GoalId);
    }

    private async Task ClearDirectAsync(CancellationToken cancellationToken) {

        if (_run.State == null) return;

        GoalStateTransitions.Transit(_run.State, GoalOperation.Clear);
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();


        _run.EngineCts?.Cancel();
        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        await RestorePermissionModeAsync(cancellationToken).ConfigureAwait(false);
        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineCleared), _run.State?.GoalId);
    }

    /// <summary>
    /// 异步重置同一目标的进度 — 状态回 Pursuing，清空轮数/Token/评估与图节点状态，并从第一步重新启动引擎循环。
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task ResetAsync(CancellationToken cancellationToken = default) {
        var cmd = new ResetCmd { CancellationToken = cancellationToken };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task ResetViaPipelineAsync(CancellationToken cancellationToken) {

        if (_run.State == null) return;

        var state = _run.State;
        GoalStateTransitions.ResetProgress(state);
        ResetGraphProgress();
        RebuildChatHistoryForReset(state);

        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.Reset,
            CancellationToken = cancellationToken,
            State = state,
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
            SavedPermissionMode = _run.SavedPermissionMode,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        _run.SavedPermissionMode = ctx.SavedPermissionMode;

        if (ctx.ShouldResetHeartbeat) {
            await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        }

        if (ctx.ShouldStartEngineLoop) {
            StartFreshEngineLoop(state);
        }

        _deps.Logger?.LogInformation("[GoalEngine] 目标进度已重置: {GoalId}", state.GoalId);
    }

    private async Task ResetDirectAsync(CancellationToken cancellationToken) {

        if (_run.State == null) return;

        var state = _run.State;
        GoalStateTransitions.ResetProgress(state);
        ResetGraphProgress();
        RebuildChatHistoryForReset(state);

        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        StartFreshEngineLoop(state);
        _deps.Logger?.LogInformation("[GoalEngine] 目标进度已重置: {GoalId}", state.GoalId);
    }

    private void RebuildChatHistoryForReset(GoalState state) {
        _run.ChatHistory.Clear();
        _run.ChatHistory.AddUserMessage(state.Objective);
    }

    /// <summary>清空图节点运行态（状态/输出/计数/时间），保留节点定义与指令。</summary>
    private void ResetGraphProgress() {
        if (_run.GoalGraph is null) return;
        foreach (var node in _run.GoalGraph.Dag.Nodes.Values) {
            var payload = node.Payload;
            payload.AgentId = null;
            payload.Status = GoalNodeStatus.Pending;
            payload.Input = null;
            payload.Output = null;
            payload.Routes = null;
            payload.ErrorMessage = null;
            payload.StartedAt = null;
            payload.CompletedAt = null;
            payload.TokensUsed = 0;
            payload.TurnsCompleted = 0;
            payload.LoopIteration = 0;
            payload.NegativeReviewCount = 0;
            payload.NegativeReviewTaskId = null;
        }
    }

    /// <summary>取消旧循环并以同一目标从第一步重启（Reset 专属；保留目标身份与预算）。</summary>
    private void StartFreshEngineLoop(GoalState state) {
        BuildDefaultGraphIfAbsent(state.Objective, state.TokenBudget);
        _run.EngineCts?.Cancel();
        _run.EngineCts?.Dispose();
        _run.EngineCts = new CancellationTokenSource();
        _run.CompletionTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _run.EngineLoop = Task.Run(() => RunGoalLoopAsync(_run.EngineCts.Token));
    }

    /// <summary>
    /// 持久化当前目标状态到 IGoalStateStore（异常不抛出，仅记录日志）。
    /// </summary>
    private async Task PersistStateAsync(CancellationToken ct) {
        if (_deps.StateStore is null || _run.State is null)
            return;
        try {
            if (_run.SessionId is not null)
                _run.State.SessionId = _run.SessionId;
            _run.State.PersistedHistory = [.. _run.ChatHistory.Select(m => new ApiMessageDocument
            {
                Role = m.Role.ToString().ToLowerInvariant(),
                Content = m.Content ?? string.Empty
            })];
            await _deps.StateStore.SaveAsync(_run.State, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[GoalEngine] 状态持久化失败: {GoalId}", _run.State.GoalId);
        }
    }

    /// <summary>
    /// 从持久化存储恢复活跃目标状态 — 进程重启后调用以恢复未完成的目标。
    /// 指定 goalId 时恢复该特定目标；未指定时恢复第一个活跃目标（单 goal 场景）。
    /// </summary>
    public async Task RehydrateAsync(CancellationToken cancellationToken = default, string? goalId = null) {
        var cmd = new RehydrateCmd { CancellationToken = cancellationToken, GoalId = goalId };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task RehydrateCoreAsync(CancellationToken cancellationToken, string? goalId) {
        if (_deps.StateStore is null || _run.SessionId is null) return;
        try {
            GoalState? target;
            if (goalId is not null) {
                target = await _deps.StateStore.LoadAsync(_run.SessionId, goalId, cancellationToken).ConfigureAwait(false);
            } else {
                var activeGoals = await _deps.StateStore.GetActiveGoalsAsync(_run.SessionId, cancellationToken).ConfigureAwait(false);
                target = activeGoals.Count > 0 ? activeGoals[0] : null;
            }

            if (target is null) return;

            var first = target;

            _run.State = first;
            _run.ChatHistory.Clear();
            if (first.PersistedHistory is not null) {
                foreach (var doc in first.PersistedHistory) {
                    var role = Enum.TryParse<MessageRole>(doc.Role, ignoreCase: true, out var r) ? r : MessageRole.User;
                    _run.ChatHistory.Add(new ApiMessage(role, doc.Content));
                }
            }

            _deps.Logger?.LogInformation("[GoalEngine] 从持久化恢复目标: {GoalId} (状态: {Status})", first.GoalId, first.Status);
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[GoalEngine] 恢复目标状态失败");
        }
    }

    /// <summary>
    /// 异步标记目标完成 — 状态转为 Achieved 并设置完成信号
    /// </summary>
    /// <param name="reason">完成原因</param>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task MarkCompletedAsync(string reason, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var cmd = new MarkCompletedCmd { Reason = reason, CancellationToken = cancellationToken };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task MarkCompletedViaPipelineAsync(string reason, CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        GoalStateTransitions.Transit(_run.State, GoalOperation.MarkCompleted);
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();
        _run.State.LastEvaluation = GoalEvaluationResult.Completed(reason);


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.MarkCompleted,
            Reason = reason,
            CancellationToken = cancellationToken,
            State = _run.State ?? new GoalState { GoalId = string.Empty, Objective = string.Empty, Status = GoalStatus.Achieved },
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
            SavedPermissionMode = _run.SavedPermissionMode,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        _run.SavedPermissionMode = ctx.SavedPermissionMode;

        if (ctx.ShouldCancelEngineLoop) {
            _run.EngineCts?.Cancel();
        }

        if (ctx.ShouldResetHeartbeat) {
            await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        }

        if (ctx.ShouldSignalCompletion) {
            _run.CompletionTcs?.TrySetResult();
        }

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineCompletedByModel), _run.State?.GoalId, reason);
    }

    private async Task MarkCompletedDirectAsync(string reason, CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        GoalStateTransitions.Transit(_run.State, GoalOperation.MarkCompleted);
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();
        _run.State.LastEvaluation = GoalEvaluationResult.Completed(reason);


        _run.EngineCts?.Cancel();
        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        await RestorePermissionModeAsync(cancellationToken).ConfigureAwait(false);
        _run.CompletionTcs?.TrySetResult();
        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineCompletedByModel), _run.State?.GoalId, reason);
    }

    /// <summary>
    /// 异步标记目标未完成 — 状态转为 Unmet 并设置完成信号
    /// </summary>
    /// <param name="reason">未完成原因</param>
    /// <param name="cancellationToken">取消令牌</param>
    public async Task MarkUnmetAsync(string reason, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var cmd = new MarkUnmetCmd { Reason = reason, CancellationToken = cancellationToken };
        await _commandChannel.Writer.WriteAsync(cmd, cancellationToken).ConfigureAwait(false);
        await cmd.Reply.Task.ConfigureAwait(false);
    }

    private async Task MarkUnmetViaPipelineAsync(string reason, CancellationToken cancellationToken) {

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        GoalStateTransitions.Transit(_run.State, GoalOperation.MarkUnmet);
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();
        _run.State.LastEvaluation = GoalEvaluationResult.NotCompleted(reason);


        var ctx = new GoalLifecycleContext {
            Operation = GoalOperation.MarkUnmet,
            Reason = reason,
            CancellationToken = cancellationToken,
            State = _run.State ?? new GoalState { GoalId = string.Empty, Objective = string.Empty, Status = GoalStatus.Unmet },
            ChatHistory = _run.ChatHistory,
            Heartbeat = _deps.Heartbeat,
            PermissionManager = _deps.PermissionManager,
            SavedPermissionMode = _run.SavedPermissionMode,
        };

        var pipeline = _deps.LifecyclePipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, cancellationToken).ConfigureAwait(false);
        }

        _run.SavedPermissionMode = ctx.SavedPermissionMode;

        if (ctx.ShouldCancelEngineLoop) {
            _run.EngineCts?.Cancel();
        }

        if (ctx.ShouldResetHeartbeat) {
            await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        }

        if (ctx.ShouldSignalCompletion) {
            _run.CompletionTcs?.TrySetResult();
        }

        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineUnmetByModel), _run.State?.GoalId, reason);
    }

    private async Task MarkUnmetDirectAsync(string reason, CancellationToken cancellationToken) {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (_run.State == null || _run.State.Status != GoalStatus.Pursuing) return;

        GoalStateTransitions.Transit(_run.State, GoalOperation.MarkUnmet);
        _run.State.AchievedAt = _deps.Clock.GetUtcNow();
        _run.State.LastEvaluation = GoalEvaluationResult.NotCompleted(reason);


        _run.EngineCts?.Cancel();
        await _deps.Heartbeat.ResetAsync().ConfigureAwait(false);
        await RestorePermissionModeAsync(cancellationToken).ConfigureAwait(false);
        _run.CompletionTcs?.TrySetResult();
        _deps.Logger?.LogInformation(L.T(StringKey.GoalEngineUnmetByModel), _run.State?.GoalId, reason);
    }
}
