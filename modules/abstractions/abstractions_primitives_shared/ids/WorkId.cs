namespace JoinCode.Abstractions.Ids;

/// <summary>
/// Bridge 工作项标识 — 协议型强类型 ID（sealed record class），标识外部 Bridge 服务下发/停止/心跳的工作项。
/// <para>线上格式保持裸字符串（Bridge JSON work_id 字段与 URL 路径段）；允许空值表示未分配；From 空值归一化 Empty。</para>
/// </summary>
[JsonConverter(typeof(WorkIdJsonConverter))]
public sealed record class WorkId {
    private WorkId(string value) => Value = value;

    /// <summary>空标识 — 与 <see cref="From"/> 的空值归一化结果等值。</summary>
    public static WorkId Empty { get; } = new(string.Empty);

    /// <summary>获取原始字符串值。</summary>
    public string Value { get; }

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => Value.Length == 0;

    /// <summary>从字符串构造 WorkId — null/空白归一化为空标识。</summary>
    public static WorkId From(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Empty : new(value);

    /// <summary>解析字符串为 WorkId — null/空白视为调用方缺陷，直接抛出。</summary>
    public static WorkId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("WorkId 不能为空。", nameof(value));
        return new WorkId(value);
    }

    /// <summary>尝试解析字符串为 WorkId — null/空白返回 false。</summary>
    public static bool TryParse(string? value, out WorkId? result) {
        if (string.IsNullOrWhiteSpace(value)) {
            result = null;
            return false;
        }
        result = new WorkId(value);
        return true;
    }

    /// <summary>生成新的随机 32 位十六进制工作项标识。</summary>
    public static WorkId New() => new(Guid.NewGuid().ToString("N"));

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// WorkId 的 JSON 转换器 — 线上格式保持裸字符串，非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class WorkIdJsonConverter : JsonConverter<WorkId> {
    /// <summary>读取 JSON 字符串为 WorkId。</summary>
    public override WorkId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.String) {
            throw new JsonException($"WorkId 需要字符串，实际为 {reader.TokenType}");
        }
        return WorkId.From(reader.GetString());
    }

    /// <summary>把 WorkId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, WorkId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}
