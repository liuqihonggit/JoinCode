namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 请求标识 — 协议型强类型 ID（sealed record class），统一权限、审批、Bridge/SDK/IPC、编译队列、崩溃与遥测链路的 requestId。
/// <para>既有值为 32 位 GUID 十六进制、协议令牌或空值缺省；线上格式保持裸字符串，null 保持引用类型 null，空白归一化为 <see cref="Empty"/>。</para>
/// </summary>
[JsonConverter(typeof(RequestIdJsonConverter))]
public sealed record class RequestId {
    private RequestId(string value) => Value = value;

    /// <summary>空请求标识，表示无请求身份。</summary>
    public static RequestId Empty { get; } = new(string.Empty);

    /// <summary>获取原始字符串值。</summary>
    public string Value { get; }

    /// <summary>是否为空请求标识。</summary>
    public bool IsEmpty => Value.Length == 0;

    /// <summary>从字符串构造 RequestId — null/空白归一化为空标识。</summary>
    /// <param name="value">原始请求标识字符串。</param>
    public static RequestId From(string? value) => string.IsNullOrWhiteSpace(value) ? Empty : new RequestId(value);

    /// <summary>解析字符串为 RequestId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">请求标识字符串，不得为 null/空白。</param>
    public static RequestId Parse(string value) {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("RequestId 不能为空或空白。", nameof(value));
        return new RequestId(value);
    }

    /// <summary>尝试解析字符串为 RequestId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 null。</param>
    public static bool TryParse(string? value, out RequestId? result) {
        if (string.IsNullOrWhiteSpace(value)) {
            result = null;
            return false;
        }
        result = new RequestId(value);
        return true;
    }

    /// <summary>生成新的请求标识（32 位 GUID 十六进制，兼容既有权限请求格式）。</summary>
    public static RequestId New() => new(Guid.NewGuid().ToString("N"));

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// RequestId 的 JSON 转换器 — 线上格式保持裸字符串，非字符串 token 抛 <see cref="JsonException"/>；null 由序列化框架按引用类型保持 null。
/// </summary>
public sealed class RequestIdJsonConverter : JsonConverter<RequestId> {
    /// <summary>读取 JSON 字符串为 RequestId。</summary>
    public override RequestId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.String) {
            throw new JsonException($"RequestId 需要字符串，实际为 {reader.TokenType}");
        }
        return RequestId.From(reader.GetString());
    }

    /// <summary>把 RequestId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, RequestId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}
