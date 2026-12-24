namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 桥接环境标识 — 协议型强类型 ID（sealed record class），统一 Bridge 环境注册/轮询/重连/指针/会话链路中的 environmentId。
/// <para>由 Bridge 服务端注册环境时生成并下发，格式满足既有 Bridge ID 校验 <c>^[a-zA-Z0-9_-]+$</c>；null/空白归一化为同一空标识；线上格式保持裸字符串。</para>
/// </summary>
[JsonConverter(typeof(EnvironmentIdJsonConverter))]
public sealed record class EnvironmentId {
    private EnvironmentId(string value) => Value = value;

    /// <summary>空标识 — 与 <see cref="From"/> 的空值归一化结果等值。</summary>
    public static EnvironmentId Empty { get; } = new(string.Empty);

    /// <summary>获取原始字符串值。</summary>
    public string Value { get; }

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => Value.Length == 0;

    /// <summary>从字符串构造 EnvironmentId — null/空白归一化为空标识。</summary>
    /// <param name="value">原始环境标识字符串。</param>
    public static EnvironmentId From(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Empty : new(value);

    /// <summary>解析字符串为 EnvironmentId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">环境标识字符串，不得为 null/空白。</param>
    public static EnvironmentId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("EnvironmentId 不能为空。", nameof(value));
        return new EnvironmentId(value);
    }

    /// <summary>尝试解析字符串为 EnvironmentId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 null。</param>
    public static bool TryParse(string? value, out EnvironmentId? result) {
        if (string.IsNullOrWhiteSpace(value)) {
            result = null;
            return false;
        }
        result = new EnvironmentId(value);
        return true;
    }

    /// <summary>生成新的 32 位 GUID hex 环境标识（用于本地默认注册/测试夹具）。</summary>
    public static EnvironmentId New() => new(Guid.NewGuid().ToString("N"));

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// EnvironmentId 的 JSON 转换器 — 线上格式保持裸字符串，非字符串 token 抛 <see cref="JsonException"/>；null 由序列化框架按引用类型保持 null。
/// </summary>
public sealed class EnvironmentIdJsonConverter : JsonConverter<EnvironmentId> {
    /// <summary>读取 JSON 字符串为 EnvironmentId。</summary>
    public override EnvironmentId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.String) {
            throw new JsonException($"EnvironmentId 需要字符串，实际为 {reader.TokenType}");
        }
        return EnvironmentId.From(reader.GetString());
    }

    /// <summary>把 EnvironmentId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, EnvironmentId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}