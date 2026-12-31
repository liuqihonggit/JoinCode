namespace Core.Query;

public sealed partial class QueryEngine {

    /// <summary>无托管容器的告警是否已打过 —— 进程级只打一条（ADR 0220）。</summary>
    private static int _missingToolTaskHostWarned;

    /// <summary>
    /// 取消时为未完成的工具调用补写 assistant + "(aborted)" 结果 — 保持历史合法
    /// （对齐 chat 循环 WriteAbortedToolResultsAsync；startIndex 起含当前调用）。
    /// </summary>
    /// <param name="context">查询上下文。</param>
    /// <param name="toolCalls">本轮全部工具调用。</param>
    /// <param name="startIndex">起始下标（当前正在执行的调用）。</param>
    /// <param name="assistantContent">assistant 同轮文本（可为 null）。</param>
    private static void WriteAbortedToolResults(
        QueryMiddlewareContext context, IReadOnlyList<ToolCallRequest> toolCalls, int startIndex, string? assistantContent) {
        for (var i = startIndex; i < toolCalls.Count; i++) {
            var toolCall = toolCalls[i];
            var assistantMetadata = toolCall.ToolCallId != null
                ? ToolCallEntry.BuildAssistantMetadata([new() { Id = toolCall.ToolCallId?.Value, Name = toolCall.ToolName.Value, Arguments = toolCall.RawArguments ?? "{}" }])
                : new Dictionary<string, JsonElement>();
            context.ChatHistory.Add(new ApiMessage(MessageRole.Assistant, assistantContent, assistantMetadata));
            context.ChatHistory.Add(new ApiMessage(MessageRole.Tool, "(aborted)",
                ToolCallEntry.BuildToolResultMetadata(toolCall.ToolCallId, toolCall.ToolName.Value)));
        }
    }

    /// <summary>
    /// 按剩余调用预算截断本轮工具调用，保留原始下标用于取消时补写 aborted。
    /// </summary>
    private static List<ScheduledToolCall> ScheduleToolCalls(IReadOnlyList<ToolCallRequest> toolCalls, int remainingBudget) {
        var count = Math.Clamp(remainingBudget, 0, toolCalls.Count);
        var scheduled = new List<ScheduledToolCall>(count);
        for (var i = 0; i < count; i++) {
            scheduled.Add(new ScheduledToolCall(toolCalls[i], i));
        }
        return scheduled;
    }

    /// <summary>
    /// 计算从 start 起的批次边界 — 连续并发安全调用同批，非并发安全调用独占（ADR 0160）。
    /// </summary>
    private static async Task<int> DetermineBatchEndAsync(
        List<ScheduledToolCall> scheduled, int start, IToolConcurrencyClassifier? classifier, CancellationToken cancellationToken) {
        var end = start + 1;
        if (classifier is null)
            return end;
        if (!await classifier.IsConcurrencySafeAsync(scheduled[start].Call.ToolName.Value, scheduled[start].Call.Arguments, cancellationToken).ConfigureAwait(false))
            return end;

        while (end < scheduled.Count
            && await classifier.IsConcurrencySafeAsync(scheduled[end].Call.ToolName.Value, scheduled[end].Call.Arguments, cancellationToken).ConfigureAwait(false)) {
            end++;
        }
        return end;
    }

    /// <summary>
    /// 执行工具并把取消（OperationCanceledException + 令牌已取消）映射为 null，
    /// 让批次按原顺序逐条判定 aborted；其他异常已由 <see cref="ExecuteToolAsync"/> 转为错误结果。
    /// </summary>
    private async Task<ToolResult?> TryExecuteToolAsync(ToolCallRequest request, QueryOptions? options, CancellationToken cancellationToken) {
        try {
            return await ExecuteToolAsync(request, options, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            return null;
        }
    }

    private async Task<ToolResult> ExecuteToolAsync(ToolCallRequest request, QueryOptions? options, CancellationToken cancellationToken) {
        if (options is not null && !options.IsToolAllowed(request.ToolName.Value)) {
            _logger?.LogWarning("[QueryEngine] 工具被过滤拒绝: {ToolName}", request.ToolName.Value);
            return new ToolResult {
                Content = new List<ToolContent> { new() { Type = ToolContentType.Text, Text = $"工具 {request.ToolName.Value} 不在当前代理的可用工具列表中" } },
                IsError = true
            };
        }

        try {
            // 工具进度中继（TASK065 P3 — 主代理路径 Bash 执行中输出流式上屏）：SessionController
            // 回合级 SubAgentEventChannel 作用域在场时 Emit 进度事件 → chunk 循环逐拍排空直投消费方；
            // 无作用域（CLI 纯文本/独立调用）null 零影响。registry 兜底路径无 onProgress 形参 — 遗留不发射
            var result = await ExecuteByExecutionClassAsync(request, options, cancellationToken).ConfigureAwait(false);
            options?.ProgressTracker?.RecordToolUse(request.ToolName.Value);
            return result;
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            // 取消不是工具失败 — 向上传播，由调用方补写 (aborted) 结果并终止循环
            throw;
        } catch (Exception ex) {
            _logger?.LogError(ex, "[QueryEngine] 工具调用失败: {ToolName}", request.ToolName.Value);
            options?.ProgressTracker?.RecordToolUse(request.ToolName.Value);
            return new ToolResult {
                Content = new List<ToolContent> { new() { Type = ToolContentType.Text, Text = $"工具调用失败: {ex.Message}" } },
                IsError = true
            };
        }
    }

    /// <summary>
    /// 按执行位分流（ADR 0173 P5b-B4）—— "前台要不要等"由 <c>tool_execution.yaml</c> 决定，不再逐个工具各写各的。
    /// <para>control / sync 保持原有前台等待；bounded 等到预算用尽就把执行权交给 <see cref="IToolTaskHost"/> 并返回
    /// 「未完成」结果（不取消、不重跑 —— 编译跑 4 分钟不应该被 3 分钟预算杀掉）；backend 起托管立即返回。</para>
    /// <para>没有托管容器（单测 / 独立宿主）时退回旧语义：登记面存在但无人托管，前台等待是唯一可执行的解释。</para>
    /// </summary>
    private async Task<ToolResult> ExecuteByExecutionClassAsync(
        ToolCallRequest request, QueryOptions? options, CancellationToken cancellationToken) {
        // DSG066 工具调用协议 v1 装饰层（唯一执行点）：校验并剥离 _retry / _retry_max_attempts 控制键，
        // 权限预检、WaitTarget、工具本体都只看到干净参数；协议非法直接返回，不执行工具。
        var protocol = ToolCallProtocol.Parse(request.Arguments);
        if (!protocol.IsOk)
            return BuildProtocolErrorResult(request.ToolName.Value, protocol);
        var retryOverride = protocol.Retry;
        if (!retryOverride.IsDefault || protocol.Arguments.Count != request.Arguments.Count) {
            Diag.WriteLine($"[TOOL-PROTOCOL] tool={request.ToolName.Value} retry_disabled={retryOverride.Disabled} retry_max={retryOverride.MaxAttempts?.ToString() ?? "auto"}");
            request = new ToolCallRequest { ToolName = request.ToolName, Arguments = protocol.Arguments };
        }
        // 未知工具是确定性校验失败：在进入执行位分流/后台托管前同步返回 ToolNotFound。
        // 不能交给 ToolTaskHost 的 Task.Run 后台任务判失败——冷启动或线程池繁忙时后台任务可能
        // 超过前台 50ms 捕获窗口，把"工具不存在"误报成 Pending（E2E UnknownToolCall 曾据此确定性失败）。
        if (_toolExecutionGateway is not null
            && await _toolRegistry.GetToolAsync(request.ToolName, cancellationToken).ConfigureAwait(false) is null) {
            return await InvokeToolAsync(request, cancellationToken).ConfigureAwait(false);
        }
        var policy = _serviceProvider?.GetService<ToolExecutionPolicy>() ?? _executionPolicy.Value;
        var resolution = policy.ResolveByToolId(request.ToolName.Value);
        // 超预算率的分母只在"这次真的等完了"时才加（见下方两条返回路径）。原来在解析之后无条件加，
        // 会把没托管容器的调用、被用户取消的调用也算进分母 —— 它们没有等待时长，avg 于是被系统性拉低，
        // 而 avg 正是判断"预算偏紧还是偏松"的唯一依据。
        var groupId = policy.TryGetGroup(request.ToolName.Value);
        // 每次调用一个生命周期实例（ADR 0220）：前台等 / 已托管 / 终态三件事从此只有一个真相源。
        // 开关关闭时显式走旧路径，保证行为可回退；开关只控制 QueryEngine 的接线，不影响 ToolTaskHost 的托管。
        var lifecycle = JccFeatureFlags.ToolLifecycleEnabled ? new ToolCallLifecycle() : null;
        var preflight = await PrecheckPermissionAsync(request, resolution, cancellationToken).ConfigureAwait(false);
        if (preflight.Denial is { } denial)
            return denial;

        // 控制面必须保持前台：tool_task_* 是查询/取消后台任务的唯一入口，不能自己再被后台化。
        // 权限需要确认时也走前台，先完成确认；权限已放行的工具继续走后台。
        // 全前台方案（ADR 0253）：所有业务工具同步等待真实结果，不创建托管任务、不返回 task_id。
        if (_allForegroundTools
            || resolution.Execution is ToolExecutionClass.Control
            || preflight.NeedsConfirmation
            || (!_allBackground && resolution.Execution is ToolExecutionClass.Sync)) {
            if (lifecycle is null)
                return await InvokeToolAsync(request, cancellationToken).ConfigureAwait(false);
            var controlBudget = resolution.Execution is ToolExecutionClass.Control ? _controlToolBudget : (TimeSpan?)null;
            return await InvokeForegroundAsync(request, lifecycle, controlBudget, cancellationToken).ConfigureAwait(false);
        }

        return await ExecuteHostedAsync(request, options, groupId, lifecycle, resolution, retryOverride, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>协议错误结果（DSG066 §13.2）—— 控制键非法时不执行工具，把可用键与范围直接告诉 AI。</summary>
    private static ToolResult BuildProtocolErrorResult(string toolName, ToolCallProtocolResult protocol) =>
        ToolResultBuilder.Error()
            .WithText($"工具 {toolName} 参数协议错误: {protocol.ErrorMessage}")
            .WithErrorType(ToolErrorType.SchemaValidation, protocol.ErrorCode ?? ToolErrorCode.SchemaValidationOutOfRange)
            .Build();

    /// <summary>查失败台账给出本次调用的重试建议（DSG066 P7）；无历史或未装配台账返回 null。</summary>
    private string? LookupRetryAdvice(ToolCallRequest request) {
        var ledger = _serviceProvider?.GetService<IToolRetryLedger>();
        if (ledger is null) return null;
        var (_, waitKey) = WaitTarget.FromToolCall(request.ToolName.Value, request.Arguments);
        return ledger.TryGetAdvice(waitKey, request.ToolName.Value, out var advice) ? advice.Text : null;
    }

    /// <summary>
    /// 托管路径 —— 有托管容器时的完整分流：同 WaitKey 守门 → 启动 / 复用 → 短捕获 / backend / bounded 等待。
    /// <para>DSG066 L6：同一会话已有同 WaitKey 的在跑任务时不重复启动，直接把既有 task_id 作为 Pending 返回，
    /// 防止模型在重试/等待期间反复发起同一调用（每次重复都会新开后台任务并多路唤醒）。</para>
    /// </summary>
    private async Task<ToolResult> ExecuteHostedAsync(
        ToolCallRequest request, QueryOptions? options, string? groupId,
        ToolCallLifecycle? lifecycle, ToolExecutionResolution resolution, ToolRetryOverride retryOverride,
        CancellationToken cancellationToken) {
        var host = _serviceProvider?.GetService<IToolTaskHost>();
        if (host is null) {
            // 没有托管容器（单测 / 独立宿主）时前台等待是唯一可执行的解释，但不能再静默 —— 
            // "登记了 bounded 却没人托管"必须能从日志里看出来，否则这条退化路径永远没人发现。
            WarnMissingToolTaskHostOnce(request.ToolName.Value, resolution);
            if (lifecycle is null)
                return await InvokeToolAsync(request, cancellationToken).ConfigureAwait(false);
            var fallbackBudget = resolution.Execution is ToolExecutionClass.Control ? _controlToolBudget : (TimeSpan?)null;
            return await InvokeForegroundAsync(request, lifecycle, fallbackBudget, cancellationToken).ConfigureAwait(false);
        }

        if (TryReuseRunningWaitTarget(host, request, options, lifecycle) is { } reused)
            return reused;

        var advice = LookupRetryAdvice(request);
        var handle = StartHostedExecution(request, options, groupId, lifecycle, resolution, host, retryOverride);

        // 万物皆后台：非控制面工具的默认路径都是“启动即返回”，只给一个很短的完成捕获窗口。
        if (_allBackground)
            return await AwaitEagerBackgroundResultAsync(handle, host, request, options, lifecycle, advice, cancellationToken)
                .ConfigureAwait(false);

        if (resolution.Execution is ToolExecutionClass.Backend) {
            // backend 是"起即后台"，与预算无关：只记全局托管数，不进按组超预算率（否则那组会是 1/0）
            BackgroundEventMetrics.RecordToolTaskOffloaded();
            // host.Start 会启动 RunAsync：工具同步完成时 lifecycle 可能已经是 Completed。
            // 这时不能再发 Pending 文本，否则模型会看到“后台 task_id”却拿到 Completed 状态。
            if (lifecycle is { IsTerminal: true })
                return await ResolveTerminalResultAsync(handle, lifecycle).ConfigureAwait(false);
            ScheduleCompletionWake(handle, host, request.ToolName.Value, options?.SessionId);
            return BuildPendingResult(lifecycle, handle.TaskId, request.ToolName.Value, "该工具登记为长跑工具", advice);
        }

        var waitStarted = Stopwatch.GetTimestamp();
        return await AwaitBoundedResultAsync(request, options, handle, host, resolution, groupId, lifecycle, advice, waitStarted, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>同 WaitKey 守门（DSG066 L6）—— 已有在跑任务时返回带既有 task_id 的 Pending 结果，否则返回 null。</summary>
    private ToolResult? TryReuseRunningWaitTarget(
        IToolTaskHost host, ToolCallRequest request, QueryOptions? options, ToolCallLifecycle? lifecycle) {
        var (_, waitKey) = WaitTarget.FromToolCall(request.ToolName.Value, request.Arguments);
        if (string.IsNullOrWhiteSpace(waitKey))
            return null;
        if (!host.TryFindRunningByWaitKey(options?.SessionId, waitKey, out var running))
            return null;
        Diag.WriteLine($"[TOOL-STATE] 同 WaitKey 重复发起已拦截: tool={request.ToolName.Value} waitKey={waitKey} existing={running.TaskId}");
        lifecycle?.Admit(ToolCallOperation.AdmitOffloaded);
        return BuildPendingResult(lifecycle, running.TaskId, request.ToolName.Value,
            "已在等同一目标，勿重复发起；需要结果用 tool_task_wait", LookupRetryAdvice(request));
    }

    /// <summary>权限预检结果 —— 拒绝时带错误结果，确认时回前台，放行时继续后台。</summary>
    private readonly record struct PermissionPreflight(ToolResult? Denial, bool NeedsConfirmation);

    /// <summary>
    /// 全后台准入前的权限预检 —— 只判断“这次能不能启动”，不执行工具。
    /// <para>已放行 → 继续后台；需要确认 → 回前台走既有确认管道；拒绝 → 直接返回错误。</para>
    /// </summary>
    private async Task<PermissionPreflight> PrecheckPermissionAsync(
        ToolCallRequest request, ToolExecutionResolution resolution, CancellationToken cancellationToken) {
        // 全前台（ADR 0253）：不走「后台准入前预检」，直接由网关既有确认管道处理权限。
        if (!_allBackground || _allForegroundTools || resolution.Execution is ToolExecutionClass.Control || _permissionManager is null)
            return new PermissionPreflight(null, false);

        var permission = await _permissionManager.CheckPermissionAsync(
            new PermissionRequest(request.ToolName, request.Arguments), cancellationToken).ConfigureAwait(false);
        // PermissionRequest 已迁强类型：预检拒绝结果仍按原字符串工具名拼装提示文本。
        if (permission.IsGranted && !permission.IsExpired)
            return new PermissionPreflight(null, false);
        if (permission.RequiresConfirmation)
            return new PermissionPreflight(null, true);

        return new PermissionPreflight(
            BuildPermissionDeniedResult(request.ToolName.Value, permission.DenyReason ?? "权限被拒绝"), false);
    }

    /// <summary>权限拒绝结果 —— 预检阶段就结束调用，不再启动后台任务。</summary>
    private static ToolResult BuildPermissionDeniedResult(string toolName, string reason) =>
        ToolResultBuilder.Error()
            .WithText($"工具 {toolName} 权限被拒绝: {reason}")
            .WithErrorType(ToolErrorType.PermissionDenied, ToolErrorCode.PermissionDeniedByPolicy)
            .Build();

    /// <summary>
    /// 启动托管执行 —— DSG058 的等待目标只在这里提取一次，前台/后台共用同一个身份。
    /// </summary>
    private ToolTaskHandle StartHostedExecution(
        ToolCallRequest request, QueryOptions? options, string? groupId,
        ToolCallLifecycle? lifecycle, ToolExecutionResolution resolution, IToolTaskHost host,
        ToolRetryOverride retryOverride) {
        var (subject, waitKey) = WaitTarget.FromToolCall(request.ToolName.Value, request.Arguments);
        if (lifecycle is not null) {
            lifecycle.Admit(_allBackground || resolution.Execution is ToolExecutionClass.Backend
                ? ToolCallOperation.AdmitOffloaded
                : ToolCallOperation.AdmitForeground);
        }
        var progressSink = new ToolTaskProgressSink();
        // DSG069：任务归属发起方 Agent 与 bot 类型，bot 释放时可按 OwnerAgentId 连带取消。
        var owner = SubAgentContext.Current;
        var ownerAgentId = owner?.AgentId is { IsEmpty: false } ownerId ? ownerId : AgentId.From("main");
        var bot = owner is null ? "coordinator" : owner.Variant?.ToValue() ?? owner.Role.ToValue();
        return host.Start(
            new ToolTaskStartOptions(
                request.ToolName.Value, groupId ?? string.Empty, options?.SessionId, subject, waitKey, lifecycle, progressSink,
                retryOverride.IsDefault ? null : retryOverride, ownerAgentId, bot),
            innerToken => InvokeToolAsync(request, innerToken, progressSink.Report));
    }

    /// <summary>
    /// 全后台模式的短结果捕获窗口 —— 只等一个很小预算；超时立即返回 task_id，不再无限等待。
    /// </summary>
    private async Task<ToolResult> AwaitEagerBackgroundResultAsync(
        ToolTaskHandle handle, IToolTaskHost host, ToolCallRequest request, QueryOptions? options,
        ToolCallLifecycle? lifecycle, string? advice, CancellationToken cancellationToken) {
        try {
            return await handle.Completion.WaitAsync(_allBackgroundEagerWait, cancellationToken).ConfigureAwait(false);
        } catch (TimeoutException) {
            BackgroundEventMetrics.RecordToolTaskOffloaded();
            ScheduleCompletionWake(handle, host, request.ToolName.Value, options?.SessionId);
            return BuildPendingResult(lifecycle, handle.TaskId, request.ToolName.Value,
                $"后台已启动，前台仅捕获 {_allBackgroundEagerWait.TotalMilliseconds:F0}ms", advice);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            host.TryCancel(handle.TaskId);
            throw;
        }
    }

    /// <summary>
    /// bounded 的前台等待段 —— 等到预算为止，到点转托管并返回 Pending（ADR 0173 P5b / ADR 0220）。
    /// <para>单独成方法有两个理由：一页纸以内（NASA 规则 4），以及"等待与超时"这一组语义
    /// 与"挑哪条执行路径"分开读更清楚。</para>
    /// </summary>
    private async Task<ToolResult> AwaitBoundedResultAsync(
        ToolCallRequest request, QueryOptions? options, ToolTaskHandle handle, IToolTaskHost host,
        ToolExecutionResolution resolution, string? groupId, ToolCallLifecycle? lifecycle,
        string? advice, long waitStarted, CancellationToken cancellationToken) {
        try {
            var completed = await handle.Completion.WaitAsync(resolution.SyncBudget, cancellationToken).ConfigureAwait(false);
            // 预算内返回：这段等待就是"预算够不够"的直接证据，光有超预算率读不出这条信息。
            BackgroundEventMetrics.RecordBudgetedCall(groupId);
            BackgroundEventMetrics.RecordBudgetWait(groupId, Stopwatch.GetElapsedTime(waitStarted));
            return completed;
        } catch (TimeoutException) {
            // 到期不是失败：任务仍在后台跑，结果稍后由 tool_task_output 取或由宿主回灌。
            var waited = Stopwatch.GetElapsedTime(waitStarted);
            BackgroundEventMetrics.RecordBudgetedCall(groupId);
            BackgroundEventMetrics.RecordBudgetExceeded(groupId);
            BackgroundEventMetrics.RecordBudgetWait(groupId, waited);
            // 预算调参唯一的真实证据：超线那一刻把组/预算/实等记下来。只统计不落日志的话，
            // 分布只能靠人主动去 shell_background_list 查，而真实会话里几乎没人查 —— 数据等于不存在。
            _logger?.LogInformation(
                "[QueryEngine] 工具超预算转托管: {ToolName} 组={GroupId} 预算={BudgetSeconds:F0}s 实等={WaitedSeconds:F1}s 句柄={TaskId}",
                request.ToolName.Value, groupId ?? "ungrouped", resolution.SyncBudget.TotalSeconds, waited.TotalSeconds, handle.TaskId);
            // 竞态：超时与完成可能同时发生。终态优先 —— 已有结果就返回真实结果，
            // 不能拿一个假的 Pending 换掉已经拿到手的答案（改造前这里会多发一次 Pending）。
            // 开关关闭时 lifecycle 为 null，保持旧的“超时即 Pending”行为。
            if (lifecycle is not null && !lifecycle.TryExceedBudget()) {
                _logger?.LogInformation(
                    "[TOOL-STATE] 预算到期时任务已终态 {ToolName} {TaskId} phase={Phase}，返回真实结果",
                    request.ToolName.Value, handle.TaskId, lifecycle.Phase);
                return await ResolveTerminalResultAsync(handle, lifecycle).ConfigureAwait(false);
            }
            ScheduleCompletionWake(handle, host, request.ToolName.Value, options?.SessionId);
            return BuildPendingResult(lifecycle, handle.TaskId, request.ToolName.Value,
                $"前台已等待 {resolution.SyncBudget.TotalSeconds:F0} 秒", advice);
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            // 回合被取消时才取消托管任务 —— 这是"用户不再需要这个结果"，与预算到期性质不同。
            // 取消的等待不计入预算样本：那是用户放弃，不是"这个预算合不合适"。
            host.TryCancel(handle.TaskId);
            throw;
        }
    }

    /// <summary>
    /// 前台路径（control / sync，以及无托管容器时的 bounded/backend 退化）—— 统一走生命周期，
    /// 让"前台等"也留下 <c>[TOOL-STATE]</c> 轨迹（ADR 0220）。
    /// </summary>
    private async Task<ToolResult> InvokeForegroundAsync(
        ToolCallRequest request, ToolCallLifecycle lifecycle, TimeSpan? budget, CancellationToken cancellationToken) {
        lifecycle.Admit(ToolCallOperation.AdmitForeground);
        var invocationCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var invocation = InvokeToolAsync(request, invocationCts.Token);
        try {
            var result = budget is { } hardBudget
                ? await invocation.WaitAsync(hardBudget, cancellationToken).ConfigureAwait(false)
                : await invocation.ConfigureAwait(false);
            invocationCts.Dispose();
            lifecycle.TryComplete(result, DateTimeOffset.UtcNow);
            return result;
        } catch (TimeoutException) {
            // 硬超时只结束前台等待不够：必须联动取消底层调用，否则控制面工具会在后台继续空转（ADR 0227）。
            invocationCts.Cancel();
            Diag.WriteLine($"[TOOL-STATE] control hard timeout cancelling invocation tool={request.ToolName} " +
                           $"budget={budget?.TotalMilliseconds:F0}ms");
            _ = ObserveAbortedInvocationAsync(invocation, invocationCts, request.ToolName.Value);
            lifecycle.TryFail(null, "控制面工具超过硬超时", DateTimeOffset.UtcNow);
            throw new TimeoutException(
                $"控制面工具 {request.ToolName} 超过硬超时 {budget?.TotalMilliseconds:F0}ms，已结束前台等待并取消底层调用");
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            _ = ObserveAbortedInvocationAsync(invocation, invocationCts, request.ToolName.Value);
            lifecycle.TryCancel(null, DateTimeOffset.UtcNow);
            throw;
        } catch (Exception ex) {
            _ = ObserveAbortedInvocationAsync(invocation, invocationCts, request.ToolName.Value);
            lifecycle.TryFail(null, ex.Message, DateTimeOffset.UtcNow);
            throw;
        }
    }

    /// <summary>等待被放弃的前台调用收尾并释放 linked CTS，同时记录迟到异常（避免未观察任务异常与对象泄漏）。</summary>
    private static async Task ObserveAbortedInvocationAsync(
        Task<ToolResult> invocation, CancellationTokenSource invocationCts, string toolName) {
        try {
            await invocation.ConfigureAwait(false);
        } catch (OperationCanceledException) {
            Diag.WriteLine($"[TOOL-STATE] control invocation cancelled after wait ended tool={toolName}");
        } catch (Exception ex) {
            Diag.WriteLine($"[TOOL-STATE] control invocation faulted after wait ended tool={toolName}: {ex.Message}");
        } finally {
            invocationCts.Dispose();
        }
    }

    /// <summary>无托管容器的告警只打一次 —— 每次调用都打会把日志刷没，而这条信息只需要被看见一次。</summary>
    private void WarnMissingToolTaskHostOnce(string toolName, ToolExecutionResolution resolution) {
        if (Interlocked.Exchange(ref _missingToolTaskHostWarned, 1) != 0)
            return;
        _logger?.LogWarning(
            "[TOOL-STATE] 无 IToolTaskHost：{ToolName} 登记为 {Execution} 但只能前台等待，本次不会转后台（后续同类不再告警）",
            toolName, ToolExecutionClassText.Token(resolution.Execution));
    }

    /// <summary>
    /// 完成回灌（ADR 0173 P5b-B5）—— 只在返回 Pending 的分支登记，前台已拿到结果就不该再叫醒会话。
    /// <para>用 <see cref="CancellationToken.None"/> 而不是回合令牌：托管任务的生命周期独立于回合（ADR 0160/0172），
    /// 回合结束不该让"结果没人送"。</para>
    /// </summary>
    private void ScheduleCompletionWake(
        ToolTaskHandle handle, IToolTaskHost host, string toolName, SessionId? sessionId) {
        if (sessionId is not { } sid || sid.IsEmpty)
            return;
        var waker = _serviceProvider?.GetService<IAgentWaker>();
        if (waker is null)
            return;
        // 发起方身份必须在这里取：等任务跑完时，回调线程上的 AsyncLocal 已不一定是当初那个子代理。
        var agentId = SubAgentContext.Current?.AgentId;
        _ = WakeWhenToolTaskCompletesAsync(handle, host, toolName, sid, waker, agentId);
    }

    private async Task WakeWhenToolTaskCompletesAsync(
        ToolTaskHandle handle, IToolTaskHost host, string toolName, SessionId sessionId, IAgentWaker waker, AgentId? agentId) {
        try {
            var result = await handle.Completion.ConfigureAwait(false);
            var snapshot = host.TryGet(handle.TaskId);
            // 会话收尾取消的任务没有"结果"可回灌：那个会话已经结束，叫醒它只会得到 NoTarget。
            if (snapshot?.Status is ToolTaskStatus.Cancelled or ToolTaskStatus.Abandoned)
                return;
            var text = BackgroundEventTexts.ToolTaskCompleted(
                toolName, handle.TaskId, snapshot?.Elapsed ?? TimeSpan.Zero, result.GetTextContent(), result.IsError, agentId, snapshot?.Subject,
                snapshot?.Attempt ?? 1);
            var outcome = await waker.WakeAsync(sessionId, WakeReason.BackgroundTaskCompleted, text, CancellationToken.None).ConfigureAwait(false);
            if (outcome is WakeOutcome.StartedTurn) {
                BackgroundEventMetrics.RecordToolTaskCompleted();
                return;
            }
            // 没开出新一轮就必须入队 —— 否则这条最终结果没有第二个去处。最常见的恰恰就是这里：
            // 预算到期转托管后本回合还在继续，完成时 WakeAsync 按设计返回 RunningNoop 且文本不入任何通道，
            // 模型手里只有那条 Pending，它并不知道该来取，于是同一件事要么被重发、要么永远悬着。
            if (EnqueueCompletion(text, agentId, handle.TaskId))
                BackgroundEventMetrics.RecordToolTaskCompleted();
            else
                _logger?.LogWarning("[QueryEngine] 工具任务结果无人接收: {Tool} {TaskId} session={Session} outcome={Outcome}",
                    toolName, handle.TaskId, sessionId, outcome);
        } catch (Exception ex) {
            // 回灌失败不能让工具执行的后台线程崩掉 —— 任务终态已记录，模型仍可用 tool_task_output 取回。
            _logger?.LogWarning(ex, "[QueryEngine] 工具任务完成回灌失败: {ToolName}/{TaskId}", toolName, handle.TaskId);
        }
    }

    /// <summary>
    /// 把完成结果放进通知队列 —— 与唤醒是两条互补通道：唤醒负责"会话空闲时立刻开一轮"，
    /// 入队负责"有在途轮次时由步首排空注入历史"。只做前者会让忙时完成的结果彻底消失。
    /// <para>目标代理取发起方（子代理自己 / 主代理 null）。主代理排空时是全桶消费，
    /// 因此子代理的结果即使子代理回合已结束，也会在父会话下一次迭代时被看到。</para>
    /// </summary>
    /// <param name="text">完成文本</param>
    /// <param name="agentId">发起这次调用的子代理 ID（主代理为 null）</param>
    /// <param name="taskId">托管任务句柄 — 完成是事实，带键入队以便作废同任务的过期告警（DSG058）</param>
    /// <returns>队列可用并入队成功返回 true</returns>
    private bool EnqueueCompletion(string text, AgentId? agentId, TaskId taskId) {
        var queue = _serviceProvider?.GetService<IAgentNotificationQueue>();
        if (queue is null)
            return false;
        queue.EnqueueNotice(agentId, text, $"task:{taskId}", NoticeKind.Fact, taskId.Value);
        return true;
    }

    /// <summary>真正的工具调用 —— 网关优先（权限管道在网关里），否则退回注册表。</summary>
    private async Task<ToolResult> InvokeToolAsync(
        ToolCallRequest request, CancellationToken cancellationToken, ToolProgressCallback? onProgress = null) {
        var progress = onProgress ?? JoinCode.Abstractions.LLM.Chat.ToolProgressRelay.Build(request.ToolName.Value);
        return _toolExecutionGateway is not null
            ? await _toolExecutionGateway.ExecuteAsync(
                request.ToolName, request.Arguments, cancellationToken, progress).ConfigureAwait(false)
            : await _toolRegistry.ExecuteToolAsync(
                request.ToolName, request.Arguments, cancellationToken, progress).ConfigureAwait(false);
    }

    /// <summary>
    /// 「未完成」结果 —— 结构化标注 Pending + 句柄，文本里明确写"不是失败、不要重发"。
    /// <para>措辞存在的理由：模型看到没有输出的工具结果，最自然的推断是"它失败了，我再试一次"。
    /// 对已托管的任务来说，重发等于把同一件事跑两遍。</para>
    /// </summary>
    private static ToolResult BuildPendingResult(
        ToolCallLifecycle? lifecycle, TaskId taskId, string toolName, string reason, string? advice = null) {
        // Pending 只允许从 Offloaded 出（ADR 0220）：违反即说明有人绕过了状态机，
        // 改造前这件事只能靠 review 分支位置来保证。开关关闭时 lifecycle 为空，旧路径明确按 Pending 处理。
        if (lifecycle is not null && lifecycle.ToResultState() != ToolResultState.Pending) {
            Diag.WriteLine($"[TOOL-STATE] Pending 只允许从 Offloaded 出，实际 {lifecycle.Phase}（{toolName}）");
        }

        var adviceLine = string.IsNullOrWhiteSpace(advice) ? string.Empty : $"\n历史失败建议：{advice}";
        return new ToolResult {
            Content = new List<ToolContent> {
                new() {
                    Type = ToolContentType.Text,
                    Text = $"""
                        [{toolName}] 已转入后台执行（task_id: {taskId}，{reason}）。
                        这次调用尚未产生结果，**不是失败**，不要重复发起同一调用。
                        它会继续跑，完成后最终结果会自动送回给你 —— 不必主动轮询，可以先去处理别的事。
                        遇到网络抖动/5xx/限流等瞬态失败时由托管层自动重试，任务保持运行、不会因此提前结算；终态（成功或耗尽重试）才是结论。
                        确实要现在就等它：tool_task_wait task_id="{taskId}"（有界泵送，不会无限阻塞）。
                        不想等了：tool_task_cancel task_id="{taskId}"。到期不会自动终止它。
                        """ + adviceLine
                }
            },
            State = lifecycle?.ToResultState() ?? ToolResultState.Pending,
            BackgroundTaskId = taskId,
            IsError = false
        };
    }

    /// <summary>
    /// 取终态真实结果 —— 终态已经写进 lifecycle 时，优先返回该结果；否则等托管句柄。
    /// </summary>
    /// <param name="handle">托管句柄。</param>
    /// <param name="lifecycle">已到终态的生命周期。</param>
    /// <returns>真实结果。</returns>
    private static async Task<ToolResult> ResolveTerminalResultAsync(ToolTaskHandle handle, ToolCallLifecycle lifecycle) =>
        lifecycle.Terminal?.Result ?? await handle.Completion.ConfigureAwait(false);


    private async ValueTask AddToolResultToHistory(QueryMiddlewareContext context, ToolCallRequest toolCall, ToolResult result, string? assistantContent) {
        // 对齐 TS convertResultContentToContentBlocks — 分离文本和非文本内容
        var textContents = new List<string>();
        var nonTextContents = new List<ToolContent>();

        foreach (var c in result.Content) {
            if (result.IsError) {
                if (!string.IsNullOrEmpty(c.Text))
                    textContents.Add($"Error: {c.Text}");
            } else if (c.Type == ToolContentType.Image && !string.IsNullOrEmpty(c.Data) && !string.IsNullOrEmpty(c.MimeType)) {
                // 图片类型 — 保留为多模态内容块
                nonTextContents.Add(c);
            } else if (!string.IsNullOrEmpty(c.Text)) {
                textContents.Add(c.Text);
            }
            // resource 类型（二进制写盘）已在 McpClientToolHandlers 中转为文本路径
        }

        var toolResultText = string.Join("\n", textContents);

        // 内容替换 — 由 ContentReplacementMiddleware 通过上下文提供 IContentReplacementService
        // MaybePersistLargeToolResult 是即时持久化（非预算机制），在添加历史时调用
        if (context.ContentReplacementService is not null && !result.IsError && !string.IsNullOrEmpty(toolResultText)) {
            var sessionId = context.Options?.SessionId ?? global::JoinCode.Abstractions.Ids.SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId);
            var replacement = await context.ContentReplacementService.MaybePersistLargeToolResult(
                toolCall.ToolName.Value, ToolUseId.From(toolCall.ToolCallId?.Value), toolResultText, sessionId).ConfigureAwait(false);
            if (replacement is not null)
                toolResultText = replacement;
        }

        var assistantMetadata = toolCall.ToolCallId != null
            ? ToolCallEntry.BuildAssistantMetadata([new() { Id = toolCall.ToolCallId?.Value, Name = toolCall.ToolName.Value, Arguments = toolCall.RawArguments ?? "{}" }])
            : new Dictionary<string, JsonElement>();
        context.ChatHistory.Add(new ApiMessage(MessageRole.Assistant, assistantContent, assistantMetadata));

        var toolMetadata = ToolCallEntry.BuildToolResultMetadata(toolCall.ToolCallId, toolCall.ToolName.Value);
        context.ChatHistory.Add(new ApiMessage(MessageRole.Tool, toolResultText, toolMetadata) {
            // 对齐 TS — 将多模态内容块传递到 ApiMessage，由 ChatService 转换为 LLM API 格式
            ContentBlocks = nonTextContents.Count > 0 ? nonTextContents : []
        });
    }

    private Dictionary<string, JsonElement> ExtractArguments(IReadOnlyDictionary<string, JsonElement>? metadata, string? rawArguments) {
        if (!string.IsNullOrEmpty(rawArguments)) {
            var jsonRepair = LlmJsonHelper.RepairJson(rawArguments, _logger);
            var parsed = JsonArgumentParser.Parse(jsonRepair.Success ? jsonRepair.RepairedJson : rawArguments);
            if (parsed.Count > 0)
                return parsed;

            _logger?.LogWarning("Failed to parse tool call arguments JSON: {Args}", rawArguments);
        }

        if (metadata == null)
            return new Dictionary<string, JsonElement>();

        var fallback = metadata
            .Where(kvp => kvp.Key.StartsWith("Argument_"))
            .ToDictionary(
                kvp => kvp.Key["Argument_".Length..],
                kvp => kvp.Value);
        return fallback;
    }
}
