namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 工具调用标识 — 协议型强类型 ID（sealed record class），统一事件消费、消息元数据、流式块与 LLM 适配层的 toolCallId。
/// <para>既有值来自各 LLM 协议的不透明令牌（如 call_...），允许空值表示 DTO 缺省；线上格式保持裸字符串。</para>
/// </summary>
[JsonConverter(typeof(ToolCallIdJsonConverter))]
public sealed record class ToolCallId {
    private ToolCallId(string value) => Value = value;

    /// <summary>空标识 — 与 <see cref="From"/> 的空值归一化结果等值。</summary>
    public static ToolCallId Empty { get; } = new(string.Empty);

    /// <summary>获取原始字符串值。</summary>
    public string Value { get; }

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => Value.Length == 0;

    /// <summary>从字符串构造 ToolCallId — null/空串归一化为空标识。</summary>
    /// <param name="value">原始工具调用标识字符串。</param>
    public static ToolCallId From(string? value) => string.IsNullOrEmpty(value) ? Empty : new(value);

    /// <summary>解析字符串为 ToolCallId — null 视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">工具调用标识字符串，不得为 null。</param>
    public static ToolCallId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        return From(value);
    }

    /// <summary>尝试解析字符串为 ToolCallId — null/空串返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 null。</param>
    public static bool TryParse(string? value, out ToolCallId? result) {
        if (string.IsNullOrEmpty(value)) {
            result = null;
            return false;
        }
        result = new ToolCallId(value);
        return true;
    }

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// ToolCallId 的 JSON 转换器 — 线上格式保持裸字符串，非字符串 token 抛 <see cref="JsonException"/>；null 由序列化框架按引用类型保持 null。
/// </summary>
public sealed class ToolCallIdJsonConverter : JsonConverter<ToolCallId> {
    /// <summary>读取 JSON 字符串为 ToolCallId。</summary>
    public override ToolCallId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.String) {
            throw new JsonException($"ToolCallId 需要字符串，实际为 {reader.TokenType}");
        }
        return ToolCallId.From(reader.GetString());
    }

    /// <summary>把 ToolCallId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, ToolCallId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}
