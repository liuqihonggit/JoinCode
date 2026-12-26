namespace Tools.Handlers;

/// <summary>
/// Agent Fork 判断中间件 — 当 subagent_type 为空且 ForkManager 可用时，走 fork 路径
/// 对齐 TS: 省略 subagent_type 时 fork 自己，继承完整对话上下文
/// </summary>
public sealed partial class AgentForkMiddleware : ServiceEntity, IAgentToolMiddleware {

    /// <summary>
    /// 构造 Agent Fork 判断中间件
    /// </summary>
    /// <param name="subAgentContextAccessor">子代理上下文访问器，获取当前会话和缓存参数</param>
    /// <param name="forkManager">可选 fork 管理器，用于 fork 当前代理</param>
    /// <param name="telemetryService">可选遥测服务</param>
    /// <param name="teammateExecutor">可选进程内 teammate 执行器，优先于 fork 路径</param>
    /// <param name="worktreeDecisionPolicy">可选 worktree 决策策略，未显式传 isolation 时决定 Teammate 隔离模式</param>
    /// <param name="worktreeManager">可选 worktree 管理器，提供全局隔离开关状态</param>
    /// <param name="contextManager">可选会话上下文，提供"当前会话"（切换会话后仍准确）</param>
    public AgentForkMiddleware(
        ISubAgentContextAccessor subAgentContextAccessor,
        IForkSubAgentManager? forkManager = null,
        ITelemetryService? telemetryService = null,
        IInProcessTeammateTaskExecutor? teammateExecutor = null,
        IWorktreeDecisionPolicy? worktreeDecisionPolicy = null,
        IAgentWorktreeManager? worktreeManager = null,
        IChatContextManager? contextManager = null) {
        _subAgentContextAccessor = subAgentContextAccessor;
        _forkManager = forkManager;
        _telemetryService = telemetryService;
        _teammateExecutor = teammateExecutor;
        _worktreeDecisionPolicy = worktreeDecisionPolicy;
        _worktreeManager = worktreeManager;
        _contextManager = contextManager;
    }
    private readonly IForkSubAgentManager? _forkManager;
    private readonly ITelemetryService? _telemetryService;
    private readonly ISubAgentContextAccessor _subAgentContextAccessor;
    private readonly IInProcessTeammateTaskExecutor? _teammateExecutor;
    private readonly IWorktreeDecisionPolicy? _worktreeDecisionPolicy;
    private readonly IAgentWorktreeManager? _worktreeManager;
    private readonly IChatContextManager? _contextManager;

    /// <summary>
    /// 解析子代理应归属的会话 — 优先级：当前子代理上下文（最精确，子代理里再派子代理时是父会话）
    /// &gt; 聊天会话（切换会话后仍准确） &gt; 进程默认会话。
    /// <para>
    /// 主代理回合内没有子代理上下文，若只兜到进程默认会话，用户切换会话后派出的子代理
    /// 会记在旧会话上：GUI 面板按当前会话过滤看不到，托管任务完成也唤不醒正确会话（ADR 0173）。
    /// </para>
    /// </summary>
    private SessionId ResolveSessionId() {
        var subAgentSessionId = _subAgentContextAccessor.Current?.SessionId;
        if (subAgentSessionId is { IsEmpty: false }) return subAgentSessionId.Value;
        var managerSessionId = _contextManager?.SessionId;
        if (managerSessionId is { IsEmpty: false }) return managerSessionId.Value;
        return JoinCode.Abstractions.Ids.SessionId.From(global::Core.Utils.SessionIdFactory.DefaultSessionId);
    }


    /// <inheritdoc />
    public int Order => OrderIndex.Default.OrderOf("agent_tool_middlewares", nameof(AgentForkMiddleware));

    /// <inheritdoc />
    public async Task InvokeAsync(AgentToolContext context, MiddlewareDelegate<AgentToolContext> next, CancellationToken ct) {
        // SubagentType 非空 → 不走 fork/teammate，交给后续中间件
        if (!string.IsNullOrEmpty(context.SubagentType)) {
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        // 优先走 teammate 路径（支持 Interrupt 中断 + idle 恢复，对齐 TS 原版 inProcessRunner）
        // ADR 0253：全前台子代理域开启且 fork 管理器可用时跳过 teammate（其连续模式恒异步），改走 fork 同步路径。
        var allForeground = JccExecutionMode.ForegroundSubagents;
        if (_teammateExecutor is not null && !(allForeground && _forkManager is not null)) {
            if (allForeground)
                Diag.WriteLine("[ALL-FOREGROUND] WARN 全前台但 IForkSubAgentManager 不可用，teammate 路径保持异步");
            await ExecuteTeammatePathAsync(context, ct).ConfigureAwait(false);
            return;
        }

        // 回退 fork 路径
        if (_forkManager is not null) {
            await ExecuteForkPathAsync(context, ct).ConfigureAwait(false);
            return;
        }

        await next(context, ct).ConfigureAwait(false);
    }

    private async Task ExecuteTeammatePathAsync(AgentToolContext context, CancellationToken ct) {
        if (_teammateExecutor is null) return;

        var teammateId = TeammateId.From($"teammate-{Guid.NewGuid():N}");
        var sessionId = ResolveSessionId();

        var definition = new InProcessTeammateDefinition {
            TaskId = TaskId.From(teammateId.Value),
            TeammateId = teammateId,
            Task = context.Prompt,
            ParentSessionId = sessionId,
            ContinuousMode = true,
            MaxIterations = 200,
            IsolationMode = ResolveTeammateIsolationMode(context.Isolation)
        };

        await _teammateExecutor.ExecuteTeammateAsync(definition, ct).ConfigureAwait(false);

        JoinCode.Abstractions.LLM.Chat.SubAgentEventChannel.Current?.Emit(
            JoinCode.Abstractions.LLM.Chat.ChatStreamEvent.AgentStarted(
                AgentId.From(teammateId.Value),
                name: "teammate",
                description: context.Prompt,
                role: AgentRole.Coordinator.ToValue()));

        var response = new StringBuilder();
        response.AppendLine("Teammate sub-agent launched");
        response.AppendLine($"TeammateId: {teammateId}");
        response.AppendLine($"Instructions: {context.Prompt}");
        response.AppendLine();
        response.AppendLine("Status: async_launched");
        response.AppendLine("Teammate sub-agent is running in the background. You will be notified when it completes.");

        ToolTelemetryHelper.RecordToolCount(_telemetryService, "agent.handler.count", "teammate", true);
        context.ForkResult = ToolResultBuilder.Success()
            .WithText(response.ToString())
            .Build();
        context.Result = context.ForkResult;
    }

    /// <summary>
    /// 解析 Teammate 隔离模式 — 优先级: 显式 isolation > WorktreeDecisionPolicy.Decide > None
    /// </summary>
    private AgentIsolationMode ResolveTeammateIsolationMode(string? explicitIsolation) {
        var explicitMode = AgentIsolationModeExtensions.FromValue(explicitIsolation);
        if (explicitMode is not null)
            return explicitMode.Value;

        if (_worktreeDecisionPolicy is null || _worktreeManager is null)
            return AgentIsolationMode.None;

        var enableWorktree = _worktreeManager.IsWorktreeIsolationEnabled;
        return _worktreeDecisionPolicy.Decide(enableWorktree, ExecutorVariant.Teammate);
    }

    private async Task ExecuteForkPathAsync(AgentToolContext context, CancellationToken ct) {
        var forkManager = _forkManager ?? throw new InvalidOperationException("ForkManager not available.");

        var sessionId = ResolveSessionId();
        var parentCacheSafeParams = _subAgentContextAccessor.Current?.CacheSafeParams;
        // ADR 0253：全前台子代理域 → 同步 fork（ForkExecutionMiddleware 同步分支跑完后返回终稿）。
        var allForeground = JccExecutionMode.ForegroundSubagents;

        var forkOptions = new ForkOptions {
            ParentSessionId = sessionId,
            TaskDescription = context.Prompt,
            ShareCache = true,
            ShareContext = true,
            // 后台 fork 继承父代理工具池，但禁止交互工具 ask/confirm（父表可能含）
            UseExactTools = true,
            RunInBackground = !allForeground,
            PermissionMode = BackgroundExecutionPolicy.Mode,
            AllowedTools = [],
            DeniedTools = [.. BackgroundExecutionPolicy.DeniedTools],
            MaxIterations = 200,
            CacheSafeParams = parentCacheSafeParams,
            // 捕获当前回合的子代理事件通道 — 供后台完成时发射 AgentFinished 终态
            EventChannel = JoinCode.Abstractions.LLM.Chat.SubAgentEventChannel.Current
        };

        var result = await forkManager.ForkAsync(forkOptions, ct).ConfigureAwait(false);

        // 立即发射启动事件（此刻仍在回合作用域内，GUI 运行面板即刻出现该 fork 的卡片行）
        JoinCode.Abstractions.LLM.Chat.SubAgentEventChannel.Current?.Emit(
            JoinCode.Abstractions.LLM.Chat.ChatStreamEvent.AgentStarted(
                AgentId.From(result.ForkId.Value),
                name: "fork",
                description: context.Prompt,
                role: AgentRole.Coordinator.ToValue()));

        var response = new StringBuilder();
        if (allForeground) {
            CompleteForegroundFork(context, result);
            return;
        }

        response.AppendLine("Fork sub-agent launched");
        response.AppendLine($"ForkID: {result.ForkId}");
        response.AppendLine($"Instructions: {context.Prompt}");
        response.AppendLine();
        response.AppendLine("Status: async_launched");
        response.AppendLine("Fork sub-agent is running in the background. You will be notified when it completes.");
        response.AppendLine("Fork inherits the parent's full context and tool pool (interactive ask/confirm removed), sharing Prompt Cache.");

        ToolTelemetryHelper.RecordToolCount(_telemetryService, "agent.handler.count", "fork", true);
        context.ForkResult = ToolResultBuilder.Success()
            .WithText(response.ToString())
            .Build();
        context.Result = context.ForkResult;
    }

    /// <summary>ADR 0253：全前台 fork 直接返回终稿；失败态返回错误结果并带原因。</summary>
    /// <param name="context">Agent 工具上下文。</param>
    /// <param name="result">同步 fork 结果。</param>
    private void CompleteForegroundFork(AgentToolContext context, ForkResult result) {
        var succeeded = result.State is ForkState.Completed or ForkState.Merged;
        ToolTelemetryHelper.RecordToolCount(_telemetryService, "agent.handler.count", "fork", succeeded);
        context.ForkResult = (succeeded ? ToolResultBuilder.Success() : ToolResultBuilder.Error())
            .WithText(result.Result ?? string.Empty)
            .Build();
        context.Result = context.ForkResult;
    }

}