namespace Core.Planning;

public sealed partial class PlanModeManager {

    /// <summary>
    /// 添加计划步骤
    /// </summary>
    public async Task<PlanOperationResult> AddStepAsync(
        string description,
        string? toolName = null,
        Dictionary<string, JsonElement>? parameters = null,
        bool isCriticalNode = false,
        CancellationToken cancellationToken = default) {
        // 跨进程持久化: 从文件恢复活跃 plan 状态
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);

        if (CurrentPlanId == null || !_plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan)) {
            return new PlanOperationResult(false, null, "当前不在计划模式中");
        }

        var step = new PlanStep {
            Index = plan.Steps.Count,
            Description = description,
            ToolName = toolName,
            Parameters = parameters,
            Status = PlanStepStatus.Pending,
            IsCriticalNode = isCriticalNode
        };

        plan.Steps.Add(step);
        plan.LastUpdatedAt = _clock.GetUtcNow();

        // 跨进程持久化: 保存修改到文件
        await SaveActivePlanStateToFileAsync(cancellationToken).ConfigureAwait(false);

        return new PlanOperationResult(true, plan);
    }

    /// <summary>
    /// 批准执行步骤
    /// </summary>
    public async Task<PlanOperationResult> ApproveStepAsync(
        int stepIndex,
        CancellationToken cancellationToken = default) {
        // 跨进程持久化: 从文件恢复活跃 plan 状态
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);

        if (CurrentPlanId == null || !_plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan)) {
            return new PlanOperationResult(false, null, "当前不在计划模式中");
        }

        if (stepIndex < 0 || stepIndex >= plan.Steps.Count) {
            return new PlanOperationResult(false, plan, $"步骤索引 {stepIndex} 无效");
        }

        var step = plan.Steps[stepIndex];
        if (step.Status != PlanStepStatus.Pending && step.Status != PlanStepStatus.Rejected) {
            return new PlanOperationResult(false, plan, $"步骤 {stepIndex} 状态为 {step.Status}，无法批准");
        }

        step.Status = PlanStepStatus.Approved;
        step.RejectionReason = null;
        plan.LastUpdatedAt = _clock.GetUtcNow();

        // 跨进程持久化: 保存修改到文件
        await SaveActivePlanStateToFileAsync(cancellationToken).ConfigureAwait(false);

        return new PlanOperationResult(true, plan);
    }

    /// <summary>
    /// 拒绝执行步骤
    /// </summary>
    public async Task<PlanOperationResult> RejectStepAsync(
        int stepIndex,
        string? reason = null,
        CancellationToken cancellationToken = default) {
        // 跨进程持久化: 从文件恢复活跃 plan 状态
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);

        if (CurrentPlanId == null || !_plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan)) {
            return new PlanOperationResult(false, null, "当前不在计划模式中");
        }

        if (stepIndex < 0 || stepIndex >= plan.Steps.Count) {
            return new PlanOperationResult(false, plan, $"步骤索引 {stepIndex} 无效");
        }

        var step = plan.Steps[stepIndex];
        if (step.Status == PlanStepStatus.Completed || step.Status == PlanStepStatus.Executing) {
            return new PlanOperationResult(false, plan, $"步骤 {stepIndex} 已在执行或完成，无法拒绝");
        }

        step.Status = PlanStepStatus.Rejected;
        step.RejectionReason = reason;
        plan.LastUpdatedAt = _clock.GetUtcNow();

        // 跨进程持久化: 保存修改到文件
        await SaveActivePlanStateToFileAsync(cancellationToken).ConfigureAwait(false);

        return new PlanOperationResult(true, plan);
    }

    /// <summary>
    /// 执行已批准的步骤
    /// </summary>
    public async Task<PlanOperationResult> ExecuteApprovedStepsAsync(CancellationToken cancellationToken = default) {
        // 跨进程持久化: 从文件恢复活跃 plan 状态
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);

        if (CurrentPlanId == null || !_plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan)) {
            return new PlanOperationResult(false, null, "当前不在计划模式中");
        }

        plan.Status = PlanStatus.Executing;
        var results = new List<string>();

        for (var i = plan.CurrentStepIndex; i < plan.Steps.Count; i++) {
            var step = plan.Steps[i];

            if (step.Status == PlanStepStatus.Approved) {
                var errorMessage = ExecuteSingleStep(step, i, results);
                if (errorMessage is not null) {
                    plan.Status = PlanStatus.Failed;
                    plan.LastUpdatedAt = _clock.GetUtcNow();

                    // 跨进程持久化: 保存修改到文件
                    await SaveActivePlanStateToFileAsync(cancellationToken).ConfigureAwait(false);

                    return new PlanOperationResult(false, plan, $"步骤 {i} 执行失败", string.Join("\n", results));
                }
            } else if (step.Status == PlanStepStatus.Pending) {
                // 遇到未批准的步骤，停止执行
                break;
            }

            plan.CurrentStepIndex = i + 1;
        }

        // 检查是否所有步骤都已完成
        if (plan.Steps.All(s => s.IsCompleted || s.Status == PlanStepStatus.Rejected || s.Status == PlanStepStatus.Skipped)) {
            plan.Status = PlanStatus.Completed;
            plan.CompletedAt = _clock.GetUtcNow();
        }

        plan.LastUpdatedAt = _clock.GetUtcNow();

        // 跨进程持久化: 保存修改到文件
        await SaveActivePlanStateToFileAsync(cancellationToken).ConfigureAwait(false);

        return new PlanOperationResult(true, plan, executionResult: string.Join("\n", results));
    }

    private string? ExecuteSingleStep(PlanStep step, int index, List<string> results) {
        step.Status = PlanStepStatus.Executing;
        var startTime = _clock.GetUtcNow();

        try {
            // 模拟执行步骤（实际实现中这里会调用相应的工具）
            var result = ExecuteStep(step);

            step.Status = PlanStepStatus.Completed;
            step.ExecutionResult = result;
            step.CompletedAt = _clock.GetUtcNow();
            step.ExecutionTimeMs = (long)(_clock.GetUtcNow() - startTime).TotalMilliseconds;

            results.Add($"步骤 {index}: 成功 - {result}");
            return null;
        } catch (Exception ex) {
            step.Status = PlanStepStatus.Failed;
            step.ExecutionResult = $"错误: {ex.Message}";
            results.Add($"步骤 {index}: 失败 - {ex.Message}");
            return ex.Message;
        }
    }

    /// <summary>
    /// 修改步骤
    /// </summary>
    public async Task<PlanOperationResult> ModifyStepAsync(
        int stepIndex,
        string? newDescription = null,
        string? newToolName = null,
        Dictionary<string, JsonElement>? newParameters = null,
        CancellationToken cancellationToken = default) {
        // 跨进程持久化: 从文件恢复活跃 plan 状态
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);

        if (CurrentPlanId == null || !_plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan)) {
            return new PlanOperationResult(false, null, "当前不在计划模式中");
        }

        if (stepIndex < 0 || stepIndex >= plan.Steps.Count) {
            return new PlanOperationResult(false, plan, $"步骤索引 {stepIndex} 无效");
        }

        var step = plan.Steps[stepIndex];
        if (step.Status == PlanStepStatus.Completed || step.Status == PlanStepStatus.Executing) {
            return new PlanOperationResult(false, plan, $"步骤 {stepIndex} 已在执行或完成，无法修改");
        }

        if (newDescription != null) {
            step.Description = newDescription;
        }
        if (newToolName != null) {
            step.ToolName = newToolName;
        }
        if (newParameters != null) {
            step.Parameters = newParameters;
        }

        // 如果步骤已被拒绝，重置为待审批状态
        if (step.Status == PlanStepStatus.Rejected) {
            step.Status = PlanStepStatus.Pending;
            step.RejectionReason = null;
        }

        plan.LastUpdatedAt = _clock.GetUtcNow();

        // 跨进程持久化: 保存修改到文件
        await SaveActivePlanStateToFileAsync(cancellationToken).ConfigureAwait(false);

        return new PlanOperationResult(true, plan);
    }

    /// <summary>
    /// 删除步骤
    /// </summary>
    public async Task<PlanOperationResult> RemoveStepAsync(
        int stepIndex,
        CancellationToken cancellationToken = default) {
        // 跨进程持久化: 从文件恢复活跃 plan 状态
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);

        if (CurrentPlanId == null || !_plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan)) {
            return new PlanOperationResult(false, null, "当前不在计划模式中");
        }

        if (stepIndex < 0 || stepIndex >= plan.Steps.Count) {
            return new PlanOperationResult(false, plan, $"步骤索引 {stepIndex} 无效");
        }

        var step = plan.Steps[stepIndex];
        if (step.Status == PlanStepStatus.Completed || step.Status == PlanStepStatus.Executing) {
            return new PlanOperationResult(false, plan, $"步骤 {stepIndex} 已在执行或完成，无法删除");
        }

        plan.Steps.RemoveAt(stepIndex);

        // 重新索引
        for (var i = 0; i < plan.Steps.Count; i++) {
            plan.Steps[i] = plan.Steps[i] with { Index = i };
        }

        // 调整当前步骤索引
        if (plan.CurrentStepIndex > stepIndex) {
            plan.CurrentStepIndex--;
        }

        plan.LastUpdatedAt = _clock.GetUtcNow();

        // 跨进程持久化: 保存修改到文件
        await SaveActivePlanStateToFileAsync(cancellationToken).ConfigureAwait(false);

        return new PlanOperationResult(true, plan);
    }

    /// <summary>
    /// 重新排序步骤
    /// </summary>
    public async Task<PlanOperationResult> ReorderStepsAsync(
        List<int> newOrder,
        CancellationToken cancellationToken = default) {
        // 跨进程持久化: 从文件恢复活跃 plan 状态
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);

        if (CurrentPlanId == null || !_plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan)) {
            return new PlanOperationResult(false, null, "当前不在计划模式中");
        }

        if (newOrder.Count != plan.Steps.Count) {
            return new PlanOperationResult(false, plan, "新顺序列表长度与步骤数不匹配");
        }

        // 检查是否有步骤正在执行或已完成
        if (plan.Steps.Any(s => s.Status == PlanStepStatus.Executing || s.Status == PlanStepStatus.Completed)) {
            return new PlanOperationResult(false, plan, "有步骤正在执行或已完成，无法重新排序");
        }

        var reorderedSteps = newOrder.Select((oldIndex, newIndex) => {
            var step = plan.Steps[oldIndex];
            return step with { Index = newIndex };
        }).ToList();

        plan.Steps.Clear();
        plan.Steps.AddRange(reorderedSteps);
        plan.CurrentStepIndex = 0;
        plan.LastUpdatedAt = _clock.GetUtcNow();

        // 跨进程持久化: 保存修改到文件
        await SaveActivePlanStateToFileAsync(cancellationToken).ConfigureAwait(false);

        return new PlanOperationResult(true, plan);
    }

    /// <summary>
    /// 记录步骤执行失败 — 递增 ConsecutiveFailures 并持久化，供自动重排机制判定。
    /// </summary>
    public async Task<PlanOperationResult> RecordStepFailureAsync(
        int stepIndex,
        CancellationToken cancellationToken = default) {
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);

        if (CurrentPlanId == null || !_plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan))
            return new PlanOperationResult(false, null, "当前不在计划模式中");

        if (stepIndex < 0 || stepIndex >= plan.Steps.Count)
            return new PlanOperationResult(false, plan, "步骤索引超出范围");

        plan.Steps[stepIndex] = plan.Steps[stepIndex] with { ConsecutiveFailures = plan.Steps[stepIndex].ConsecutiveFailures + 1 };
        plan.LastUpdatedAt = _clock.GetUtcNow();

        await SaveActivePlanStateToFileAsync(cancellationToken).ConfigureAwait(false);

        return new PlanOperationResult(true, plan);
    }

    /// <summary>
    /// 任务重排自动机制 — 检测连续失败 N 次的非关键节点步骤，自动后置到队列尾部。
    /// 鱼骨图重要节点（IsCriticalNode=true）不参与重排。
    /// </summary>
    public async Task<PlanAutoReorderResult> AutoReorderOnFailureAsync(
        int failureThreshold = 3,
        CancellationToken cancellationToken = default) {
        await LoadActivePlanStateFromFileAsync(cancellationToken).ConfigureAwait(false);

        if (CurrentPlanId == null || !_plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan))
            return new PlanAutoReorderResult(false, message: "当前不在计划模式中");

        var failedSteps = plan.Steps
            .Where(s => s.ConsecutiveFailures >= failureThreshold
                     && !s.IsCriticalNode
                     && s.Status != PlanStepStatus.Completed)
            .ToList();

        if (failedSteps.Count == 0)
            return new PlanAutoReorderResult(false, planState: plan);

        var postponedIds = new HashSet<int>(failedSteps.Select(s => s.Index));
        var keptSteps = plan.Steps.Where(s => !postponedIds.Contains(s.Index)).ToList();
        var reorderedSteps = keptSteps.Concat(failedSteps)
            .Select((s, newIndex) => s with { Index = newIndex })
            .ToList();

        plan.Steps.Clear();
        plan.Steps.AddRange(reorderedSteps);
        plan.LastUpdatedAt = _clock.GetUtcNow();

        await SaveActivePlanStateToFileAsync(cancellationToken).ConfigureAwait(false);

        var postponedDescs = failedSteps.Select(s => s.Description).ToList();
        var nextStep = keptSteps.FirstOrDefault()?.Description;
        var msg = nextStep is not null
            ? $"任务 {string.Join("、", postponedDescs)} 因连续失败已后置，先推进任务 {nextStep}"
            : $"任务 {string.Join("、", postponedDescs)} 因连续失败已后置";

        return new PlanAutoReorderResult(true, postponedDescs, msg, plan);
    }

    /// <summary>
    /// 获取所有计划历史
    /// </summary>
    public async Task<List<PlanState>> GetPlanHistoryAsync(
        int limit = 10,
        CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<List<PlanState>>();
        _actor.Tell(new GetPlanHistoryCmd(limit, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _actor.DisposeAsync().ConfigureAwait(false);
    }

    private string GeneratePlanId() {
        var counter = Interlocked.Increment(ref _planCounter);
        return $"plan_{counter:D4}_{_clock.GetUtcNow():yyyyMMddHHmmss}";
    }

    /// <summary>
    /// 对齐 TS isAutoModeGateEnabled: 检查 auto mode gate 是否仍然开启
    /// 默认返回 true，可通过环境变量 JCC_AUTO_MODE_GATE_ENABLED 控制
    /// </summary>
    private Task<bool> IsAutoModeGateEnabledAsync(CancellationToken cancellationToken = default) {
        // 检查环境变量或配置，默认 auto mode gate 是开启的
        var envValue = Environment.GetEnvironmentVariable(JccEnvVar.AutoModeGateEnabled.ToValue());
        var enabled = !string.Equals(envValue, "false", StringComparison.OrdinalIgnoreCase) &&
                      !string.Equals(envValue, "0", StringComparison.OrdinalIgnoreCase);
        return Task.FromResult(enabled);
    }

    private void RecordPlanMetrics(string operation, bool isSuccess)
        => ToolTelemetryHelper.RecordToolCount(_telemetryService, "plan.mode.count", operation, isSuccess, "Plan mode operation count");

    private string ExecuteStep(PlanStep step) {
        // 实际实现中，这里会根据 ToolName 和 Parameters 调用相应的工具
        // 目前返回模拟结果
        if (!string.IsNullOrEmpty(step.ToolName)) {
            return $"执行工具 {step.ToolName} 成功";
        }
        return "步骤执行成功";
    }

    /// <summary>
    /// 从磁盘读取 plan 文件内容 — 对齐 TS getPlan()
    /// LLM 可能通过 FileWriteTool 修改了 plan 文件，读取最新内容
    /// </summary>
    private async Task<string?> ReadPlanFileContentAsync(string? planFilePath, CancellationToken cancellationToken) {
        if (string.IsNullOrEmpty(planFilePath) || !_fs.FileExists(planFilePath))
            return null;

        try {
            return await _fs.ReadAllTextAsync(planFilePath, cancellationToken).ConfigureAwait(false);
        } catch {
            return null;
        }
    }

    /// <summary>
    /// 对齐 TS cleanupOldPlanFiles(): 清理超过指定天数的旧 plan 文件
    /// 默认清理 30 天前的文件，对齐 TS cleanupPeriodDays
    /// </summary>
    public int CleanupOldPlanFiles(int maxAgeDays = 30)
        => _fileStore.CleanupOldFiles(maxAgeDays);

    /// <summary>
    /// 对齐 TS clearPlanSlug(): 清除当前 session 的 slug 缓存
    /// </summary>
    public void ClearPlanSlug() {
        CurrentSessionState().CurrentSessionSlug = null;
    }

    /// <summary>
    /// 从文件加载活跃 plan 状态 — 跨进程恢复 _plans 字典和 CurrentPlanId
    /// </summary>
    private async Task LoadActivePlanStateFromFileAsync(CancellationToken cancellationToken) {
        var state = await _fileStore.LoadActivePlanStateAsync(cancellationToken).ConfigureAwait(false);
        if (state?.Plan is not null && state.CurrentPlanId is not null) {
            while (true) {
                var current = _plans;
                var updated = current.SetItem(state.CurrentPlanId.Value.Value, state.Plan);
                if (Interlocked.CompareExchange(ref _plans, updated, current) == current) break;
            }
            var sessionState = CurrentSessionState();
            sessionState.CurrentPlanId = state.CurrentPlanId;
            if (state.CurrentSessionSlug is not null)
                sessionState.CurrentSessionSlug = state.CurrentSessionSlug;
        }
    }

    /// <summary>
    /// 保存活跃 plan 状态到文件 — 供下一个进程读取
    /// </summary>
    private async Task SaveActivePlanStateToFileAsync(CancellationToken cancellationToken) {
        var planId = CurrentPlanId;
        if (planId is null || !_plans.TryGetValue(planId.Value.Value, out var plan)) return;

        await _fileStore.SaveActivePlanStateAsync(planId.Value, CurrentSessionState().CurrentSessionSlug, plan, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 清除活跃 plan 状态文件 — 退出 plan 模式后调用
    /// </summary>
    private void ClearActivePlanStateFile()
        => _fileStore.ClearActivePlanStateFile();

    /// <summary>
    /// 处理审批响应 — 对齐 TS handlePlanApprovalResponse
    /// Leader 审批后，teammate 的 mailbox poller 调用此方法恢复权限模式
    /// </summary>
    public async Task HandlePlanApprovalResponseAsync(PlanApprovalResponseMessage response, CancellationToken cancellationToken = default) {
        // 查找匹配的等待请求
        TaskCompletionSource<PlanApprovalResponseMessage>? tcs = null;
        while (true) {
            var current = _pendingApprovals;
            if (!current.TryGetValue(response.RequestId, out tcs)) break;
            var updated = current.Remove(response.RequestId);
            if (Interlocked.CompareExchange(ref _pendingApprovals, updated, current) == current) break;
        }

        if (tcs is null) {
            _telemetryService?.RecordCount("plan.approval.orphan_response", [], "count", "Plan approval response without pending request");
            return;
        }

        // 安全校验 — 对齐 TS: 仅接受来自 team-lead 的审批响应
        if (!string.Equals(response.From, "team-lead", StringComparison.OrdinalIgnoreCase)) {
            tcs.TrySetException(new InvalidOperationException($"Plan approval response from unauthorized source: {response.From}"));
            return;
        }

        if (response.Approved) {
            // 恢复权限模式 — 对齐 TS applyPermissionUpdate
            if (_permissionManager is not null && !string.IsNullOrEmpty(response.PermissionMode) &&
                PermissionModeExtensions.FromValue(response.PermissionMode) is { } mode) {
                await _permissionManager.SetPermissionModeAsync(mode, cancellationToken).ConfigureAwait(false);
            }

            // 恢复之前剥离的危险权限规则
            if (_permissionManager is not null && CurrentSessionState().StrippedRuleCount > 0) {
                await _permissionManager.RestoreDangerousRulesAsync(CurrentSessionState().StrippedRuleCount, cancellationToken).ConfigureAwait(false);
                CurrentSessionState().StrippedRuleCount = 0;
            }

            // 退出 PlanMode — 优先按 CurrentPlanId 直查，避免每次扫全部 plan
            var currentPlan = CurrentPlanId is { } planId && _plans.TryGetValue(planId.Value, out var candidate) && candidate.IsInPlanMode
                ? candidate
                : _plans.Values.FirstOrDefault(p => p.IsInPlanMode);
            if (currentPlan is not null) {
                currentPlan.IsInPlanMode = false;
                currentPlan.LastUpdatedAt = _clock.GetUtcNow();
                CurrentSessionState().HasExitedPlanMode = true;
                CurrentSessionState().NeedsPlanModeExitAttachment = true;

                // 对齐 TS: 退出时不自动写文件 — plan 文件由模型通过 FileWriteTool 写入
            }

            RecordPlanMetrics("exit_approval_approved", true);
        } else {
            RecordPlanMetrics("exit_approval_rejected", true);
        }

        // 通知等待方
        tcs.TrySetResult(response);
    }

}
