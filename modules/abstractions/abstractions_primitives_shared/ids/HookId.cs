namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 钩子标识 — UUID/协议型强类型 ID（sealed record class），统一会话函数钩子、钩子执行事件、广播、SDK 消息与异步钩子注册表的 hookId。
/// <para>既有格式包含 GUID 32 位 hex 与 `function-hook-{guid}` 名称、测试固定名；null/空白归一化为空标识；JSON 线上格式保持裸字符串。</para>
/// </summary>
[JsonConverter(typeof(HookIdJsonConverter))]
public sealed record class HookId {
    private HookId(string value) => Value = value;

    /// <summary>空标识 — 与 <see cref="From"/> 的空值归一化结果等值。</summary>
    public static HookId Empty { get; } = new(string.Empty);

    /// <summary>获取原始字符串值。</summary>
    public string Value { get; }

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => Value.Length == 0;

    /// <summary>从字符串构造 HookId — null/空白归一化为空标识。</summary>
    /// <param name="value">原始钩子标识字符串。</param>
    public static HookId From(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Empty : new(value);

    /// <summary>解析字符串为 HookId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">钩子标识字符串，不得为 null/空白。</param>
    public static HookId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("HookId 不能为空。", nameof(value));
        return new HookId(value);
    }

    /// <summary>尝试解析字符串为 HookId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 null。</param>
    public static bool TryParse(string? value, out HookId? result) {
        if (string.IsNullOrWhiteSpace(value)) {
            result = null;
            return false;
        }
        result = new HookId(value);
        return true;
    }

    /// <summary>生成新的 32 位 GUID hex 钩子标识。</summary>
    public static HookId New() => new(Guid.NewGuid().ToString("N"));

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// HookId 的 JSON 转换器 — 线上格式保持裸字符串，非字符串 token 抛 <see cref="JsonException"/>；null 由序列化框架按引用类型保持 null。
/// </summary>
public sealed class HookIdJsonConverter : JsonConverter<HookId> {
    /// <summary>读取 JSON 字符串为 HookId。</summary>
    public override HookId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.String) {
            throw new JsonException($"HookId 需要字符串，实际为 {reader.TokenType}");
        }
        return HookId.From(reader.GetString());
    }

    /// <summary>把 HookId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, HookId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}