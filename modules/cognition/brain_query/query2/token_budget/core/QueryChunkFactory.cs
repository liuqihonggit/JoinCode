namespace Core.Query;

internal static class QueryChunkFactory {


    /// <summary>
    /// 构建达到最大工具调用次数限制的错误 chunk — 纯函数（TASK031 阶段2.1 提取）
    /// </summary>
    /// <param name="maxIterations">最大迭代次数</param>
    /// <returns>错误类型的 QueryStreamChunk</returns>
    internal static QueryStreamChunk BuildMaxIterationErrorChunk(int maxIterations) {
        return new QueryStreamChunk {
            Type = AgentStreamChunkType.Error,
            Content = $"达到最大工具调用次数限制 ({maxIterations})",
            StopReason = "error_max_turns"
        };
    }

    /// <summary>
    /// 构建重试耗尽的错误 chunk — 纯函数（TASK031 阶段2.1 提取）
    /// </summary>
    /// <param name="maxRetries">最大重试次数</param>
    /// <returns>错误类型的 QueryStreamChunk</returns>
    internal static QueryStreamChunk BuildRetryExhaustedErrorChunk(int maxRetries) {
        return new QueryStreamChunk {
            Type = AgentStreamChunkType.Error,
            Content = $"执行失败，已达到最大重试次数 ({maxRetries})",
            StopReason = "error_max_retries"
        };
    }

    /// <summary>
    /// 构建结构化输出重试耗尽的错误 chunk — 对齐 TS error_max_structured_output_retries
    /// </summary>
    /// <param name="maxRetries">合成工具最大重试次数</param>
    /// <returns>错误类型的 QueryStreamChunk</returns>
    internal static QueryStreamChunk BuildStructuredOutputRetryExhaustedErrorChunk(int maxRetries) {
        return new QueryStreamChunk {
            Type = AgentStreamChunkType.Error,
            Content = $"Structured output validation failed after {maxRetries} attempts",
            StopReason = "error_max_structured_output_retries"
        };
    }

    /// <summary>
    /// 构建查询完成的 chunk — 纯函数（TASK031 阶段2.1 提取；TASK063 P7 补 usage 透传）
    /// </summary>
    /// <param name="content">完成内容</param>
    /// <param name="elapsedMs">LLM API 调用累计耗时毫秒（duration_api_ms）</param>
    /// <param name="totalToolCalls">总工具调用次数</param>
    /// <param name="totalTurns">LLM 调用轮次数（对齐 ClaudeCode SDK num_turns 语义）</param>
    /// <param name="costUsd">USD 成本</param>
    /// <param name="cacheSafeParams">缓存安全参数</param>
    /// <param name="usage">累计 token 用量 — 沿链透传到子代理 AgentFinished 事件（P7 完成态权威校正数据源）</param>
    /// <param name="stopReason">查询终止原因（end_turn/max_tokens/content_filter/tool_calls），null 默认 end_turn</param>
    /// <param name="modelId">模型标识（从流式 chunk 提取），null = 未提供</param>
    /// <param name="structuredOutput">结构化输出数据（合成工具验证通过时携带），null = 无结构化输出</param>
    /// <returns>完成类型的 QueryStreamChunk</returns>
    internal static QueryStreamChunk BuildCompletionChunk(string content, long elapsedMs, int totalToolCalls, int totalTurns, decimal costUsd, JoinCode.Abstractions.LLM.Chat.CacheSafeParams? cacheSafeParams, JoinCode.Abstractions.LLM.Chat.TokenUsage? usage = null, string? stopReason = null, string? modelId = null, System.Text.Json.JsonElement? structuredOutput = null) {
        return new QueryStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = content,
            StopReason = stopReason ?? "end_turn",
            ExecutionTimeMs = elapsedMs,
            TotalToolCalls = totalToolCalls,
            TotalTurns = totalTurns,
            CostUsd = costUsd,
            CacheSafeParams = cacheSafeParams,
            Usage = usage,
            ModelId = modelId,
            StructuredOutput = structuredOutput
        };
    }

    /// <summary>将 OpenAI finish_reason 映射为查询域 StopReason</summary>
    internal static string? MapFinishReasonToStopReason(string? finishReason) => finishReason switch {
        "stop" => "end_turn",
        "length" => "max_tokens",
        "content_filter" => "content_filter",
        "tool_calls" => "tool_use",
        _ => null
    };


    /// <summary>
    /// 工具调用结束事件构造（TASK108 Q7）— 结构化补丁必须随事件下发：
    /// 此前内联构造漏了 <see cref="ToolResult.StructuredPatch"/>，Edit/Write 的 diff 预览在 TUI 永远为空
    /// （FileToolHandlers 填了 patch，但事件不带，下游 <c>ProjectPatch</c> 全链路拿不到）。
    /// </summary>
    internal static QueryStreamChunk BuildToolCallEndChunk(string toolName, ToolCallId? toolCallId, ToolResult toolResult, int callNumber) => new() {
        Type = AgentStreamChunkType.ToolCallEnd,
        ToolName = toolName,
        ToolCallId = toolCallId,
        ToolResult = toolResult,
        ToolResultText = ExtractToolResultText(toolResult),
        IsToolError = toolResult.IsError,
        StructuredPatch = toolResult.StructuredPatch,
        ToolCallNumber = callNumber,
    };

    /// <summary>
    /// 从 ToolResult 提取纯文本结果 — 错误结果加 "Error: " 前缀，跳过图片等多模态内容
    /// </summary>
    internal static string ExtractToolResultText(ToolResult result) {
        var textContents = new List<string>();
        foreach (var c in result.Content) {
            if (result.IsError) {
                if (!string.IsNullOrEmpty(c.Text))
                    textContents.Add($"Error: {c.Text}");
            } else if (!string.IsNullOrEmpty(c.Text)) {
                textContents.Add(c.Text);
            }
        }
        return string.Join("\n", textContents);
    }
}
