namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 代码块标识 — 名称/哈希型强类型 ID（readonly record struct），统一代码索引 ChunkInfo/ChunkSearchResult/父文档/嵌入持久化的 chunkId。
/// <para>既有格式包含 hash(filePath|fqn|contentHash) 32 位十六进制摘要、注入结果的 `symbol:{fqn}` 与符号 FQN；null/空白归一化为空标识；JSON 线上格式保持裸字符串。</para>
/// </summary>
[JsonConverter(typeof(ChunkIdJsonConverter))]
public readonly record struct ChunkId : IComparable<ChunkId> {
    /// <summary>空标识。</summary>
    public static ChunkId Empty => default;

    private readonly string? _value;

    /// <summary>获取原始字符串值；空标识时为空字符串。</summary>
    public string Value => _value ?? string.Empty;

    private ChunkId(string value) => _value = value;

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => string.IsNullOrEmpty(_value);

    /// <summary>从字符串构造 ChunkId — null/空白归一化为空标识。</summary>
    /// <param name="value">原始块标识字符串。</param>
    public static ChunkId From(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Empty : new(value);

    /// <summary>解析字符串为 ChunkId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">块标识字符串，不得为 null/空白。</param>
    public static ChunkId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("ChunkId 不能为空。", nameof(value));
        return new ChunkId(value);
    }

    /// <summary>尝试解析字符串为 ChunkId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 Empty。</param>
    public static bool TryParse(string? value, out ChunkId result) {
        if (string.IsNullOrWhiteSpace(value)) {
            result = Empty;
            return false;
        }
        result = new ChunkId(value);
        return true;
    }

    /// <summary>按原始字符串序比较 ChunkId，保持强类型前字符串键的排序语义。</summary>
    public int CompareTo(ChunkId other) => string.CompareOrdinal(Value, other.Value);

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// ChunkId 的 JSON 转换器 — 线上格式保持裸字符串，null/空白归一化为空标识，非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class ChunkIdJsonConverter : JsonConverter<ChunkId> {
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 ChunkId。</summary>
    public override ChunkId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType == JsonTokenType.Null) return ChunkId.Empty;
        if (reader.TokenType != JsonTokenType.String) {
            throw new JsonException($"ChunkId 需要字符串或 null，实际为 {reader.TokenType}");
        }
        return ChunkId.From(reader.GetString());
    }

    /// <summary>把 ChunkId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, ChunkId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value ?? string.Empty);
}