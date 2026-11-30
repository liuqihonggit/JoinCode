namespace JoinCode.Adapters;

/// <summary>
/// AgentStreamChunk → ChatStreamEvent 适配器。
/// 先映射为 <see cref="QueryStreamChunk"/>，再复用 <see cref="QueryStreamChunkAdapter"/> 的唯一事件 switch，
/// 避免 Agent/Query 两条链路各自维护一份事件映射。
/// </summary>
public static class AgentStreamChunkAdapter {
    /// <summary>
    /// 将 AgentStreamChunk 转换为 ChatStreamEvent，无对应映射时返回 null。
    /// </summary>
    public static ChatStreamEvent? ToChatStreamEvent(AgentStreamChunk chunk) {
        ArgumentNullException.ThrowIfNull(chunk);

        return QueryStreamChunkAdapter.ToChatStreamEvent(new QueryStreamChunk {
            Type = chunk.Type,
            Content = chunk.Content,
            ThinkingContent = chunk.ThinkingContent,
            ToolName = chunk.ToolName,
            ToolCallId = chunk.ToolCallId,
            ToolArguments = chunk.ToolArguments,
            ToolCallNumber = chunk.ToolCallNumber,
            ToolResult = chunk.ToolResult,
            ToolResultText = chunk.ToolResultText,
            IsToolError = chunk.IsToolError,
            ToolErrorCode = chunk.ToolErrorCode,
            StructuredPatch = chunk.StructuredPatch,
            ProgressMessage = chunk.ProgressMessage,
            ProgressType = chunk.ProgressType,
            LoopTriggerCount = chunk.LoopTriggerCount,
            LoopStartIndex = chunk.LoopStartIndex,
            ExecutionTimeMs = chunk.ExecutionTimeMs,
            Usage = chunk.Usage,
            ModelId = chunk.ModelId,
            StopReason = chunk.StopReason,
            TotalTurns = chunk.TotalTurns,
            CostUsd = chunk.CostUsd,
            StructuredOutput = chunk.StructuredOutput
        });
    }
}
