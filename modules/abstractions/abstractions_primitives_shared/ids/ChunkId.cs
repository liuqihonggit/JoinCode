namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 代码块标识 — 名称/哈希型强类型 ID（readonly record struct），统一代码索引 ChunkInfo/ChunkSearchResult/父文档/嵌入持久化的 chunkId。
/// <para>既有格式包含 hash(filePath|fqn|contentHash) 32 位十六进制摘要、注入结果的 `symbol:{fqn}` 与符号 FQN；null/空白归一化为空标识；JSON 线上格式保持裸字符串。</para>
/// </summary>
[JsonConverter(typeof(ChunkIdJsonConverter))]
public readonly record struct ChunkId : IComparable<ChunkId> {
    /// <summary>空标识。</summary>
    public static ChunkId Empty => default;

    private readonly StringIdValue _value;

    /// <summary>获取原始字符串值；空标识时为空字符串。</summary>
    public string Value => _value.Value;

    private ChunkId(string value) => _value = StringIdValue.FromExact(value);

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => _value.IsEmpty;

    /// <summary>从字符串构造 ChunkId — null/空白归一化为空标识。</summary>
    /// <param name="value">原始块标识字符串。</param>
    public static ChunkId From(string? value) => StringIdCore.NormalizeNonWhiteSpace(value) is { } accepted ? new ChunkId(accepted) : Empty;

    /// <summary>解析字符串为 ChunkId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">块标识字符串，不得为 null/空白。</param>
    public static ChunkId Parse(string value) => new(StringIdCore.RequireNonWhiteSpace(value, nameof(ChunkId)));

    /// <summary>尝试解析字符串为 ChunkId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 Empty。</param>
    public static bool TryParse(string? value, out ChunkId result) {
        result = From(value);
        return !result.IsEmpty;
    }

    /// <summary>按原始字符串序比较 ChunkId，保持强类型前字符串键的排序语义。</summary>
    public int CompareTo(ChunkId other) => _value.CompareTo(other._value);

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// ChunkId 的 JSON 转换器 — 线上格式保持裸字符串，null/空白归一化为空标识，非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class ChunkIdJsonConverter : StringIdJsonConverter<ChunkId> {
    /// <summary>创建 ChunkId 的 JSON 边界适配器。</summary>
    public ChunkIdJsonConverter() : base(ChunkId.From, static id => id.Value) { }

    /// <inheritdoc />
    protected override string ExpectedValueDescription => "字符串或 null";
}
