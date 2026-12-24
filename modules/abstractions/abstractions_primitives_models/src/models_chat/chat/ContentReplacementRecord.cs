namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// 内容替换记录类型 — 对齐 TS ContentReplacementRecord.kind
/// </summary>
public enum ContentReplacementRecordKind {
    /// <summary>
    /// 工具结果替换 — 对齐 TS kind: 'tool-result'
    /// </summary>
    [EnumValue("tool_result")]
    ToolResult,
}

public sealed class ContentReplacementRecord {
    /// <summary>
    /// 记录类型 — 对齐 TS ContentReplacementRecord.kind
    /// </summary>
    public required ContentReplacementRecordKind Kind { get; init; }

    /// <summary>获取工具使用标识。</summary>
    public required ToolUseId ToolUseId { get; init; }
    /// <summary>获取替换内容。</summary>
    public required string Replacement { get; init; }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ContentReplacementRecord))]
[JsonSerializable(typeof(List<ContentReplacementRecord>))]
public sealed partial class ContentReplacementRecordListJsonContext : JsonSerializerContext;