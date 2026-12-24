namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 分叉子代理标识 — 字符串型强类型 ID，替代跨接口/跨 DTO 传递的裸字符串 forkId。
/// <para>取值形如 <c>fork-{guid:N}</c> 或验证失败分支的 <c>fork-rejected-…</c>，不做格式校验。</para>
/// <para>空值语义由 <see cref="IsEmpty"/> 判定；null 与空串归一化为同一空标识，与 default(ForkId) 相等。</para>
/// </summary>
[JsonConverter(typeof(ForkIdJsonConverter))]
public readonly record struct ForkId {
    private readonly string? _value;

    /// <summary>从字符串构造 ForkId — null 与空串归一化为空标识。</summary>
    /// <param name="value">原始分叉标识字符串。</param>
    public ForkId(string? value) => _value = string.IsNullOrEmpty(value) ? null : value;

    /// <summary>空标识 — 与 default(ForkId) 等值。</summary>
    public static ForkId Empty => default;

    /// <summary>获取原始字符串值 — 空标识返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串构造 ForkId（显式工厂别名）。</summary>
    /// <param name="value">原始分叉标识字符串，允许 null/空串。</param>
    public static ForkId From(string? value) => new(value);

    /// <summary>解析字符串为 ForkId — null 视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">分叉标识字符串，不得为 null。</param>
    public static ForkId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        return new ForkId(value);
    }

    /// <summary>尝试解析字符串为 ForkId — 空串或 null 返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空标识。</param>
    public static bool TryParse(string? value, out ForkId result) {
        result = new ForkId(value);
        return !result.IsEmpty;
    }

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => _value ?? string.Empty;
}

/// <summary>
/// ForkId 的 JSON 转换器 — 线上格式保持裸字符串（与历史 <c>forkId</c> 字段完全兼容），null 反序列化为空标识。
/// </summary>
public sealed class ForkIdJsonConverter : JsonConverter<ForkId> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空标识。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 ForkId。</summary>
    public override ForkId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => ForkId.Empty,
        JsonTokenType.String => new ForkId(reader.GetString()),
        _ => throw new JsonException($"ForkId 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 ForkId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, ForkId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}