namespace JoinCode.Abstractions.Values;

/// <summary>
/// 字节大小 — 跨接口传递的强类型字节量；内部唯一表示为 long 字节数，只能通过显式单位工厂构造。
/// <para>消除「字节 / 字符 / token 同为 long/int」的量纲混用；非负；不提供到 long/int 的隐式转换，取值必须显式 <see cref="Value"/>。
/// 与 <c>TokenCount</c>（token 计数）语义分开，互不隐式转换。default 表示零字节（<see cref="Zero"/>）。
/// 单位换算按二进制口径：1 KiB = 1024 字节，1 MiB = 1024 KiB。配置 DTO 仍保留原 long/int 字段，由映射层转换。
/// JSON 线上格式为裸数字（字节数）。</para>
/// </summary>
[JsonConverter(typeof(ByteSizeJsonConverter))]
public readonly record struct ByteSize : IComparable<ByteSize> {
    /// <summary>零字节 — 与 default(ByteSize) 等值。</summary>
    public static ByteSize Zero => default;

    /// <summary>1 KiB 对应的字节数（1024）。</summary>
    public const long Kilobyte = 1024;

    private readonly long _value;

    /// <summary>获取字节数 — 零字节返回 0。</summary>
    public long Value => _value;

    /// <summary>是否为零字节。</summary>
    public bool IsZero => _value == 0;

    /// <summary>从字节数构造 ByteSize — 负值抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <param name="value">字节数。</param>
    public static ByteSize FromBytes(long value) {
        ThrowIfNegative(value);
        return new ByteSize(value);
    }

    /// <summary>从千字节（KiB，1 KiB = 1024 字节）构造 ByteSize — 负值抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <param name="value">千字节数。</param>
    public static ByteSize FromKilobytes(long value) {
        ThrowIfNegative(value);
        return new ByteSize(value * Kilobyte);
    }

    /// <summary>从兆字节（MiB，1 MiB = 1024 KiB）构造 ByteSize — 负值抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <param name="value">兆字节数。</param>
    public static ByteSize FromMegabytes(long value) {
        ThrowIfNegative(value);
        return new ByteSize(value * Kilobyte * Kilobyte);
    }

    /// <summary>总千字节数（向零截断）。</summary>
    public long TotalKilobytes => _value / Kilobyte;

    /// <summary>总兆字节数（向零截断）。</summary>
    public long TotalMegabytes => _value / (Kilobyte * Kilobyte);

    /// <summary>按字节数比较 ByteSize。</summary>
    public int CompareTo(ByteSize other) => _value.CompareTo(other._value);

    private ByteSize(long value) => _value = value;

    /// <summary>输出可读的二进制大小文本（B / KiB / MiB）。</summary>
    public override string ToString() => _value switch {
        >= Kilobyte * Kilobyte => $"{_value / (double)(Kilobyte * Kilobyte):0.##} MiB",
        >= Kilobyte => $"{_value / (double)Kilobyte:0.##} KiB",
        _ => $"{_value.ToString(CultureInfo.InvariantCulture)} B"
    };

    private static void ThrowIfNegative(long value) {
        if (value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), value, "ByteSize 不能为负值");
    }
}

/// <summary>
/// ByteSize 的 JSON 转换器 — 线上格式保持裸数字（字节数），null 反序列化为零字节，负值或非数字 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class ByteSizeJsonConverter : JsonConverter<ByteSize> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为零字节。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 数字为 ByteSize。</summary>
    public override ByteSize Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => ByteSize.Zero,
        JsonTokenType.Number => ReadNumber(reader),
        _ => throw new JsonException($"ByteSize 需要数字，实际为 {reader.TokenType}")
    };

    /// <summary>把 ByteSize 写为 JSON 数字（字节数）。</summary>
    public override void Write(Utf8JsonWriter writer, ByteSize value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);

    private static ByteSize ReadNumber(Utf8JsonReader reader) {
        if (!reader.TryGetInt64(out var bytes) || bytes < 0)
            throw new JsonException($"ByteSize 需要非负字节数，实际 token 为 {reader.TokenType}");
        return ByteSize.FromBytes(bytes);
    }
}
