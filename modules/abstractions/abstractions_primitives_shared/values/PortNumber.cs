namespace JoinCode.Abstractions.Values;

/// <summary>
/// 网络端口号 — 跨接口传递的强类型端口；合法值域为 1–65535，构造时校验。
/// <para>「0 表示自动分配」是与「非法端口」不同的语义，本类型不持有 0：自动分配端口由可空 PortNumber（null）表达，
/// 禁止把裸 0 当合法端口或特殊值。不提供到 int 的隐式转换，取值必须显式 <see cref="Value"/>。
/// default(PortNumber) 为未设置（<see cref="IsEmpty"/>），不是合法端口；<see cref="IsValid"/> 标识是否落在合法值域。
/// JSON 线上格式为裸数字（1–65535）。</para>
/// </summary>
[JsonConverter(typeof(PortNumberJsonConverter))]
public readonly record struct PortNumber : IComparable<PortNumber> {
    /// <summary>合法端口下界（1）。</summary>
    public const int MinValue = 1;

    /// <summary>合法端口上界（65535）。</summary>
    public const int MaxValue = 65535;

    /// <summary>未设置端口 — 与 default(PortNumber) 等值，不是合法端口。</summary>
    public static PortNumber Empty => default;

    private readonly int? _value;

    /// <summary>获取端口号 — 未设置时返回 0（调用前应先判断 <see cref="IsValid"/>）。</summary>
    public int Value => _value ?? 0;

    /// <summary>是否未设置（未传入端口）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>是否落在合法值域 1–65535。</summary>
    public bool IsValid => _value is >= MinValue and <= MaxValue;

    /// <summary>从整数构造 PortNumber — 超出 1–65535 抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <param name="value">端口号。</param>
    public static PortNumber From(int value) {
        if (!IsInRange(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, $"端口必须在 {MinValue}-{MaxValue} 之间");
        return new PortNumber(value);
    }

    /// <summary>解析整数为 PortNumber — 超出 1–65535 抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <param name="value">端口号整数。</param>
    public static PortNumber Parse(int value) => From(value);

    /// <summary>尝试解析整数为 PortNumber — 超出值域返回 false 并给出未设置端口。</summary>
    /// <param name="value">端口号整数。</param>
    /// <param name="result">解析结果；失败时为未设置端口。</param>
    public static bool TryParse(int value, out PortNumber result) {
        if (IsInRange(value)) {
            result = new PortNumber(value);
            return true;
        }
        result = Empty;
        return false;
    }

    /// <summary>解析字符串为 PortNumber — 空白、非整数或超出 1–65535 抛出 <see cref="ArgumentException"/>。</summary>
    /// <param name="value">端口号字符串。</param>
    public static PortNumber Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (!int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || !IsInRange(parsed))
            throw new ArgumentException($"端口必须是 {MinValue}-{MaxValue} 之间的整数，实际为 \"{value}\"", nameof(value));
        return new PortNumber(parsed);
    }

    /// <summary>尝试解析字符串为 PortNumber — null/空白/非整数/超值域返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为未设置端口。</param>
    public static bool TryParse(string? value, out PortNumber result) {
        if (value is not null
            && int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            && IsInRange(parsed)) {
            result = new PortNumber(parsed);
            return true;
        }
        result = Empty;
        return false;
    }

    /// <summary>按端口号比较 PortNumber。</summary>
    public int CompareTo(PortNumber other) => Value.CompareTo(other.Value);

    private PortNumber(int? value) => _value = value;

    /// <summary>返回端口号字符串（未设置返回 "0"）。</summary>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    private static bool IsInRange(int value) => value >= MinValue && value <= MaxValue;
}

/// <summary>
/// PortNumber 的 JSON 转换器 — 线上格式保持裸数字（1–65535），null 反序列化为未设置端口，0/负值/越界/非数字 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class PortNumberJsonConverter : JsonConverter<PortNumber> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为未设置端口。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 数字为 PortNumber。</summary>
    public override PortNumber Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => PortNumber.Empty,
        JsonTokenType.Number => ReadNumber(reader),
        _ => throw new JsonException($"PortNumber 需要数字，实际为 {reader.TokenType}")
    };

    /// <summary>把 PortNumber 写为 JSON 数字（端口号）。</summary>
    public override void Write(Utf8JsonWriter writer, PortNumber value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);

    private static PortNumber ReadNumber(Utf8JsonReader reader) {
        if (!reader.TryGetInt32(out var port) || !PortNumber.TryParse(port, out var result))
            throw new JsonException($"PortNumber 需要 {PortNumber.MinValue}-{PortNumber.MaxValue} 之间的端口，实际 token 为 {reader.TokenType}");
        return result;
    }
}
