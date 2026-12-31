namespace JoinCode.Abstractions.Values;

/// <summary>
/// 字符串值对象的 JSON 转换器基类 — 线上格式统一为裸字符串，null 归一化为 default，
/// 非字符串 token 抛 <see cref="JsonException"/>；子类只负责解析与格式化。
/// </summary>
public abstract class StringValueJsonConverter<TValue> : JsonConverter<TValue> where TValue : struct {
    /// <summary>允许 null 进入 Read，由基类归一化为空值。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为强类型值。</summary>
    public sealed override TValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => default,
        JsonTokenType.String => Parse(reader.GetString()),
        _ => throw new JsonException($"{typeof(TValue).Name} 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把强类型值写为 JSON 字符串。</summary>
    public sealed override void Write(Utf8JsonWriter writer, TValue value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Format(value));

    /// <summary>解析字符串，非法输入抛出带类型说明的 <see cref="JsonException"/>。</summary>
    protected abstract TValue Parse(string? text);

    /// <summary>格式化为线上字符串表示。</summary>
    protected abstract string Format(TValue value);
}

/// <summary>
/// 整数数值值对象的 JSON 转换器基类 — 线上格式统一为裸整数，null 归一化为 default，
/// 非数字 token 或超出范围抛 <see cref="JsonException"/>；子类只声明范围与原始值映射。
/// </summary>
public abstract class IntegerValueJsonConverter<TValue> : JsonConverter<TValue> where TValue : struct {
    /// <summary>允许 null 进入 Read，由基类归一化为零值。</summary>
    public override bool HandleNull => true;

    /// <summary>允许的最小原始整数。</summary>
    protected abstract long MinValue { get; }

    /// <summary>允许的最大原始整数。</summary>
    protected abstract long MaxValue { get; }

    /// <summary>读取 JSON 数字并按范围校验后构造强类型值。</summary>
    public sealed override TValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => default,
        JsonTokenType.Number => ReadNumber(ref reader),
        _ => throw new JsonException($"{typeof(TValue).Name} 需要数字，实际为 {reader.TokenType}")
    };

    /// <summary>把强类型值写为 JSON 数字。</summary>
    public sealed override void Write(Utf8JsonWriter writer, TValue value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(ToRaw(value));

    /// <summary>从已校验范围内的原始整数构造强类型值。</summary>
    protected abstract TValue FromRaw(long raw);

    /// <summary>取强类型值对应的原始整数。</summary>
    protected abstract long ToRaw(TValue value);

    private TValue ReadNumber(ref Utf8JsonReader reader) {
        if (!reader.TryGetInt64(out var raw) || raw < MinValue || raw > MaxValue)
            throw new JsonException($"{typeof(TValue).Name} 需要 {MinValue}-{MaxValue} 之间的整数，实际 token 为 {reader.TokenType}");
        return FromRaw(raw);
    }
}
