namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 来源项标识 — 字符串型强类型 ID（readonly record struct），替代跨接口/跨 DTO 传递的裸字符串。
/// <para>观察片段所关联的 DAG 源数据项/证据记录标识；null 与空串归一化为空标识（<see cref="IsEmpty"/>），与 default 等值；JSON 线上格式保持裸字符串。</para>
/// </summary>
[JsonConverter(typeof(SourceItemIdJsonConverter))]
public readonly record struct SourceItemId : IComparable<SourceItemId> {
    /// <summary>空标识 — 与 default(SourceItemId) 等值。</summary>
    public static SourceItemId Empty => default;

    private readonly string? _value;

    /// <summary>获取原始字符串值 — 空标识返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串构造 SourceItemId — null 与空串归一化为空标识。</summary>
    /// <param name="value">原始标识字符串。</param>
    public static SourceItemId From(string? value) => new(value);

    /// <summary>解析字符串为 SourceItemId — null 视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">标识字符串，不得为 null。</param>
    public static SourceItemId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        return new SourceItemId(value);
    }

    /// <summary>尝试解析字符串为 SourceItemId — null 或空串返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空标识。</param>
    public static bool TryParse(string? value, out SourceItemId result) {
        result = new SourceItemId(value);
        return !result.IsEmpty;
    }

    /// <summary>按字符串序比较 SourceItemId，保持强类型前字符串排序/比较语义。</summary>
    public int CompareTo(SourceItemId other) => string.CompareOrdinal(Value, other.Value);

    /// <summary>从字符串构造 SourceItemId — null 与空串归一化为空标识。</summary>
    /// <param name="value">原始标识字符串。</param>
    public SourceItemId(string? value) => _value = string.IsNullOrEmpty(value) ? null : value;

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// SourceItemId 的 JSON 转换器 — 线上格式保持裸字符串（与历史字段完全兼容），null 反序列化为空标识，非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class SourceItemIdJsonConverter : JsonConverter<SourceItemId> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空标识。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 SourceItemId。</summary>
    public override SourceItemId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => SourceItemId.Empty,
        JsonTokenType.String => SourceItemId.From(reader.GetString()),
        _ => throw new JsonException($"SourceItemId 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 SourceItemId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, SourceItemId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}
