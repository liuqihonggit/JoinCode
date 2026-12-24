namespace Infrastructure.Diagnostics;

/// <summary>工具执行 trace 的一条 JSONL 记录（DSG071）— 只含有界、脱敏后的诊断字段。</summary>
public sealed record ToolTraceRecord {
    /// <summary>UTC ISO-8601 时间。</summary>
    [JsonPropertyName("ts")] public string Ts { get; init; } = string.Empty;

    /// <summary>链路追踪 ID（优先遥测 Span / Activity，缺省为本次调用生成的 16 位十六进制）。</summary>
    [JsonPropertyName("traceId")] public TraceId TraceId { get; init; } = TraceId.Empty;

    /// <summary>Span ID（可为空）。</summary>
    [JsonPropertyName("spanId")] public SpanId? SpanId { get; init; }

    /// <summary>会话 ID（来自 SubAgentContext，可为空）。</summary>
    [JsonPropertyName("sessionId")] public SessionId? SessionId { get; init; }

    /// <summary>Agent ID（来自 SubAgentContext，可为空）。</summary>
    [JsonPropertyName("agentId")] public AgentId? AgentId { get; init; }

    /// <summary>Bot 名称（SubagentName，缺省为 AgentRole，可为空）。</summary>
    [JsonPropertyName("bot")] public string? Bot { get; init; }

    /// <summary>工具 canonical id。</summary>
    [JsonPropertyName("tool")] public string Tool { get; init; } = string.Empty;

    /// <summary>工具所属分组（来自 ToolCatalog，找不到为 unknown）。</summary>
    [JsonPropertyName("group")] public string Group { get; init; } = "unknown";

    /// <summary>工具层级（primary / secondary / plugin，找不到为 unknown）。</summary>
    [JsonPropertyName("tier")] public string Tier { get; init; } = "unknown";

    /// <summary>执行状态：ok / error / cancelled。</summary>
    [JsonPropertyName("status")] public string Status { get; init; } = "ok";

    /// <summary>结构化错误码（成功为空）。</summary>
    [JsonPropertyName("errorCode")] public string? ErrorCode { get; init; }

    /// <summary>耗时（毫秒）。</summary>
    [JsonPropertyName("durationMs")] public double DurationMs { get; init; }

    /// <summary>脱敏后的参数全文长度（截断前）。</summary>
    [JsonPropertyName("argsChars")] public int ArgsChars { get; init; }

    /// <summary>脱敏并截断后的参数预览。</summary>
    [JsonPropertyName("argsPreview")] public string ArgsPreview { get; init; } = string.Empty;

    /// <summary>结果文本全文长度（截断前）。</summary>
    [JsonPropertyName("outputChars")] public int OutputChars { get; init; }

    /// <summary>脱敏并截断后的结果预览。</summary>
    [JsonPropertyName("outputPreview")] public string OutputPreview { get; init; } = string.Empty;
}

/// <summary>按工具聚合的 trace 摘要。</summary>
public sealed record ToolTraceToolSummary {
    /// <summary>工具名。</summary>
    [JsonPropertyName("tool")] public string Tool { get; init; } = string.Empty;

    /// <summary>分组。</summary>
    [JsonPropertyName("group")] public string Group { get; init; } = string.Empty;

    /// <summary>层级。</summary>
    [JsonPropertyName("tier")] public string Tier { get; init; } = string.Empty;

    /// <summary>调用次数。</summary>
    [JsonPropertyName("calls")] public int Calls { get; init; }

    /// <summary>错误数（含取消）。</summary>
    [JsonPropertyName("errors")] public int Errors { get; init; }

    /// <summary>平均耗时（毫秒）。</summary>
    [JsonPropertyName("avgMs")] public double AvgMs { get; init; }

    /// <summary>P95 耗时（毫秒）。</summary>
    [JsonPropertyName("p95Ms")] public double P95Ms { get; init; }

    /// <summary>最大耗时（毫秒）。</summary>
    [JsonPropertyName("maxMs")] public double MaxMs { get; init; }

    /// <summary>输出总字符数。</summary>
    [JsonPropertyName("outputChars")] public long OutputChars { get; init; }
}

/// <summary>最近错误摘要。</summary>
public sealed record ToolTraceErrorSummary {
    /// <summary>工具名。</summary>
    [JsonPropertyName("tool")] public string Tool { get; init; } = string.Empty;

    /// <summary>错误码。</summary>
    [JsonPropertyName("code")] public string? Code { get; init; }

    /// <summary>耗时（毫秒）。</summary>
    [JsonPropertyName("ms")] public double Ms { get; init; }

    /// <summary>发生时刻。</summary>
    [JsonPropertyName("at")] public string At { get; init; } = string.Empty;

    /// <summary>脱敏后的结果预览。</summary>
    [JsonPropertyName("preview")] public string Preview { get; init; } = string.Empty;
}

/// <summary>给外部 AI 的诊断聚合（jcc trace summary）。</summary>
public sealed record ToolTraceSummary {
    /// <summary>参与统计的记录数。</summary>
    [JsonPropertyName("count")] public int Count { get; init; }

    /// <summary>错误总数（含取消）。</summary>
    [JsonPropertyName("errors")] public int Errors { get; init; }

    /// <summary>按工具聚合（按调用次数降序）。</summary>
    [JsonPropertyName("tools")] public IReadOnlyList<ToolTraceToolSummary> Tools { get; init; } = [];

    /// <summary>最近错误（按时间升序，最多 5 条）。</summary>
    [JsonPropertyName("recentErrors")] public IReadOnlyList<ToolTraceErrorSummary> RecentErrors { get; init; } = [];
}

/// <summary>trace 相关 DTO 的 NativeAOT JSON 源生成上下文。</summary>
[JsonSerializable(typeof(ToolTraceRecord))]
[JsonSerializable(typeof(List<ToolTraceRecord>))]
[JsonSerializable(typeof(ToolTraceSummary))]
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true)]
public sealed partial class ToolTraceJsonContext : JsonSerializerContext;