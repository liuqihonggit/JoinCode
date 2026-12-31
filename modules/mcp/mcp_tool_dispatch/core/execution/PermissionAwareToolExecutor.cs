namespace McpToolRegistry;

/// <summary>
/// 权限感知的工具执行器 — 通过标准中间件管道执行工具调用
/// 管道: 参数修复 → 必填参数校验 → Schema校验 → Agent限制 → 权限检查 → 远程策略 → FeatureFlag → 执行
/// 权限模式统一从 IToolPermissionManager 获取，不再自行维护
/// </summary>
public sealed partial class PermissionAwareToolExecutor : ServiceEntity, IToolExecutionGateway {
    private readonly IToolRegistry _toolRegistry;
    private readonly ITelemetryService? _telemetryService;
    private readonly IToolPermissionManager _permissionManager;
    private readonly IPermissionConfirmationHandler? _confirmationHandler;
    private readonly IPendingConfirmationQueue? _pendingConfirmations;
    private readonly ILogger<PermissionAwareToolExecutor> _logger;
    private readonly MiddlewarePipeline<ToolExecutionContext> _pipeline;

    /// <summary>
    /// 工具执行完成事件 — 无论成功或失败都会触发，用于遥测和诊断
    /// </summary>
    public event EventHandler<ToolExecutionCompletedEventArgs>? ToolExecutionCompleted;

    /// <summary>
    /// 构造权限感知工具执行器 — 绑定工具注册表、中间件管道与权限管理器
    /// </summary>
    /// <param name="toolRegistry">工具注册表，用于按名查找工具处理器</param>
    /// <param name="pipeline">中间件管道，按序执行参数修复、校验、权限检查等中间件</param>
    /// <param name="permissionManager">工具权限管理器，提供当前权限模式</param>
    /// <param name="telemetryService">可选遥测服务，用于记录工具执行跨度</param>
    /// <param name="confirmationHandler">可选权限确认处理器，用于处理待确认权限</param>
    /// <param name="pendingConfirmations">可选待确认队列，登记在途确认事项供前台批量展示</param>
    /// <param name="logger">日志记录器</param>
    public PermissionAwareToolExecutor(
        IToolRegistry toolRegistry,
        MiddlewarePipeline<ToolExecutionContext> pipeline,
        IToolPermissionManager permissionManager,
        ITelemetryService? telemetryService = null,
        IPermissionConfirmationHandler? confirmationHandler = null,
        IPendingConfirmationQueue? pendingConfirmations = null,
        ILogger<PermissionAwareToolExecutor>? logger = null) {
        _toolRegistry = toolRegistry ?? throw new ArgumentNullException(nameof(toolRegistry));
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _permissionManager = permissionManager ?? throw new ArgumentNullException(nameof(permissionManager));
        _telemetryService = telemetryService;
        _confirmationHandler = confirmationHandler;
        _pendingConfirmations = pendingConfirmations;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// 执行工具调用 — 对齐 TS streamedCheckPermissionsAndCallTool
    /// </summary>
    public async Task<ToolResult> ExecuteAsync(
        ToolName toolName,
        Dictionary<string, JsonElement> arguments,
        CancellationToken cancellationToken = default,
        ToolProgressCallback? onProgress = null) {
        if (toolName.IsEmpty) throw new ArgumentException("工具名不能为空", nameof(toolName));
        ArgumentNullException.ThrowIfNull(arguments);

        // MCP 中间件管道/上下文内部仍以 string 工具名传递；入口处拆出原文向下流转。
        var toolNameText = toolName.Value;

        // 不在工具执行热路径加载 ToolCatalog（670 条 YAML 解析会拖慢首次调用甚至触发 50ms 后台上转）；
        // 分组/层级从已解析的 handler 读取，缺失字段由 jcc trace 读取侧 EnrichMetadata 补齐
        var trace = ToolTraceScope.Begin(toolNameText, arguments);
        var handler = await _toolRegistry.GetToolAsync(toolName, cancellationToken).ConfigureAwait(false);
        if (handler is null) return trace.Complete(HandleToolNotFound(toolNameText));
        trace.WithToolMetadata(handler.Category ?? handler.GroupName);

        await using var span = _telemetryService?.StartSpan($"tool.{toolNameText}", TelemetrySpanKind.Client);
        trace.WithSpan(span);
        if (span is not null) span.SetTag("tool.name", toolNameText);
        var executionEntity = ToolExecutionEntityFactory.Create(
            toolNameText, toolUseId: null, spanId: span?.SpanId, arguments: arguments);
        ToolExecutionEntity.Registry.TransitionLifecycle(executionEntity.ObjectId, EntityLifecycle.Active);
        executionEntity.StartedAt = DateTime.UtcNow;
        span?.SetTag("entity.object_id", executionEntity.UniqueId);

        var currentMode = ResolvePermissionMode(await _permissionManager.GetCurrentModeAsync(cancellationToken).ConfigureAwait(false));
        var agentContext = SubAgentContext.Current;
        var context = new ToolExecutionContext {
            ToolName = toolNameText,
            Arguments = arguments,
            Handler = handler,
            OnProgress = onProgress,
            AgentMode = currentMode,
            AllowedTools = ToToolSet(agentContext?.AllowedTools),
            DeniedTools = ToToolSet(agentContext?.DeniedTools),
            Span = span,
            ExecutionEntity = executionEntity,
        };

        try {
            await _pipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
            if (context.PermissionDecision == PermissionDecision.PendingConfirmation) {
                var pendingResult = await HandlePendingConfirmationAsync(toolNameText, arguments, handler, onProgress, currentMode, span, executionEntity, context, cancellationToken).ConfigureAwait(false);
                return trace.Complete(pendingResult);
            }
            if (context.Result is not null) {
                ApplyQuotaWarning(toolNameText, context.Result);
                CompleteExecutionEntity(context);
                RaiseToolExecutionCompleted(toolNameText, context.Result, arguments);
                return trace.Complete(context.Result);
            }
            return trace.Complete(HandleNoResult(toolNameText, arguments, executionEntity));
        } catch (OperationCanceledException) {
            return trace.Complete(HandleCancelledExecution(toolNameText, arguments, span, executionEntity), "cancelled");
        } catch (Exception ex) {
            return trace.Complete(HandleFailedExecution(toolNameText, arguments, span, executionEntity, ex));
        }
    }

    private ToolResult HandleToolNotFound(string toolName) {
        _logger.LogWarning(L.T(StringKey.ToolNotFoundLog, toolName));
        var notFoundResult = ToolErrorJsonBuilder.ToToolResult(ToolErrorType.ToolNotFound, $"Tool '{toolName}' not found.", toolName, ToolErrorCode.ToolNotFoundInRegistry);
        _telemetryService.RecordError("tool", $"Tool '{toolName}' not found.", new Dictionary<string, string> {
            ["tool"] = toolName,
            ["error_code"] = notFoundResult.ErrorCode ?? "unknown",
            ["phase"] = "resolve",
        });
        return notFoundResult;
    }

    private ToolResult HandleNoResult(string toolName, Dictionary<string, JsonElement> arguments, ToolExecutionEntity executionEntity) {
        _logger.LogError("Tool {ToolName} pipeline completed without result", toolName);
        var noResultError = ToolErrorJsonBuilder.ToToolResult(ToolErrorType.NoResult, $"Tool '{toolName}' execution produced no result.", toolName, ToolErrorCode.ExecutionFailedNoResult);
        ToolExecutionEntity.Registry.TransitionLifecycle(executionEntity.ObjectId, EntityLifecycle.Completed);
        executionEntity.CompletedAt = DateTime.UtcNow;
        RaiseToolExecutionCompleted(toolName, noResultError, arguments);
        return noResultError;
    }

    private ToolResult HandleCancelledExecution(
        string toolName, Dictionary<string, JsonElement> arguments, ITelemetrySpan? span, ToolExecutionEntity executionEntity) {
        _logger.LogInformation(L.T(StringKey.ToolExecCancelledLog, toolName));
        span?.SetStatus(TelemetryStatusCode.Error, "Cancelled");
        ToolExecutionEntity.Registry.TransitionLifecycle(executionEntity.ObjectId, EntityLifecycle.Completed);
        executionEntity.CompletedAt = DateTime.UtcNow;
        executionEntity.IsError = true;
        var cancelledResult = ToolErrorJsonBuilder.FromCancellation(toolName);
        RaiseToolExecutionCompleted(toolName, cancelledResult, arguments, "Cancelled");
        return cancelledResult;
    }

    private ToolResult HandleFailedExecution(
        string toolName, Dictionary<string, JsonElement> arguments, ITelemetrySpan? span,
        ToolExecutionEntity executionEntity, Exception ex) {
        _logger.LogError(ex, L.T(StringKey.ToolExecFailedLog, toolName));
        span?.RecordException(ex);
        Diag.WriteError($"[ToolExec] Tool={toolName}", ex);
        var exceptionError = ToolErrorJsonBuilder.FromException(ex, toolName);
        ToolExecutionEntity.Registry.TransitionLifecycle(executionEntity.ObjectId, EntityLifecycle.Completed);
        executionEntity.CompletedAt = DateTime.UtcNow;
        executionEntity.IsError = true;
        RaiseToolExecutionCompleted(toolName, exceptionError, arguments, ex.Message);
        return exceptionError;
    }

    /// <summary>
    /// 解析当前 Agent 的有效权限模式 — 子代理作用域优先于全局权限管理器，
    /// 否则后台子代理会继承主代理的 Auto 并重新弹出 ask（TASK105 D2）。
    /// </summary>
    private static PermissionMode ResolvePermissionMode(PermissionMode globalMode) {
        var scoped = SubAgentContext.Current?.PermissionMode;
        if (scoped is null)
            return globalMode;

        return PermissionModeExtensions.FromValue(scoped) ?? globalMode;
    }

    /// <summary>把可空字符串集合投影为 O(1) 查找集合；null/空集合统一返回空集合（表示无该层限制）。</summary>
    private static IReadOnlySet<string> ToToolSet(IEnumerable<string>? tools) {
        if (tools is null)
            return FrozenSet<string>.Empty;

        var set = tools.Where(static t => !string.IsNullOrWhiteSpace(t))
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        return set.Count > 0 ? set : FrozenSet<string>.Empty;
    }

    /// <summary>
    /// 处理权限待确认 — 调用 IPermissionConfirmationHandler.Confirm,用户允许则重新执行管道
    /// 确认逻辑统一在此处,QueryEngine 子代理与主代理路径都经过这里
    /// </summary>
    internal async Task<ToolResult> HandlePendingConfirmationAsync(
        string toolName,
        Dictionary<string, JsonElement> arguments,
        IToolHandler handler,
        ToolProgressCallback? onProgress,
        PermissionMode currentMode,
        ITelemetrySpan? span,
        ToolExecutionEntity executionEntity,
        ToolExecutionContext context,
        CancellationToken cancellationToken) {
        var prompt = context.PermissionConfirmationPrompt ?? "需要确认";
        if (currentMode == PermissionMode.Unattended) return DenyUnattendedPending(toolName, prompt, arguments, context);
        if (_confirmationHandler is null) return DenyWithoutConfirmationHandler(toolName, context, arguments);
        var pendingTicket = _pendingConfirmations?.Enqueue(SubAgentContext.Current?.AgentId, toolName, prompt, arguments);
        PermissionConfirmResult confirmResult;
        try {
            confirmResult = await _confirmationHandler.ConfirmAsync(toolName, prompt, context.PermissionRuleContent, cancellationToken).ConfigureAwait(false);
        } catch {
            ResolvePendingTicket(pendingTicket, PendingConfirmationDecision.Defer);
            throw;
        }
        var action = confirmResult.Action;
        ResolvePendingTicket(pendingTicket, action switch {
            PermissionConfirmAction.Allow or PermissionConfirmAction.AlwaysAllow => PendingConfirmationDecision.Approve,
            _ => PendingConfirmationDecision.Deny
        });
        if (action != PermissionConfirmAction.Allow && action != PermissionConfirmAction.AlwaysAllow)
            return BuildPermissionDeniedResult(confirmResult, toolName, context, arguments);
        if (action == PermissionConfirmAction.AlwaysAllow) {
            var ruleContent = ResolveAlwaysAllowRuleContent(context, arguments);
            await _permissionManager.ApproveToolPermanentlyAsync(toolName, ruleContent, cancellationToken).ConfigureAwait(false);
        }
        _logger.LogInformation("用户确认允许工具执行: {ToolName}", toolName);
        return await ExecuteApprovedRetryAsync(toolName, arguments, handler, onProgress, currentMode, span,
            executionEntity, context, confirmResult, cancellationToken).ConfigureAwait(false);
    }

    private ToolResult DenyUnattendedPending(string toolName, string prompt, Dictionary<string, JsonElement> arguments, ToolExecutionContext context) {
        var deferredTicket = _pendingConfirmations?.Enqueue(SubAgentContext.Current?.AgentId, toolName, prompt, arguments);
        ResolvePendingTicket(deferredTicket, PendingConfirmationDecision.Defer);
        _logger.LogWarning("无人值守模式登记待确认并拒绝本轮执行: {ToolName}", toolName);
        var deferredError = ToolErrorJsonBuilder.ToToolResult(ToolErrorType.PermissionRequired,
            $"工具 '{toolName}' 需要确认，但当前是无人值守/后台执行：已登记待确认事项，本轮不执行。请在前台回合确认后在交互模式下重试。",
            toolName, ToolErrorCode.PermissionRequiredNoHandler);
        CompleteExecutionEntity(context);
        RaiseToolExecutionCompleted(toolName, deferredError, arguments);
        return deferredError;
    }

    private ToolResult DenyWithoutConfirmationHandler(string toolName, ToolExecutionContext context, Dictionary<string, JsonElement> arguments) {
        _logger.LogWarning("无确认处理器,工具权限待确认作为拒绝返回: {ToolName}", toolName);
        var noHandlerError = context.Result ?? ToolErrorJsonBuilder.ToToolResult(ToolErrorType.PermissionRequired, $"工具 '{toolName}' 需要确认但无确认处理器", toolName, ToolErrorCode.PermissionRequiredNoHandler);
        CompleteExecutionEntity(context);
        RaiseToolExecutionCompleted(toolName, noHandlerError, arguments);
        return noHandlerError;
    }

    private ToolResult BuildPermissionDeniedResult(
        PermissionConfirmResult confirmResult, string toolName, ToolExecutionContext context, Dictionary<string, JsonElement> arguments) {
        RecordPermissionDenied(toolName);
        _logger.LogDebug("工具执行未获批准: {ToolName} (automatic={Automatic})", toolName, confirmResult.AutomaticDenial);
        var deniedReason = confirmResult.AutomaticDenial
            ? $"当前是非交互环境（-p / 管道输入），无法弹出确认，已自动拒绝: {toolName}。" + Environment.NewLine
              + "请在交互界面重试（会弹确认），或改用不会破坏数据的等价操作。"
            : confirmResult.Feedback is null
                ? $"用户拒绝工具执行: {toolName}"
                : $"用户拒绝工具执行: {toolName}" + Environment.NewLine + $"用户对后续做法的说明: {confirmResult.Feedback}";
        var deniedError = ToolErrorJsonBuilder.ToToolResult(ToolErrorType.PermissionDenied, deniedReason, toolName, ToolErrorCode.PermissionDeniedByUser);
        CompleteExecutionEntity(context);
        RaiseToolExecutionCompleted(toolName, deniedError, arguments);
        return deniedError;
    }

    private async Task<ToolResult> ExecuteApprovedRetryAsync(
        string toolName, Dictionary<string, JsonElement> arguments, IToolHandler handler, ToolProgressCallback? onProgress,
        PermissionMode currentMode, ITelemetrySpan? span, ToolExecutionEntity executionEntity,
        ToolExecutionContext context, PermissionConfirmResult confirmResult, CancellationToken cancellationToken) {
        var retryContext = new ToolExecutionContext {
            ToolName = toolName, Arguments = arguments, Handler = handler, OnProgress = onProgress,
            AgentMode = currentMode, AllowedTools = context.AllowedTools, DeniedTools = context.DeniedTools,
            Span = span, ExecutionEntity = executionEntity, IsPermissionApprovedOnce = true,
        };
        using var approvalScope = JoinCode.Abstractions.Security.Permission.PermissionApprovalScope.EnterApprovedOnce();
        await _pipeline.ExecuteAsync(retryContext, cancellationToken).ConfigureAwait(false);
        if (retryContext.Result is not null) {
            AppendAcceptFeedback(retryContext.Result, confirmResult.Feedback);
            ApplyQuotaWarning(toolName, retryContext.Result);
            CompleteExecutionEntity(retryContext);
            RaiseToolExecutionCompleted(toolName, retryContext.Result, arguments);
            return retryContext.Result;
        }
        _logger.LogError("Tool {ToolName} retry pipeline completed without result", toolName);
        var retryNoResultError = ToolErrorJsonBuilder.ToToolResult(ToolErrorType.NoResult, $"Tool '{toolName}' execution produced no result.", toolName, ToolErrorCode.ExecutionFailedNoResult);
        CompleteExecutionEntity(retryContext);
        RaiseToolExecutionCompleted(toolName, retryNoResultError, arguments);
        return retryNoResultError;
    }

    /// <summary>
    /// AlwaysAllow 的作用域规则内容（TASK158 — 单一规则来源）：
    /// Shell command → "command:*" 前缀；否则沿用确认上下文里的内容规则（WebFetch domain:host）；
    /// 都没有返回 null（工具级规则）。
    /// </summary>
    /// <param name="context">工具执行上下文（携带 PermissionRuleContent）。</param>
    /// <param name="arguments">工具调用参数（Shell 类 command 字段）。</param>
    /// <returns>规则内容；null = 工具级。</returns>
    private static string? ResolveAlwaysAllowRuleContent(
        ToolExecutionContext context,
        IReadOnlyDictionary<string, JsonElement> arguments) {
        var command = PermissionRuleParser.ExtractCommand(arguments);
        if (command is not null) {
            return $"{command}:*";
        }

        return string.IsNullOrEmpty(context.PermissionRuleContent) ? null : context.PermissionRuleContent;
    }

    /// <summary>结算待确认票据 — 无队列/无票据时静默跳过；票据只结算一次。</summary>
    private void ResolvePendingTicket(PendingConfirmationItem? ticket, PendingConfirmationDecision decision) {
        if (ticket is null || _pendingConfirmations is null)
            return;

        _pendingConfirmations.TryResolve(ticket.Id, decision);
    }

    /// <summary>
    /// 允许时把用户补充说明追加为工具结果末尾的文本内容（TASK069-P3 — 对齐基准
    /// <c>toolExecution.ts:1417-1429</c>：允许附带的 acceptFeedback 作为独立 text content block
    /// 追加在工具结果之后，模型按说明继续做）。无说明时不改结果（现状零变化）。
    /// </summary>
    /// <param name="result">工具执行结果。</param>
    /// <param name="feedback">用户补充说明（null 表示未填写）。</param>
    private static void AppendAcceptFeedback(ToolResult result, string? feedback) {
        if (feedback is null) {
            return;
        }

        result.Content.Add(new ToolContent { Type = ToolContentType.Text, Text = feedback });
    }

    private void RecordPermissionDenied(string toolName) {
        if (_telemetryService is null) return;

        var counter = _telemetryService.GetCounter("tool.permission.denied", "count", "Tool permission denied count");
        counter.Add(1, new Dictionary<string, string> { ["tool"] = toolName });
    }

    private static void CompleteExecutionEntity(ToolExecutionContext context) {
        if (context.ExecutionEntity is not { } entity) return;

        entity.CompletedAt = DateTime.UtcNow;
        ToolExecutionEntity.Registry.TransitionLifecycle(entity.ObjectId, EntityLifecycle.Completed);
        entity.IsError = context.Result?.IsError ?? true;
        entity.ResultSummary = context.Result?
            .Content?.FirstOrDefault(c => c.Type == ToolContentType.Text)?
            .Text;

        BackfillEntityMetadata(entity, context.Result?.EntityMetadata);
    }

    /// <summary>
    /// 从 ToolResult.EntityMetadata 回填子类 Entity 特有字段
    /// Key 约定: exit_code, process_id, http_status_code, content_length, interrupted, background_task_id
    /// </summary>
    private static void BackfillEntityMetadata(ToolExecutionEntity entity, List<EntityMetadataEntry>? metadata) {
        if (metadata is null || metadata.Count == 0) return;

        var dict = new Dictionary<string, EntityMetadataEntry>(metadata.Count, StringComparer.Ordinal);
        foreach (var m in metadata)
            dict.TryAdd(m.Key, m);

        switch (entity) {
            case BashProcessEntity bash:
            if (dict.TryGetValue("exit_code", out var exitCodeEntry) && exitCodeEntry.IntValue is int exitCode)
                bash.ExitCode = exitCode;
            if (dict.TryGetValue("process_id", out var processIdEntry) && processIdEntry.IntValue is int processId)
                bash.ProcessId = processId;
            if (dict.TryGetValue("interrupted", out var interruptedEntry) && interruptedEntry.BoolValue == true)
                bash.Status = BashProcessStatus.TimedOut;
            else if (bash.ExitCode.HasValue)
                bash.Status = BashProcessStatus.Exited;
            break;

            case WebFetchEntity web:
            if (dict.TryGetValue("http_status_code", out var httpStatusEntry) && httpStatusEntry.IntValue is int statusCode)
                web.HttpStatusCode = statusCode;
            if (dict.TryGetValue("content_length", out var contentLengthEntry) && contentLengthEntry.LongValue is long contentLength)
                web.ContentLength = contentLength;
            break;
        }
    }

    /// <summary>
    /// 记录工具调用配额并在高频时注入强烈重复性警告提示 — 不拒绝调用，仅让 AI 嫌烦主动换工具
    /// </summary>
    private static void ApplyQuotaWarning(string toolName, ToolResult result) {
        ToolQuotaService.RecordCall(toolName);
        if (!ToolQuotaService.ShouldWarn(toolName)) return;
        var warning = ToolQuotaService.GetWarningPrompt(toolName);
        result.Content.Add(new ToolContent {
            Type = ToolContentType.Text,
            Text = warning
        });
    }

    private void RaiseToolExecutionCompleted(
        string toolName,
        ToolResult? result,
        Dictionary<string, JsonElement> arguments,
        string? errorMessage = null) {
        var isError = result?.IsError ?? true;
        // ADR 0266：统一执行出口登记错误信号，供 tool_exposure.yaml 的 on_error 门控判定暴露面。
        ToolExposureRuntime.RecordToolResult(toolName, isError);
        var resolvedErrorMessage = errorMessage ?? result?.Content?.FirstOrDefault(c => c.Type == ToolContentType.Text)?.Text;
        if (isError) {
            // 所有返回给 AI 的工具/MCP 错误结果都在统一出口落一条错误遥测，避免只写日志或只上屏、无法用于修 bug
            _telemetryService.RecordError(
                "tool",
                resolvedErrorMessage ?? $"Tool '{toolName}' failed without error message.",
                new Dictionary<string, string> {
                    ["tool"] = toolName,
                    ["error_code"] = result?.ErrorCode ?? "unknown",
                    ["phase"] = "result",
                });
        }

        Supervise(toolName, result, arguments);
        ToolExecutionCompleted?.Invoke(this, new ToolExecutionCompletedEventArgs {
            ToolName = toolName,
            IsError = isError,
            ErrorMessage = resolvedErrorMessage,
            Duration = TimeSpan.Zero,
            Arguments = arguments
        });
    }

    /// <summary>
    /// 执行后监督：结果里出现凭据特征时登记待复核票据（立即 Defer，不阻塞本轮）。
    /// 结果已经返回给模型，监督只做可见性与后续处置提醒，不改变工具结果。
    /// </summary>
    private void Supervise(string toolName, ToolResult? result, Dictionary<string, JsonElement> arguments) {
        if (result is null) {
            return;
        }
        var reason = ToolExecutionSupervisor.Inspect(result);
        if (reason is null) {
            return;
        }

        var ticket = _pendingConfirmations?.Enqueue(SubAgentContext.Current?.AgentId, toolName, reason, arguments);
        if (ticket is not null && _pendingConfirmations is not null) {
            _pendingConfirmations.TryResolve(ticket.Id, PendingConfirmationDecision.Defer);
        }
        _logger.LogWarning("执行后监督发现疑似凭据输出: {ToolName}", toolName);
        Diag.WriteLine($"[TOOL-SUPERVISOR] secret-in-output tool={toolName} ticket={ticket?.Id ?? "(none)"}");
    }
}

/// <summary>
/// 工具执行完成事件参数
/// </summary>
public sealed class ToolExecutionCompletedEventArgs : EventArgs {
    /// <summary>工具名称</summary>
    public required string ToolName { get; init; }

    /// <summary>是否执行错误</summary>
    public required bool IsError { get; init; }

    /// <summary>错误消息（成功时为 null）</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>执行耗时</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>工具参数</summary>
    public Dictionary<string, JsonElement> Arguments { get; init; } = [];
}