namespace JoinCode.Abstractions.Values;

/// <summary>
/// 字节大小 — 跨接口传递的强类型字节量；内部唯一表示为 long 字节数，只能通过显式单位工厂构造。
/// <para>消除「字节 / 字符 / token 同为 long/int」的量纲混用；非负；不提供到 long/int 的隐式转换，取值必须显式 <see cref="Value"/>。
/// 与 <c>TokenCount</c>（token 计数）语义分开，互不隐式转换。default 表示零字节（<see cref="Zero"/>）。
/// 单位换算按二进制口径：1 KiB = 1024 字节，1 MiB = 1024 KiB。配置 DTO 仍保留原 long/int 字段，由映射层转换。
/// JSON 线上格式为裸数字（字节数）；配置字符串绑定由 <see cref="ByteSizeTypeConverter"/> 完成。</para>
/// </summary>
[JsonConverter(typeof(ByteSizeJsonConverter))]
[TypeConverter(typeof(ByteSizeTypeConverter))]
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
public sealed class ByteSizeJsonConverter : IntegerValueJsonConverter<ByteSize> {
    /// <inheritdoc/>
    protected override long MinValue => 0;

    /// <inheritdoc/>
    protected override long MaxValue => long.MaxValue;

    /// <inheritdoc/>
    protected override ByteSize FromRaw(long raw) => ByteSize.FromBytes(raw);

    /// <inheritdoc/>
    protected override long ToRaw(ByteSize value) => value.Value;
}

/// <summary>
/// ByteSize 的配置绑定 TypeConverter — 供 Microsoft.Extensions.Configuration 等
/// 把配置字符串以 InvariantCulture 解析为非负 long 字节数；空/非数字文本抛 <see cref="FormatException"/>，
/// 负值由 <see cref="ByteSize.FromBytes"/> 抛 <see cref="ArgumentOutOfRangeException"/>。
/// 不改变 JSON 裸数字线上格式。
/// </summary>
public sealed class ByteSizeTypeConverter : TypeConverter {
    /// <inheritdoc/>
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    /// <inheritdoc/>
    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType) =>
        destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    /// <inheritdoc/>
    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object? value) {
        if (value is string text) {
            if (string.IsNullOrWhiteSpace(text))
                throw new FormatException("ByteSize 不能从空白字符串转换。");
            if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes))
                throw new FormatException($"ByteSize 无法解析为非负字节数: \"{text}\"。");
            return ByteSize.FromBytes(bytes);
        }
        if (value is null)
            throw new ArgumentNullException(nameof(value));
        return base.ConvertFrom(context, culture, value);
    }

    /// <inheritdoc/>
    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType) {
        if (value is ByteSize size && destinationType == typeof(string))
            return size.Value.ToString(CultureInfo.InvariantCulture);
        if (value is null)
            throw new ArgumentNullException(nameof(value));
        return base.ConvertTo(context, culture, value, destinationType);
    }
}
