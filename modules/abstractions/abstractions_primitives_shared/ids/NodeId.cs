namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 节点标识 — 字符串型强类型 ID（readonly record struct），替代跨接口/跨 DTO 传递的裸字符串。
/// <para>图节点、组合管线节点与外部 GraphQL node_id 的统一标识；null 与空串归一化为空标识（<see cref="IsEmpty"/>），与 default 等值；JSON 线上格式保持裸字符串。</para>
/// </summary>
[JsonConverter(typeof(NodeIdJsonConverter))]
public readonly record struct NodeId : IComparable<NodeId> {
    /// <summary>空标识 — 与 default(NodeId) 等值。</summary>
    public static NodeId Empty => default;

    private readonly string? _value;

    /// <summary>获取原始字符串值 — 空标识返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串构造 NodeId — null 与空串归一化为空标识。</summary>
    /// <param name="value">原始标识字符串。</param>
    public static NodeId From(string? value) => new(value);

    /// <summary>解析字符串为 NodeId — null 视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">标识字符串，不得为 null。</param>
    public static NodeId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        return new NodeId(value);
    }

    /// <summary>尝试解析字符串为 NodeId — null 或空串返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空标识。</param>
    public static bool TryParse(string? value, out NodeId result) {
        result = new NodeId(value);
        return !result.IsEmpty;
    }

    /// <summary>按字符串序比较 NodeId，保持强类型前字符串排序/比较语义。</summary>
    public int CompareTo(NodeId other) => string.CompareOrdinal(Value, other.Value);

    /// <summary>从字符串构造 NodeId — null 与空串归一化为空标识。</summary>
    /// <param name="value">原始标识字符串。</param>
    public NodeId(string? value) => _value = string.IsNullOrEmpty(value) ? null : value;

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// NodeId 的 JSON 转换器 — 线上格式保持裸字符串（与历史字段完全兼容），null 反序列化为空标识，非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class NodeIdJsonConverter : StringIdJsonConverter<NodeId> {
    /// <summary>创建 NodeId 的 JSON 边界适配器。</summary>
    public NodeIdJsonConverter() : base(NodeId.From, static id => id.Value) { }
}
