namespace NativeTui.Core.Bridge;

/// <summary>
/// 查询标识 — 协议型强类型 ID（sealed record class），NativeTui Core 侧 bridge 协议镜像（Core 保持零项目依赖，与引擎侧 JoinCode.Abstractions.Ids.QueryId JSON 线上格式一致）。
/// <para>既有值为 q-&lt;guid&gt; 令牌、测试用不透明标识或空值缺省；线上格式保持裸字符串，null 保持引用类型 null，空白归一化为 <see cref="Empty"/>。</para>
/// </summary>
[JsonConverter(typeof(QueryIdJsonConverter))]
public sealed record class QueryId {
    private QueryId(string value) => Value = value;

    /// <summary>空查询标识，表示无查询身份。</summary>
    public static QueryId Empty { get; } = new(string.Empty);

    /// <summary>获取原始字符串值。</summary>
    public string Value { get; }

    /// <summary>是否为空查询标识。</summary>
    public bool IsEmpty => Value.Length == 0;

    /// <summary>从字符串构造 QueryId — null/空白归一化为空标识。</summary>
    /// <param name="value">原始查询标识字符串。</param>
    public static QueryId From(string? value) => string.IsNullOrWhiteSpace(value) ? Empty : new QueryId(value);

    /// <summary>解析字符串为 QueryId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">查询标识字符串，不得为 null/空白。</param>
    public static QueryId Parse(string value) {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("QueryId 不能为空或空白。", nameof(value));
        return new QueryId(value);
    }

    /// <summary>尝试解析字符串为 QueryId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 null。</param>
    public static bool TryParse(string? value, out QueryId? result) {
        if (string.IsNullOrWhiteSpace(value)) {
            result = null;
            return false;
        }
        result = new QueryId(value);
        return true;
    }

    /// <summary>生成新的查询标识（形如 q-&lt;guid&gt;）。</summary>
    public static QueryId New() => new($"q-{Guid.NewGuid():N}");

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// QueryId 的 JSON 转换器 — 线上格式保持裸字符串，非字符串 token 抛 <see cref="JsonException"/>；null 由序列化框架按引用类型保持 null。
/// </summary>
public sealed class QueryIdJsonConverter : JsonConverter<QueryId> {
    /// <summary>读取 JSON 字符串为 QueryId。</summary>
    public override QueryId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.String) {
            throw new JsonException($"QueryId 需要字符串，实际为 {reader.TokenType}");
        }
        return QueryId.From(reader.GetString());
    }

    /// <summary>把 QueryId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, QueryId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}