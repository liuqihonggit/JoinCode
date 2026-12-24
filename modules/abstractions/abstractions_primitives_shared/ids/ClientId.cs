namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 客户端标识 — 协议型强类型 ID（sealed record class），统一 Bridge 连接、MCP 远程客户端、OAuth 客户端与 NativeGui 事件流的 clientId。
/// <para>既有值为 GUID 令牌、带语义前缀的客户端标识或配置字符串；线上格式保持裸字符串，null 保持引用类型 null，空白归一化为 <see cref="Empty"/>。</para>
/// </summary>
[JsonConverter(typeof(ClientIdJsonConverter))]
public sealed record class ClientId {
    private ClientId(string value) => Value = value;

    /// <summary>空客户端标识，表示无客户端身份。</summary>
    public static ClientId Empty { get; } = new(string.Empty);

    /// <summary>获取原始字符串值。</summary>
    public string Value { get; }

    /// <summary>是否为空客户端标识。</summary>
    public bool IsEmpty => Value.Length == 0;

    /// <summary>从字符串构造 ClientId — null/空白归一化为空标识。</summary>
    /// <param name="value">原始客户端标识字符串。</param>
    public static ClientId From(string? value) => string.IsNullOrWhiteSpace(value) ? Empty : new ClientId(value);

    /// <summary>解析字符串为 ClientId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">客户端标识字符串，不得为 null/空白。</param>
    public static ClientId Parse(string value) {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("ClientId 不能为空或空白。", nameof(value));
        return new ClientId(value);
    }

    /// <summary>尝试解析字符串为 ClientId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 null。</param>
    public static bool TryParse(string? value, out ClientId? result) {
        if (string.IsNullOrWhiteSpace(value)) {
            result = null;
            return false;
        }
        result = new ClientId(value);
        return true;
    }

    /// <summary>生成新的客户端标识（32 位 GUID 十六进制）。</summary>
    public static ClientId New() => new(Guid.NewGuid().ToString("N"));

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// ClientId 的 JSON 转换器 — 线上格式保持裸字符串，非字符串 token 抛 <see cref="JsonException"/>；null 由序列化框架按引用类型保持 null。
/// </summary>
public sealed class ClientIdJsonConverter : JsonConverter<ClientId> {
    /// <summary>读取 JSON 字符串为 ClientId。</summary>
    public override ClientId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.String) {
            throw new JsonException($"ClientId 需要字符串，实际为 {reader.TokenType}");
        }
        return ClientId.From(reader.GetString());
    }

    /// <summary>把 ClientId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, ClientId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}