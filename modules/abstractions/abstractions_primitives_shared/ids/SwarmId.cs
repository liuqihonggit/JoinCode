namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 蜂群标识 — 字符串型强类型 ID，取值由蜂群服务生成（<c>swarm_B{批次}_{序号}_{yyyyMMddHHmmss}</c>），不做格式校验。
/// <para>null 与空串归一化为同一空标识；JSON 线上格式保持裸字符串。</para>
/// </summary>
[JsonConverter(typeof(SwarmIdJsonConverter))]
public readonly record struct SwarmId {
    private readonly string? _value;

    /// <summary>从字符串构造 SwarmId — null 与空串归一化为空标识。</summary>
    public SwarmId(string? value) => _value = string.IsNullOrEmpty(value) ? null : value;

    /// <summary>空标识 — 与 default(SwarmId) 等值。</summary>
    public static SwarmId Empty => default;

    /// <summary>获取原始字符串值 — 空标识返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串构造 SwarmId（显式工厂别名）。</summary>
    public static SwarmId From(string? value) => new(value);

    /// <summary>解析字符串为 SwarmId — null 直接抛出。</summary>
    public static SwarmId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        return new SwarmId(value);
    }

    /// <summary>尝试解析字符串为 SwarmId — 空串或 null 返回 false。</summary>
    public static bool TryParse(string? value, out SwarmId result) {
        result = new SwarmId(value);
        return !result.IsEmpty;
    }

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => _value ?? string.Empty;
}

/// <summary>SwarmId 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空标识。</summary>
public sealed class SwarmIdJsonConverter : JsonConverter<SwarmId> {
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override SwarmId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => SwarmId.Empty,
        JsonTokenType.String => new SwarmId(reader.GetString()),
        _ => throw new JsonException($"SwarmId 需要字符串，实际为 {reader.TokenType}")
    };

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SwarmId value, JsonSerializerOptions options) {
        if (value.IsEmpty) writer.WriteNullValue();
        else writer.WriteStringValue(value.Value);
    }
}