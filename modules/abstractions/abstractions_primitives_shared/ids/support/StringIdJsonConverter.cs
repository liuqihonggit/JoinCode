namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 旧字符串强类型 ID 的统一 JSON 边界适配器基类 — Read/Write/HandleNull 只在这里实现一次。
/// 具体 *IdJsonConverter 只负责绑定 From 与 Value 两个入口；空白非法类型可覆写 ReadString。
/// </summary>
public abstract class StringIdJsonConverter<TId> : JsonConverter<TId> {
    private readonly Func<string?, TId> _from;
    private readonly Func<TId, string> _getValue;

    /// <summary>创建转换器并绑定 ID 的字符串构造入口与值出口。</summary>
    /// <param name="from">从边界字符串构造强类型 ID 的统一工厂。</param>
    /// <param name="getValue">读取强类型 ID 原始字符串值的访问器。</param>
    protected StringIdJsonConverter(Func<string?, TId> from, Func<TId, string> getValue) {
        _from = from ?? throw new ArgumentNullException(nameof(from));
        _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
    }

    /// <summary>值类型允许 null token 并归一化为空标识；引用类型由序列化框架保持 null。</summary>
    public override bool HandleNull => typeof(TId).IsValueType;

    /// <summary>读取 JSON 裸字符串为强类型 ID。</summary>
    public override TId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType == JsonTokenType.Null && typeof(TId).IsValueType)
            return _from(null);
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException($"{typeof(TId).Name} 需要{ExpectedValueDescription}，实际为 {reader.TokenType}");
        return ReadString(reader.GetString());
    }

    /// <summary>把强类型 ID 写为 JSON 裸字符串。</summary>
    public override void Write(Utf8JsonWriter writer, TId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(_getValue(value));

    /// <summary>从已确认的字符串 token 构造 ID — 默认委托 From；空白非法类型可覆写为抛 JsonException。</summary>
    /// <param name="value">JSON 字符串 token 的值，可能为 null。</param>
    protected virtual TId ReadString(string? value) => _from(value);

    /// <summary>非字符串 token 的错误描述 — 各类型只在文案有差异时覆写。</summary>
    protected virtual string ExpectedValueDescription => "字符串";
}
