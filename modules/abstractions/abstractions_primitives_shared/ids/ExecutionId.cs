namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 执行标识 — 协议型强类型 ID（sealed record class），统一沙箱执行与代理执行摘要的 executionId。
/// <para>既有值为 GUID 派生的截断/不透明令牌，线上格式保持裸字符串；null、空串与空白值均为非法。</para>
/// </summary>
[JsonConverter(typeof(ExecutionIdJsonConverter))]
public sealed record class ExecutionId {
    private ExecutionId(string value) => Value = value;

    /// <summary>获取原始字符串值。</summary>
    public string Value { get; }

    /// <summary>从非空字符串构造 ExecutionId。</summary>
    /// <param name="value">原始执行标识字符串，不得为 null/空白。</param>
    public static ExecutionId From(string value) => Parse(value);

    /// <summary>解析字符串为 ExecutionId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">执行标识字符串，不得为 null/空白。</param>
    public static ExecutionId Parse(string value) {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("ExecutionId 不能为空或空白。", nameof(value));
        return new ExecutionId(value);
    }

    /// <summary>尝试解析字符串为 ExecutionId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 null。</param>
    public static bool TryParse(string? value, out ExecutionId? result) {
        if (string.IsNullOrWhiteSpace(value)) {
            result = null;
            return false;
        }
        result = new ExecutionId(value);
        return true;
    }

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// ExecutionId 的 JSON 转换器 — 线上格式保持裸字符串，非字符串或空白值抛 <see cref="JsonException"/>。
/// </summary>
public sealed class ExecutionIdJsonConverter : JsonConverter<ExecutionId> {
    /// <summary>允许 null 进入 Read，由 Read 拒绝。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 ExecutionId。</summary>
    public override ExecutionId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType != JsonTokenType.String) {
            throw new JsonException($"ExecutionId 需要非空字符串，实际为 {reader.TokenType}");
        }
        var value = reader.GetString();
        if (string.IsNullOrWhiteSpace(value)) {
            throw new JsonException("ExecutionId 不能为空或空白。");
        }
        return ExecutionId.From(value);
    }

    /// <summary>把 ExecutionId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, ExecutionId value, JsonSerializerOptions options) {
        if (value is null) {
            writer.WriteNullValue();
            return;
        }
        writer.WriteStringValue(value.Value);
    }
}
