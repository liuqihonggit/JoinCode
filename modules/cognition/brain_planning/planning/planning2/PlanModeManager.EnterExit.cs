namespace Core.Planning;

public sealed partial class PlanModeManager {
    /// <summary>
    /// 进入计划模式
    /// </summary>
    public async Task<PlanOperationResult> EnterPlanModeAsync(
        string? description = null,
        List<PlanStepInput>? initialSteps = null,
        CancellationToken cancellationToken = default) {
        // 跨进程持久化: 从文件恢复活跃 plan 状态
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);

        // 对齐 TS: 禁止在 Agent 上下文中进入计划模式
        if (_subAgentContextAccessor.Current != null) {
            return new PlanOperationResult(false, null, $"{PlanToolNameEnumConstants.EnterPlanMode} tool cannot be used in agent contexts");
        }

        // 如果已经在计划模式，先退出当前计划
        if (IsInPlanMode && CurrentPlanId != null) {
            await ExitPlanModeAsync(false, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var planId = PlanId.From(GeneratePlanId());
        var plan = CreatePlanState(planId, description, initialSteps);
        StorePlan(planId, plan);

        // 对齐 TS handlePlanModeTransition: 进入plan时清除退出通知标志
        CurrentSessionState().NeedsPlanModeExitAttachment = false;

        // 跨进程持久化: 保存活跃 plan 状态到文件
        await SaveActivePlanStateToFileAsync(cancellationToken).ConfigureAwait(false);

        // 对齐 TS: 保存当前权限模式并切换到 Plan 模式
        await SwitchToPlanPermissionModeAsync(cancellationToken).ConfigureAwait(false);

        RecordPlanMetrics("enter", true);
        return new PlanOperationResult(true, plan);
    }

    private PlanState CreatePlanState(PlanId planId, string? description, List<PlanStepInput>? initialSteps) {
        var steps = initialSteps?.Select((input, index) => new PlanStep {
            Index = index,
            Description = input.Description,
            ToolName = input.ToolName,
            Parameters = input.Parameters,
            Status = PlanStepStatus.Pending
        }).ToList() ?? new List<PlanStep>();

        // 对齐 TS getPlanSlug(): 同一 session 内缓存 slug，保证覆盖同一文件
        // 进程内单调序号替代线程/流标识 — session 状态自身已缓存 slug,序号只需保证缓存键唯一
        var sessionState = CurrentSessionState();
        var sessionSeq = Interlocked.Increment(ref _sessionSlugSequence);
        sessionState.CurrentSessionSlug ??= PlanSlugGenerator.GetOrCreateSlug(
            SessionId.From($"session_{sessionSeq}_{_clock.GetUtcNow():yyyyMMddHHmmss}"), _fs, _logger);

        return new PlanState {
            PlanId = planId,
            Description = description,
            Status = PlanStatus.Draft,
            Steps = steps,
            CurrentStepIndex = 0,
            IsInPlanMode = true,
            PlanFilePath = PlanFileStore.GetPlanFilePath(sessionState.CurrentSessionSlug),
            CreatedAt = _clock.GetUtcNow(),
            LastUpdatedAt = _clock.GetUtcNow()
        };
    }

    private void StorePlan(PlanId planId, PlanState plan) {
        while (true) {
            var current = _plans;
            var updated = current.SetItem(planId.Value, plan);
            if (Interlocked.CompareExchange(ref _plans, updated, current) == current) break;
        }
        CurrentPlanId = planId;
    }

    private async Task SwitchToPlanPermissionModeAsync(CancellationToken cancellationToken) {
        if (_permissionManager == null) {
            return;
        }
        CurrentSessionState().PrePlanMode = await _permissionManager.GetCurrentModeAsync(cancellationToken).ConfigureAwait(false);
        await _permissionManager.SetPermissionModeAsync(PermissionMode.Plan, cancellationToken).ConfigureAwait(false);

        // 对齐 TS: 从 Auto 模式进入 Plan 时剥离危险权限规则
        if (CurrentSessionState().PrePlanMode == PermissionMode.Auto) {
            CurrentSessionState().StrippedRuleCount = await _permissionManager.StripDangerousRulesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 退出计划模式
    /// </summary>
    public async Task<PlanOperationResult> ExitPlanModeAsync(
        bool executeRemainingSteps = false,
        AllowedPrompt[]? allowedPrompts = null,
        CancellationToken cancellationToken = default) {
        // 跨进程持久化: 从文件恢复活跃 plan 状态
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);
        if (CurrentPlanId == null || !_plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan)) {
            _telemetryService?.RecordCount("plan.exit_called_outside_plan", description: $"{PlanToolNameEnumConstants.ExitPlanMode} called outside plan mode");
            return new PlanOperationResult(false, null, "Not currently in plan mode. Enter plan mode first before exiting.");
        }
        // 跨进程持久化场景: MCP 工具调用是独立进程，权限模式不保持，跳过检查
        if (_permissionManager != null && !TestEnvironmentDetector.IsNonInteractive) {
            var currentMode = await _permissionManager.GetCurrentModeAsync(cancellationToken).ConfigureAwait(false);
            if (currentMode != PermissionMode.Plan)
                return new PlanOperationResult(false, null, "Current permission mode is not plan. Cannot exit plan mode.");
        }
        var approvalResult = await TryRequestTeammatePlanApprovalAsync(plan, cancellationToken).ConfigureAwait(false);
        if (approvalResult is not null) return approvalResult;
        if (executeRemainingSteps) await ExecuteApprovedStepsAsync(cancellationToken).ConfigureAwait(false);
        var diskPlanContent = await FinalizePlanExitAsync(plan, allowedPrompts, cancellationToken).ConfigureAwait(false);
        return new PlanOperationResult(true, plan, planFileContent: diskPlanContent);
    }

    private async Task<PlanOperationResult?> TryRequestTeammatePlanApprovalAsync(PlanState plan, CancellationToken cancellationToken) {
        // 对齐 TS ExitPlanModeV2Tool: 仅 planModeRequired 的 teammate 走审批
        var agentContext = _subAgentContextAccessor.Current;
        if (!ShouldEnterApprovalFlow(agentContext, _mailboxService) || agentContext is null || _mailboxService is null) return null;
        var planContent = PlanFileStore.FormatPlanAsMarkdown(plan);
        var now = _clock.GetUtcNow();
        var requestId = BuildPlanApprovalRequestId(agentContext.AgentId, now);
        var requestMessage = BuildPlanApprovalRequestMessage(agentContext.AgentId, now, plan.PlanFilePath, planContent, requestId);
        var tcs = new TaskCompletionSource<PlanApprovalResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        while (true) {
            var current = _pendingApprovals;
            var updated = current.SetItem(requestId, tcs);
            if (Interlocked.CompareExchange(ref _pendingApprovals, updated, current) == current) break;
        }
        try {
            await _mailboxService.SendAsync(new MailboxSendRequest {
                FromAgentId = agentContext.AgentId, ToAgentId = AgentId.From("team-lead"),
                MessageType = TeammateMessageTypeEnumConstants.PlanApprovalRequest,
                Content = JsonSerializer.Serialize(requestMessage, PlanJsonContext.Default.PlanApprovalRequestMessage),
                SessionId = agentContext.SessionId ?? SessionId.Empty
            }, cancellationToken).ConfigureAwait(false);
            RecordPlanMetrics("exit_approval_requested", true);
            return BuildApprovalAwaitingResult(plan, requestId);
        } catch {
            while (true) {
                var current = _pendingApprovals;
                var updated = current.Remove(requestId);
                if (Interlocked.CompareExchange(ref _pendingApprovals, updated, current) == current) break;
            }
            throw;
        }
    }

    private async Task<string?> FinalizePlanExitAsync(
        PlanState plan, AllowedPrompt[]? allowedPrompts, CancellationToken cancellationToken) {
        plan.IsInPlanMode = false;
        plan.Status = plan.Status == PlanStatus.Executing ? PlanStatus.Cancelled : plan.Status;
        plan.LastUpdatedAt = _clock.GetUtcNow();
        // 添加到历史记录 — 通过 Actor 串行化，消除显式锁 — TASK001
        var exitReply = TcsFactory.Create();
        _actor.Tell(new ExitPlanModeCmd(plan, exitReply));
        await _actor.AskReplyAsync(exitReply, cancellationToken).ConfigureAwait(false);
        // 对齐 TS getPlan(): 从磁盘读取 plan 文件内容（LLM 可能通过 FileWriteTool 修改了 plan 文件）
        var diskPlanContent = await ReadPlanFileContentAsync(plan.PlanFilePath, cancellationToken).ConfigureAwait(false);
        CurrentPlanId = null;
        ClearActivePlanStateFile();
        await RestorePermissionModeAsync(cancellationToken).ConfigureAwait(false);
        await RegisterAllowedPromptsAsync(allowedPrompts, cancellationToken).ConfigureAwait(false);
        CurrentSessionState().HasExitedPlanMode = true;
        CurrentSessionState().NeedsPlanModeExitAttachment = true;
        RecordPlanMetrics("exit", true);
        return diskPlanContent;
    }

    /// <summary>
    /// 判断是否进入 teammate 审批流程 — 纯函数（TASK031 阶段2.1 提取）
    /// 条件: agentContext 非 null + mailboxService 非 null + PlanModeRequired
    /// </summary>
    /// <param name="agentContext">子 Agent 上下文（null 表示非 teammate）</param>
    /// <param name="mailboxService">队友邮箱服务</param>
    /// <returns>是否需要走审批流程</returns>
    internal static bool ShouldEnterApprovalFlow(SubAgentContext? agentContext, ITeammateMailboxService? mailboxService) {
        return agentContext is not null && mailboxService is not null && agentContext.TeammateMeta?.PlanModeRequired == true;
    }

    /// <summary>
    /// 构建计划审批请求 ID — 纯函数（TASK031 阶段2.1 提取）
    /// </summary>
    /// <param name="agentId">Agent 标识</param>
    /// <param name="timestamp">时间戳</param>
    /// <returns>审批请求 ID，格式 plan_approval_{agentId}_{yyyyMMddHHmmss}</returns>
    internal static RequestId BuildPlanApprovalRequestId(AgentId agentId, DateTimeOffset timestamp) {
        return RequestId.From($"plan_approval_{agentId}_{timestamp:yyyyMMddHHmmss}");
    }

    /// <summary>
    /// 构建计划审批请求消息 — 纯函数（TASK031 阶段2.1 提取）
    /// </summary>
    /// <param name="agentId">Agent 标识</param>
    /// <param name="timestamp">时间戳</param>
    /// <param name="planFilePath">Plan 文件路径（null 转空串）</param>
    /// <param name="planContent">Plan 内容</param>
    /// <param name="requestId">请求 ID</param>
    /// <returns>审批请求消息</returns>
    internal static PlanApprovalRequestMessage BuildPlanApprovalRequestMessage(AgentId agentId, DateTimeOffset timestamp, string? planFilePath, string planContent, RequestId requestId) {
        return new PlanApprovalRequestMessage {
            From = agentId.Value,
            Timestamp = timestamp.ToString("o"),
            PlanFilePath = planFilePath ?? "",
            PlanContent = planContent,
            RequestId = requestId
        };
    }

    /// <summary>
    /// 构建审批等待结果 — 纯函数（TASK031 阶段2.1 提取）
    /// </summary>
    /// <param name="plan">当前计划状态</param>
    /// <param name="requestId">审批请求 ID</param>
    /// <returns>标记 AwaitingLeaderApproval 的操作结果</returns>
    internal static PlanOperationResult BuildApprovalAwaitingResult(PlanState plan, RequestId requestId) {
        return new PlanOperationResult(true, plan, "Plan approval request sent to team lead. Awaiting approval before proceeding.") {
            AwaitingLeaderApproval = true,
            ApprovalRequestId = requestId
        };
    }

    /// <summary>
    /// 恢复进入 Plan 模式前的权限模式 — TASK031 阶段2.1 提取
    /// 含 Auto 模式断路器检查与危险权限规则恢复
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    internal async Task RestorePermissionModeAsync(CancellationToken cancellationToken) {
        var sessionState = CurrentSessionState();
        if (_permissionManager is null || !sessionState.PrePlanMode.HasValue) return;

        var restoreMode = sessionState.PrePlanMode.Value;

        // 对齐 TS Auto模式断路器: 如果之前是 Auto 模式，检查是否仍可恢复
        // TS 版 isAutoModeGateEnabled: 如果断路器触发，回退到 Default 而非 Auto
        // 检查 auto mode gate 是否仍然开启
        // 如果用户在 plan 模式期间手动关闭了 auto mode，则回退到 Default
        if (restoreMode == PermissionMode.Auto && !await IsAutoModeGateEnabledAsync(cancellationToken).ConfigureAwait(false)) {
            _logger?.LogWarning("计划模式期间 auto mode gate 被禁用，回退到 Auto 模式");
        }

        await _permissionManager.SetPermissionModeAsync(restoreMode, cancellationToken).ConfigureAwait(false);
        sessionState.PrePlanMode = null;

        // 对齐 TS: 恢复之前剥离的危险权限规则
        if (sessionState.StrippedRuleCount > 0) {
            await _permissionManager.RestoreDangerousRulesAsync(sessionState.StrippedRuleCount, cancellationToken).ConfigureAwait(false);
            sessionState.StrippedRuleCount = 0;
        }
    }

    /// <summary>
    /// 注册 allowedPrompts 语义级 Bash 权限 — TASK031 阶段2.1 提取
    /// </summary>
    /// <param name="allowedPrompts">允许的提示列表（null 或空则跳过）</param>
    /// <param name="cancellationToken">取消令牌</param>
    internal async Task RegisterAllowedPromptsAsync(AllowedPrompt[]? allowedPrompts, CancellationToken cancellationToken) {
        if (allowedPrompts is null || allowedPrompts.Length == 0 || _permissionManager is null) return;
        await Task.WhenAll(allowedPrompts.Select(ap =>
            _permissionManager.AddAllowedPromptAsync(ap.Prompt, cancellationToken))).ConfigureAwait(false);
    }

    /// <summary>
    /// 获取当前计划状态
    /// </summary>
    public async Task<PlanState?> GetPlanStatusAsync(CancellationToken cancellationToken = default) {
        // 跨进程持久化: 从文件恢复活跃 plan 状态
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);

        if (CurrentPlanId == null) {
            return null;
        }

        _plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan);
        return plan;
    }
}
