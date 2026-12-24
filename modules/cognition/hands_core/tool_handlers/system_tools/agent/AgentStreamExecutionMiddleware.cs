namespace Tools.Handlers;

/// <summary>
/// Agent 流式执行中间件 — 前台模式使用 RunAgentStreamAsync 流式执行子智能体
/// 对齐 TS runAgent AsyncGenerator
/// </summary>
public sealed partial class AgentStreamExecutionMiddleware : ServiceEntity, IAgentToolMiddleware {

    /// <summary>
    /// 构造 Agent 流式执行中间件
    /// </summary>
    /// <param name="agentService">代理服务，提供流式执行能力</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="telemetryService">可选遥测服务</param>
    /// <param name="outputChannelManager">可选子代理输出通道管理器</param>
    public AgentStreamExecutionMiddleware(IAgentService agentService, ILogger<AgentStreamExecutionMiddleware>? logger = null, ITelemetryService? telemetryService = null, JoinCode.Abstractions.Interfaces.IAgentOutputChannelManager? outputChannelManager = null) {
        _agentService = agentService;
        _logger = logger;
        _telemetryService = telemetryService;
        _outputChannelManager = outputChannelManager;
    }
    private readonly IAgentService _agentService;
    private readonly ILogger<AgentStreamExecutionMiddleware>? _logger;
    private readonly ITelemetryService? _telemetryService;
    private readonly JoinCode.Abstractions.Interfaces.IAgentOutputChannelManager? _outputChannelManager;


    /// <inheritdoc />
    public int Order => OrderIndex.Default.OrderOf("agent_tool_middlewares", nameof(AgentStreamExecutionMiddleware));

    /// <inheritdoc />

    public async Task InvokeAsync(AgentToolContext context, MiddlewareDelegate<AgentToolContext> next, CancellationToken ct) {
        var spawnOptions = context.SpawnOptions ?? BuildSpawnOptions(context);
        AgentId? agentId = null;
        var succeeded = true;
        string? errorMessage = null;
        string? finalOutput = null;
        JoinCode.Abstractions.LLM.Chat.TokenUsage? finalUsage = null;
        var channel = JoinCode.Abstractions.LLM.Chat.SubAgentEventChannel.Current;
        var roleValue = spawnOptions.Role.ToValue();
        try {
            await foreach (var chunk in _agentService.RunAgentStreamAsync(spawnOptions, ct).ConfigureAwait(false)) {
                var isFirstChunk = agentId is null;
                agentId ??= chunk.AgentId;
                if (isFirstChunk && agentId is not null) EmitStarted(channel, spawnOptions, context, roleValue, agentId.Value);
                ProcessChunk(chunk, context, agentId, channel, ref succeeded, ref errorMessage, ref finalOutput, ref finalUsage);
            }
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            succeeded = false;
            errorMessage = ex.Message;
            _logger?.LogError(ex, "[AgentStreamExecution] Agent stream failed for {AgentType}", context.ResolvedPrimaryType);
            agentId = HandleStreamExceptionAgentId(agentId, channel, spawnOptions, context, roleValue);
        }
        FinalizeContext(context, agentId, succeeded, errorMessage, finalUsage, finalOutput, channel);
        await next(context, ct).ConfigureAwait(false);
    }

    private static AgentSpawnOptions BuildSpawnOptions(AgentToolContext context) => new() {
        Description = context.Description,
        Prompt = context.Prompt,
        Role = context.SubagentRole,
        Variant = context.SubagentVariant,
        RunInBackground = false,
        IsolationMode = AgentIsolationModeExtensions.FromValue(context.Isolation) ?? AgentIsolationMode.None,
        MemoryScope = AgentMemoryScopeExtensions.FromValue(context.Memory),
        Model = context.Model,
        Name = context.Name,
        Cwd = context.Cwd
    };

    private static void EmitStarted(JoinCode.Abstractions.LLM.Chat.SubAgentEventChannel? channel, AgentSpawnOptions spawnOptions, AgentToolContext context, string roleValue, AgentId id) {
        channel?.Emit(JoinCode.Abstractions.LLM.Chat.ChatStreamEvent.AgentStarted(
            id,
            name: spawnOptions.Name ?? context.ResolvedPrimaryType ?? context.SubagentType,
            description: spawnOptions.Description,
            role: roleValue));
    }

    private void ProcessChunk(AgentStreamChunk chunk, AgentToolContext context, AgentId? agentId, JoinCode.Abstractions.LLM.Chat.SubAgentEventChannel? channel, ref bool succeeded, ref string? errorMessage, ref string? finalOutput, ref JoinCode.Abstractions.LLM.Chat.TokenUsage? finalUsage) {
        switch (chunk.Type) {
            case AgentStreamChunkType.Content:
                context.ContentBuilder.Append(chunk.Content);
                if (BuildChunkEvent(chunk, agentId) is { } chunkEvent) channel?.Emit(chunkEvent);
                break;
            case AgentStreamChunkType.ThinkingStart:
            case AgentStreamChunkType.Thinking:
                if (BuildChunkEvent(chunk, agentId) is { } evt) channel?.Emit(evt);
                break;
            case AgentStreamChunkType.ToolCallStart:
                _logger?.LogDebug("[AgentStreamExecution] Agent {AgentId} calling tool: {ToolName}", chunk.AgentId, chunk.ToolName);
                if (BuildChunkEvent(chunk, agentId) is { } toolCallEvent) channel?.Emit(toolCallEvent);
                break;
            case AgentStreamChunkType.ToolCallEnd:
            case AgentStreamChunkType.ToolProgress:
                if (BuildChunkEvent(chunk, agentId) is { } toolProgressEvent) channel?.Emit(toolProgressEvent);
                break;
            case AgentStreamChunkType.Complete:
                context.ExecutionTimeMs = chunk.ExecutionTimeMs;
                if (chunk.Content is not null && succeeded) {
                    context.ContentBuilder.Append(chunk.Content);
                    finalOutput = chunk.Content;
                }
                finalUsage = chunk.Usage;
                break;
            case AgentStreamChunkType.Error:
                succeeded = false;
                errorMessage = chunk.Content;
                break;
        }
    }

    private static AgentId HandleStreamExceptionAgentId(AgentId? agentId, JoinCode.Abstractions.LLM.Chat.SubAgentEventChannel? channel, AgentSpawnOptions spawnOptions, AgentToolContext context, string roleValue) {
        if (agentId is not null) return agentId.Value;
        var newId = AgentId.From($"agent-error-{Guid.NewGuid():N}"[..^16]);
        EmitStarted(channel, spawnOptions, context, roleValue, newId);
        return newId;
    }

    private static void FinalizeContext(AgentToolContext context, AgentId? agentId, bool succeeded, string? errorMessage, JoinCode.Abstractions.LLM.Chat.TokenUsage? finalUsage, string? finalOutput, JoinCode.Abstractions.LLM.Chat.SubAgentEventChannel? channel) {
        context.AgentId = agentId;
        context.Succeeded = succeeded;
        context.ErrorMessage = errorMessage;
        context.SubagentUsage = finalUsage;
        if (agentId is not null) {
            channel?.Emit(JoinCode.Abstractions.LLM.Chat.ChatStreamEvent.AgentFinished(
                agentId.Value, success: succeeded, executionTimeMs: context.ExecutionTimeMs, usage: finalUsage,
                finalOutput: succeeded ? finalOutput : errorMessage));
        }
    }

    /// <summary>
    /// 根据流式块构造对应的 ChatStreamEvent — 纯计算,无副作用
    /// </summary>
    /// <param name="chunk">流式块</param>
    /// <param name="agentId">代理 ID（首块后填充）</param>
    /// <returns>对应的事件;null 表示该块无需发射事件（Thinking 空内容、Complete/Error 由主流程处理状态）</returns>
    internal static JoinCode.Abstractions.LLM.Chat.ChatStreamEvent? BuildChunkEvent(AgentStreamChunk chunk, AgentId? agentId) {
        return chunk.Type switch {
            AgentStreamChunkType.Content => new JoinCode.Abstractions.LLM.Chat.ChatStreamEvent {
                Type = JoinCode.Abstractions.LLM.Chat.ChatStreamEventType.Content,
                Content = chunk.Content,
                AgentId = agentId
            },
            AgentStreamChunkType.ThinkingStart or AgentStreamChunkType.Thinking
                when !string.IsNullOrEmpty(chunk.ThinkingContent) || !string.IsNullOrEmpty(chunk.Content)
                => new JoinCode.Abstractions.LLM.Chat.ChatStreamEvent {
                Type = JoinCode.Abstractions.LLM.Chat.ChatStreamEventType.Thinking,
                ThinkingContent = chunk.ThinkingContent ?? chunk.Content,
                AgentId = agentId
            },
            AgentStreamChunkType.ToolCallStart => new JoinCode.Abstractions.LLM.Chat.ChatStreamEvent {
                Type = JoinCode.Abstractions.LLM.Chat.ChatStreamEventType.ToolCallStart,
                ToolName = chunk.ToolName,
                ToolCallId = chunk.ToolCallId,
                ToolArguments = chunk.ToolArguments,
                AgentId = agentId
            },
            AgentStreamChunkType.ToolCallEnd => new JoinCode.Abstractions.LLM.Chat.ChatStreamEvent {
                Type = JoinCode.Abstractions.LLM.Chat.ChatStreamEventType.ToolCallEnd,
                ToolName = chunk.ToolName,
                ToolCallId = chunk.ToolCallId,
                ToolResultText = chunk.ToolResultText,
                IsToolError = chunk.IsToolError,
                StructuredPatch = chunk.StructuredPatch,
                AgentId = agentId
            },
            AgentStreamChunkType.ToolProgress => new JoinCode.Abstractions.LLM.Chat.ChatStreamEvent {
                Type = JoinCode.Abstractions.LLM.Chat.ChatStreamEventType.ToolProgress,
                ToolName = chunk.ToolName,
                ToolCallId = chunk.ToolCallId,
                ProgressType = chunk.ProgressType,
                ProgressMessage = chunk.ProgressMessage,
                AgentId = agentId
            },
            _ => null
        };
    }
}