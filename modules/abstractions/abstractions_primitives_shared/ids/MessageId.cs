namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 消息标识 — UUID/协议型强类型 ID（sealed record class），统一团队聊天室、邮箱、权限上下文、Bridge 传输与外部平台消息的 messageId。
/// <para>既有格式包含 GUID 32 位 hex、团队/邮箱递增名称（msg_* / mail_*）、Bridge 消息 id 与 Feishu/Anthropic 协议不透明令牌；null/空白归一化为同一空标识；线上 JSON 保持裸字符串。</para>
/// </summary>
[JsonConverter(typeof(MessageIdJsonConverter))]
public sealed record class MessageId {
    private MessageId(string value) => Value = value;

    /// <summary>空标识 — 与 <see cref="From"/> 的空值归一化结果等值。</summary>
    public static MessageId Empty { get; } = new(string.Empty);

    /// <summary>获取原始字符串值。</summary>
    public string Value { get; }

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => Value.Length == 0;

    /// <summary>从字符串构造 MessageId — null/空白归一化为空标识。</summary>
    /// <param name="value">原始消息标识字符串。</param>
    public static MessageId From(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Empty : new(value);

    /// <summary>解析字符串为 MessageId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">消息标识字符串，不得为 null/空白。</param>
    public static MessageId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("MessageId 不能为空。", nameof(value));
        return new MessageId(value);
    }

    /// <summary>尝试解析字符串为 MessageId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 null。</param>
    public static bool TryParse(string? value, out MessageId? result) {
        if (string.IsNullOrWhiteSpace(value)) {
            result = null;
            return false;
        }
        result = new MessageId(value);
        return true;
    }

    /// <summary>生成新的 32 位 GUID hex 消息标识（用于本地默认生成/测试夹具）。</summary>
    public static MessageId New() => new(Guid.NewGuid().ToString("N"));

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// MessageId 的 JSON 转换器 — 线上格式保持裸字符串，非字符串 token 抛 <see cref="JsonException"/>；null 由序列化框架按引用类型保持 null。
/// </summary>
public sealed class MessageIdJsonConverter : JsonConverter<MessageId> {
    /// <summary>读取 JSON 字符串为 MessageId。</summary>
    public override MessageId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.String) {
            throw new JsonException($"MessageId 需要字符串，实际为 {reader.TokenType}");
        }
        return MessageId.From(reader.GetString());
    }

    /// <summary>把 MessageId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, MessageId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}