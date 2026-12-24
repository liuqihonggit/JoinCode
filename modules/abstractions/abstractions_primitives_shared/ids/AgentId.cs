namespace JoinCode.Abstractions.Ids;

/// <summary>
/// Agent 标识 — 字符串型强类型 ID，替代跨接口/跨 DTO 传递的裸字符串 agentId。
/// <para>覆盖主代理、子代理与团队成员代理的统一标识；空值语义由 <see cref="IsEmpty"/> 判定，null 与空串归一化为同一空标识。</para>
/// </summary>
[JsonConverter(typeof(AgentIdJsonConverter))]
public readonly record struct AgentId {
    private readonly string? _value;

    /// <summary>从字符串构造 AgentId — null 与空串归一化为空标识。</summary>
    /// <param name="value">原始 Agent 标识字符串。</param>
    public AgentId(string? value) => _value = string.IsNullOrEmpty(value) ? null : value;

    /// <summary>空标识 — 与 default(AgentId) 等值。</summary>
    public static AgentId Empty => default;

    /// <summary>获取原始字符串值 — 空标识返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串构造 AgentId（显式工厂别名）。</summary>
    /// <param name="value">原始 Agent 标识字符串，允许 null/空串。</param>
    public static AgentId From(string? value) => new(value);

    /// <summary>解析字符串为 AgentId — null 视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">Agent 标识字符串，不得为 null。</param>
    public static AgentId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        return new AgentId(value);
    }

    /// <summary>尝试解析字符串为 AgentId — 空串或 null 返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空标识。</param>
    public static bool TryParse(string? value, out AgentId result) {
        result = new AgentId(value);
        return !result.IsEmpty;
    }

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => _value ?? string.Empty;
}

/// <summary>
/// AgentId 的 JSON 转换器 — 线上格式保持裸字符串（与历史 <c>agentId</c> 字段完全兼容），null 反序列化为空标识。
/// </summary>
public sealed class AgentIdJsonConverter : JsonConverter<AgentId> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空标识。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 AgentId。</summary>
    public override AgentId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => AgentId.Empty,
        JsonTokenType.String => new AgentId(reader.GetString()),
        _ => throw new JsonException($"AgentId 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 AgentId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, AgentId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}