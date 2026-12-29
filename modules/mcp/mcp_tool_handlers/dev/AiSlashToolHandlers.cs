namespace McpToolDispatch;

/// <summary>
/// AI 主动斜杠命令通用入口（DSG084）— 仅 AiSlashInvoke 开启时注册；工具只做白名单校验与入队，
/// 回合结束后由 SessionController 在当前活会话内调用 SlashCommandRunner 执行。
/// </summary>
[McpToolDispatch(ToolCategory.Context, Optional = true)]
public partial class AiSlashToolHandlers {
    private readonly IAiSlashInvokeQueue _queue;
    private readonly IChatContextManager? _contextManager;
    private readonly ILogger<AiSlashToolHandlers>? _logger;

    /// <summary>初始化 AI 斜杠通用入口处理器。</summary>
    /// <param name="queue">AI 斜杠请求队列。</param>
    /// <param name="contextManager">当前会话上下文（取 SessionId）。</param>
    /// <param name="logger">可选日志记录器。</param>
    public AiSlashToolHandlers(
        IAiSlashInvokeQueue queue,
        IChatContextManager? contextManager = null,
        ILogger<AiSlashToolHandlers>? logger = null) {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _contextManager = contextManager;
        _logger = logger;
    }

    /// <summary>
    /// 将白名单内的斜杠命令入队到当前会话回合末执行（首个白名单命令为 compact）。
    /// </summary>
    /// <param name="command">命令名（如 compact，可带前导斜杠）。</param>
    /// <param name="arguments">命令参数原文（可选）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>入队结果文本。</returns>
    [McpTool(SystemToolNameEnumConstants.AiSlashCall,
        "Queue an allow-listed slash command (currently only compact) for in-process execution at turn end in the current session; arguments are raw command arguments.",
        "context")]
    public async Task<ToolResult> AiSlashCallAsync(
        [McpToolParameter("Allow-listed slash command name (e.g. compact, without leading slash)", Required = true)] string command,
        [McpToolParameter("Optional raw arguments for the slash command", Required = false)] string? arguments = null,
        CancellationToken cancellationToken = default) {
        try {
            if (!JccAiContextMapMode.AiSlashEnabled) {
                return ToolResultBuilder.Error().WithText("slash_call is disabled (AiSlashInvoke=0).").Build();
            }
            var sessionId = _contextManager?.SessionId ?? SessionId.From("default");
            var result = await _queue.EnqueueAsync(sessionId, command, arguments, cancellationToken).ConfigureAwait(false);
            if (!result.Accepted) {
                return ToolResultBuilder.Error().WithText(result.Message).Build();
            }
            return ToolResultBuilder.Success().WithText($"{result.State}: {result.Message}").Build();
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogError(ex, "slash_call failed");
            return ToolResultBuilder.Error().WithText($"slash_call failed: {ex.Message}").Build();
        }
    }
}
