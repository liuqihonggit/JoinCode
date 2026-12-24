namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 工作流标识 — 字符串型强类型 ID，替代工作流定义/执行/状态存储/进度回调链路中传递的裸字符串 workflowId。
/// <para>格式为调用方提供的任意非空字符串（如 <c>wf-001</c> 或 <c>{父工作流}:{步骤}</c>）；null 与空串归一化为同一空标识。</para>
/// </summary>
[JsonConverter(typeof(WorkflowIdJsonConverter))]
public readonly record struct WorkflowId {
    private readonly string? _value;

    /// <summary>从字符串构造 WorkflowId — null 与空串归一化为空标识。</summary>
    /// <param name="value">原始工作流标识字符串。</param>
    public WorkflowId(string? value) => _value = string.IsNullOrEmpty(value) ? null : value;

    /// <summary>空标识 — 与 default(WorkflowId) 等值。</summary>
    public static WorkflowId Empty => default;

    /// <summary>获取原始字符串值 — 空标识返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串构造 WorkflowId（显式工厂别名）。</summary>
    /// <param name="value">原始工作流标识字符串，允许 null/空串。</param>
    public static WorkflowId From(string? value) => new(value);

    /// <summary>解析字符串为 WorkflowId — null/空串视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">工作流标识字符串，不得为 null/空串。</param>
    public static WorkflowId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0) throw new ArgumentException("WorkflowId 不能为空。", nameof(value));
        return new WorkflowId(value);
    }

    /// <summary>尝试解析字符串为 WorkflowId — 空串或 null 返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空标识。</param>
    public static bool TryParse(string? value, out WorkflowId result) {
        result = new WorkflowId(value);
        return !result.IsEmpty;
    }

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => _value ?? string.Empty;
}

/// <summary>
/// WorkflowId 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空标识。
/// </summary>
public sealed class WorkflowIdJsonConverter : JsonConverter<WorkflowId> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空标识。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 WorkflowId。</summary>
    public override WorkflowId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => WorkflowId.Empty,
        JsonTokenType.String => new WorkflowId(reader.GetString()),
        _ => throw new JsonException($"WorkflowId 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 WorkflowId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, WorkflowId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}