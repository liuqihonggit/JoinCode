namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 会话标识 — 字符串型强类型 ID，替代跨接口/跨 DTO 传递的裸字符串 sessionId。
/// <para>覆盖主会话、子代理会话与 Bridge 会话的统一标识；空值语义由 <see cref="IsEmpty"/> 判定，null 与空串归一化为同一空标识。</para>
/// </summary>
[JsonConverter(typeof(SessionIdJsonConverter))]
public readonly record struct SessionId {
    private readonly string? _value;

    /// <summary>从字符串构造 SessionId — null 与空串归一化为空标识。</summary>
    /// <param name="value">原始会话标识字符串。</param>
    public SessionId(string? value) => _value = string.IsNullOrEmpty(value) ? null : value;

    /// <summary>空标识 — 与 default(SessionId) 等值。</summary>
    public static SessionId Empty => default;

    /// <summary>获取原始字符串值 — 空标识返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串构造 SessionId（显式工厂别名）。</summary>
    /// <param name="value">原始会话标识字符串，允许 null/空串。</param>
    public static SessionId From(string? value) => new(value);

    /// <summary>解析字符串为 SessionId — null 视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">会话标识字符串，不得为 null。</param>
    public static SessionId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        return new SessionId(value);
    }

    /// <summary>尝试解析字符串为 SessionId — 空串或 null 返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空标识。</param>
    public static bool TryParse(string? value, out SessionId result) {
        result = new SessionId(value);
        return !result.IsEmpty;
    }

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => _value ?? string.Empty;
}

/// <summary>
/// SessionId 的 JSON 转换器 — 线上格式保持裸字符串（与历史 <c>sessionId</c> 字段完全兼容），null 反序列化为空标识。
/// </summary>
public sealed class SessionIdJsonConverter : JsonConverter<SessionId> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空标识。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 SessionId。</summary>
    public override SessionId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => SessionId.Empty,
        JsonTokenType.String => new SessionId(reader.GetString()),
        _ => throw new JsonException($"SessionId 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 SessionId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, SessionId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}