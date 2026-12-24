namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 链路追踪标识 — 协议型强类型 ID（sealed record class），统一遥测、诊断日志、工具追踪与实体中的 traceId。
/// <para>既有值来自 System.Diagnostics.Activity 的 W3C 32 位十六进制令牌、测试/外部注入令牌或内部 12 位诊断追踪片段；允许空值表示 DTO 缺省；线上格式保持裸字符串。</para>
/// </summary>
[JsonConverter(typeof(TraceIdJsonConverter))]
public sealed record class TraceId {
    private TraceId(string value) => Value = value;

    /// <summary>空标识 — 与 <see cref="From"/> 的空值归一化结果等值。</summary>
    public static TraceId Empty { get; } = new(string.Empty);

    /// <summary>获取原始字符串值。</summary>
    public string Value { get; }

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => Value.Length == 0;

    /// <summary>从字符串构造 TraceId — null/空白归一化为空标识。</summary>
    /// <param name="value">原始追踪标识字符串。</param>
    public static TraceId From(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Empty : new(value);

    /// <summary>解析字符串为 TraceId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">追踪标识字符串，不得为 null/空白。</param>
    public static TraceId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("TraceId 不能为空。", nameof(value));
        return new TraceId(value);
    }

    /// <summary>尝试解析字符串为 TraceId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 null。</param>
    public static bool TryParse(string? value, out TraceId? result) {
        if (string.IsNullOrWhiteSpace(value)) {
            result = null;
            return false;
        }
        result = new TraceId(value);
        return true;
    }

    /// <summary>生成新的随机 32 位十六进制追踪标识（与 Activity.TraceId 文本格式一致）。</summary>
    public static TraceId New() => new(Guid.NewGuid().ToString("N"));

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// TraceId 的 JSON 转换器 — 线上格式保持裸字符串，非字符串 token 抛 <see cref="JsonException"/>；null 由序列化框架按引用类型保持 null。
/// </summary>
public sealed class TraceIdJsonConverter : JsonConverter<TraceId> {
    /// <summary>读取 JSON 字符串为 TraceId。</summary>
    public override TraceId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.String) {
            throw new JsonException($"TraceId 需要字符串，实际为 {reader.TokenType}");
        }
        return TraceId.From(reader.GetString());
    }

    /// <summary>把 TraceId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, TraceId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}
