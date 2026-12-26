namespace Tools.Handlers;

/// <summary>
/// Agent 后台 Spawn 中间件 — 当 RunInBackground=true 时，使用 SpawnAgentAsync 启动后台代理
/// 对齐 TS: 后台模式 fire-and-forget
/// </summary>
public sealed partial class AgentBackgroundSpawnMiddleware : ServiceEntity, IAgentToolMiddleware {

    /// <summary>
    /// 构造 Agent 后台 Spawn 中间件
    /// </summary>
    /// <param name="agentService">代理服务，提供后台 spawn 能力</param>
    /// <param name="telemetryService">可选遥测服务</param>
    /// <param name="logger">可选日志记录器</param>
    public AgentBackgroundSpawnMiddleware(IAgentService agentService, ITelemetryService? telemetryService = null, ILogger<AgentBackgroundSpawnMiddleware>? logger = null) {
        _agentService = agentService;
        _telemetryService = telemetryService;
        _logger = logger;
    }
    private readonly IAgentService _agentService;
    private readonly ITelemetryService? _telemetryService;
    private readonly ILogger<AgentBackgroundSpawnMiddleware>? _logger;

    /// <summary>
    /// 默认后台启动后的有界同步等待预算（ADR 0172 P4）— 预算内跑完照旧返回结果，
    /// 超时则只回句柄、由完成事件唤醒主代理，绝不让工具调用整轮阻塞到子代理自然结束。
    /// </summary>
    public TimeSpan SyncWaitBudget { get; set; } = FeatureFlagCatalog.GetTimeSpan("AgentBackgroundSpawnMiddleware.SyncWaitBudgetMs");

    /// <inheritdoc />
    public int Order => OrderIndex.Default.OrderOf("agent_tool_middlewares", nameof(AgentBackgroundSpawnMiddleware));

    /// <summary>ADR 0253：全前台子代理域开启时强制前台（覆盖显式 run_in_background=true）并记日志；否则维持「未指定默认后台」。</summary>
    /// <param name="context">Agent 工具上下文。</param>
    /// <returns>实际使用的后台标志。</returns>
    private bool ResolveRunInBackground(AgentToolContext context) {
        if (!JccExecutionMode.ForegroundSubagents)
            return context.RunInBackground ?? true;
        if (context.RunInBackground == true) {
            _logger?.LogInformation("[ALL-FOREGROUND] 忽略显式 run_in_background=true，改走前台同步执行: {Description}", context.Description);
            Diag.WriteLine($"[ALL-FOREGROUND] agent tool 忽略显式 run_in_background=true description={context.Description}");
        }
        return false;
    }

    /// <inheritdoc />
    public async Task InvokeAsync(AgentToolContext context, MiddlewareDelegate<AgentToolContext> next, CancellationToken ct) {
        // ADR 0172 P4：未显式指定时默认后台 —— 执行权在后台，前台只负责展示；
        // 只有调用方明确说自己要在下一步用结果（run_in_background=false）才走同步流式
        var runInBackground = ResolveRunInBackground(context);
        var spawnOptions = new AgentSpawnOptions {
            Description = context.Description,
            Prompt = context.Prompt,
            Role = context.SubagentRole,
            Variant = context.SubagentVariant,
            RunInBackground = runInBackground,
            IsolationMode = AgentIsolationModeExtensions.FromValue(context.Isolation) ?? AgentIsolationMode.None,
            MemoryScope = AgentMemoryScopeExtensions.FromValue(context.Memory),
            Model = context.Model,
            Name = context.Name,
            Cwd = context.Cwd
        };

        if (!runInBackground) {
            // 非后台模式，将 spawnOptions 存入上下文供后续中间件使用
            context.SpawnOptions = spawnOptions;
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        // 后台模式: 统一走后台执行策略 — 拒绝交互工具 + 固定 Unattended
        // ADR 0172 P4：显式 run_in_background=true 是"fire-and-forget async agent"，沿用严格白名单；
        // 默认后台（调用方没表态）只是"别让工具调用整轮阻塞"，不能顺手把子代理的工具域收窄
        // （否则 git/其它父代理工具会突然消失，任务失败却不报错）。
        spawnOptions = context.RunInBackground is true
            ? spawnOptions with {
                AllowedTools = BackgroundExecutionPolicy.AllowedTools,
                DeniedTools = BackgroundExecutionPolicy.DeniedTools,
                PermissionMode = BackgroundExecutionPolicy.ModeValue
            }
            : spawnOptions with {
                AllowedTools = BackgroundExecutionPolicy.PreserveToolsExceptDenied(spawnOptions.AllowedTools),
                DeniedTools = BackgroundExecutionPolicy.DeniedTools,
                PermissionMode = BackgroundExecutionPolicy.ModeValue
            };

        // 后台模式: 使用原有 SpawnAgentAsync（fire-and-forget）
        var agent = await _agentService.SpawnAgentAsync(spawnOptions, ct).ConfigureAwait(false);

        // 前台只做展示：后台 spawn 也必须即时发射 AgentStarted，
        // 否则默认后台之后 GUI 运行面板看不到这一行（fork/teammate 路径早已即时发射）
        EmitAgentStarted(agent, context);

        // 有界同步等待：短任务照旧把结果还给主代理，长任务立刻交还句柄（ADR 0172 P4）
        if (await TryAwaitCompletionAsync(AgentId.From(agent.Id), ct).ConfigureAwait(false) is { } completed) {
            context.Result = BuildCompletedResult(agent, completed);
            return;
        }

        context.BackgroundSpawnResult = BuildBackgroundSpawnResult(agent);
        context.Result = context.BackgroundSpawnResult;
        // 短路 — 后台模式不需要流式执行和 handoff
    }

    private ToolResult BuildCompletedResult(
        JoinCode.Abstractions.Interfaces.AgentInfo agent, JoinCode.Abstractions.Interfaces.AgentResult completed) {
        var completedText = new StringBuilder();
        completedText.AppendLine(completed.Success ? "Agent finished within the wait budget" : "Agent failed");
        completedText.AppendLine($"Agent ID: {agent.Id}");
        completedText.AppendLine($"Description: {agent.Description}");
        completedText.AppendLine();
        completedText.AppendLine(completed.Success ? completed.Output : completed.Error ?? "Unknown error");
        ToolTelemetryHelper.RecordToolCount(_telemetryService, "agent.handler.count", "spawn", completed.Success);
        return ToolResultBuilder.Success().WithText(completedText.ToString()).Build();
    }

    private ToolResult BuildBackgroundSpawnResult(JoinCode.Abstractions.Interfaces.AgentInfo agent) {
        var response = new StringBuilder();
        response.AppendLine("Agent launched in background");
        response.AppendLine($"Agent ID: {agent.Id}");
        response.AppendLine($"Description: {agent.Description}");

        if (agent.Role != default || agent.Variant.HasValue) {
            response.AppendLine($"Type: {agent.Variant?.ToValue() ?? agent.Role.ToValue()}");
        }

        if (agent.IsolationMode != AgentIsolationMode.None) {
            response.AppendLine($"Isolation: {agent.IsolationMode}");
        }

        response.AppendLine();
        response.AppendLine("Status: async_launched");
        response.AppendLine($"Agent is running in the background (wait budget {FormatBudget()} elapsed). You will be notified when it completes; do not wait on it again.");
        response.AppendLine($"Use {AgentToolName.AgentStatus.ToValue()} to query agent status, or {AgentToolName.AgentRunning.ToValue()} to see all running agents.");

        ToolTelemetryHelper.RecordToolCount(_telemetryService, "agent.handler.count", "spawn", true);
        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 在预算内等待子代理完成 — 超时/取消返回 null，让调用方交还句柄而不是继续空等
    /// <para>
    /// 等待用独立的超时任务竞争，**不取消** 代理本身：
    /// 预算用尽只是"这一轮不再等"，后台代理仍在跑，完成事件仍会唤醒主代理。
    /// </para>
    /// </summary>
    /// <param name="agentId">子代理 ID</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预算内完成则返回结果；否则返回 null</returns>
    private async Task<JoinCode.Abstractions.Interfaces.AgentResult?> TryAwaitCompletionAsync(AgentId agentId, CancellationToken ct) {
        var budget = SyncWaitBudget;
        if (budget <= TimeSpan.Zero)
            return null;

        var waitTask = _agentService.WaitForAgentAsync(agentId, CancellationToken.None);
        var delayTask = Task.Delay(budget, ct);
        var winner = await Task.WhenAny(waitTask, delayTask).ConfigureAwait(false);
        if (winner != waitTask) {
            _ = waitTask.ContinueWith(
                t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return null;
        }

        try {
            return await waitTask.ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[AgentBackgroundSpawn] 等待子代理 {AgentId} 完成时失败", agentId);
            return new JoinCode.Abstractions.Interfaces.AgentResult {
                AgentId = agentId,
                Success = false,
                Output = string.Empty,
                Error = ex.Message,
            };
        }
    }

    /// <summary>预算的可读写法 — 写进工具结果，便于主代理判断"等多久算超时"</summary>
    private string FormatBudget() =>
        SyncWaitBudget.TotalMinutes >= 1
            ? $"{(int)SyncWaitBudget.TotalMinutes}m{SyncWaitBudget.Seconds}s"
            : $"{SyncWaitBudget.TotalSeconds:0}s";

    /// <summary>
    /// 向主事件流即时发射 AgentStarted — 无通道作用域（CLI 纯文本等无展示消费方）时自然跳过；
    /// 子代理内部活动不回流（后台只交终态/通知），但"这一行存在"必须可见
    /// </summary>
    private static void EmitAgentStarted(JoinCode.Abstractions.Interfaces.AgentInfo agent, AgentToolContext context) {
        var name = context.Name ?? agent.Variant?.ToValue() ?? "subagent";
        JoinCode.Abstractions.LLM.Chat.SubAgentEventChannel.Current?.Emit(
            JoinCode.Abstractions.LLM.Chat.ChatStreamEvent.AgentStarted(
                AgentId.From(agent.Id),
                name: name,
                description: agent.Description,
                role: agent.Role.ToValue()));
    }
}