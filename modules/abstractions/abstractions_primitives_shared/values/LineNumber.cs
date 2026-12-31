namespace JoinCode.Abstractions.Values;

/// <summary>
/// 行号（1-based） — 跨接口传递的强类型行号；合法值域为 >=1，构造时校验。
/// <para>消除「1-based 行号 / 0-based 行偏移」混用导致的 ±1 错位；不提供到 int 的隐式转换，取值必须显式 <see cref="Value"/>。
/// default(LineNumber) 为未设置（<see cref="IsEmpty"/>），不是合法行号；<see cref="IsValid"/> 标识是否落在合法值域。
/// 与 <see cref="LineOffset"/> 之间只允许显式换算：<see cref="ToOffset"/>；禁止直接把 0-based 偏移当作行号传递。
/// JSON 线上格式为裸数字（>=1）。</para>
/// </summary>
[JsonConverter(typeof(LineNumberJsonConverter))]
public readonly record struct LineNumber : IComparable<LineNumber> {
    /// <summary>合法行号下界（1）。</summary>
    public const int MinValue = 1;

    /// <summary>未设置行号 — 与 default(LineNumber) 等值，不是合法行号。</summary>
    public static LineNumber Empty => default;

    private readonly int? _value;

    /// <summary>获取行号 — 未设置时返回 0（调用前应先判断 <see cref="IsValid"/>）。</summary>
    public int Value => _value ?? 0;

    /// <summary>是否未设置（未传入行号）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>是否落在合法值域 >=1。</summary>
    public bool IsValid => _value is >= MinValue;

    /// <summary>从整数构造 LineNumber — 小于 1 抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <param name="value">1-based 行号。</param>
    public static LineNumber From(int value) {
        if (value < MinValue)
            throw new ArgumentOutOfRangeException(nameof(value), value, $"行号必须 >= {MinValue}");
        return new LineNumber(value);
    }

    /// <summary>解析整数为 LineNumber — 小于 1 抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <param name="value">1-based 行号。</param>
    public static LineNumber Parse(int value) => From(value);

    /// <summary>尝试解析整数为 LineNumber — 小于 1 返回 false 并给出未设置行号。</summary>
    /// <param name="value">1-based 行号。</param>
    /// <param name="result">解析结果；失败时为未设置行号。</param>
    public static bool TryParse(int value, out LineNumber result) {
        if (value >= MinValue) {
            result = new LineNumber(value);
            return true;
        }
        result = Empty;
        return false;
    }

    /// <summary>解析字符串为 LineNumber — 空白、非整数或小于 1 抛出 <see cref="ArgumentException"/>。</summary>
    /// <param name="value">行号字符串。</param>
    public static LineNumber Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (!int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < MinValue)
            throw new ArgumentException($"行号必须是 >= {MinValue} 的整数，实际为 \"{value}\"", nameof(value));
        return new LineNumber(parsed);
    }

    /// <summary>尝试解析字符串为 LineNumber — null/空白/非整数/小于 1 返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为未设置行号。</param>
    public static bool TryParse(string? value, out LineNumber result) {
        result = Empty;
        if (value is null) return false;
        return int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            && TryParse(parsed, out result);
    }

    /// <summary>换算为 0-based 行偏移（行号 N 对应偏移 N-1）；未设置时返回未设置偏移。</summary>
    public LineOffset ToOffset() => IsEmpty ? LineOffset.Empty : LineOffset.From(Value - MinValue);

    /// <summary>按行号比较 LineNumber。</summary>
    public int CompareTo(LineNumber other) => Value.CompareTo(other.Value);

    private LineNumber(int? value) => _value = value;

    /// <summary>返回行号字符串（未设置返回 "0"）。</summary>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// LineNumber 的 JSON 转换器 — 线上格式保持裸数字（>=1），null 反序列化为未设置行号，0/负值/非数字 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class LineNumberJsonConverter : JsonConverter<LineNumber> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为未设置行号。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 数字为 LineNumber。</summary>
    public override LineNumber Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => LineNumber.Empty,
        JsonTokenType.Number => ReadNumber(reader),
        _ => throw new JsonException($"LineNumber 需要数字，实际为 {reader.TokenType}")
    };

    /// <summary>把 LineNumber 写为 JSON 数字（行号）。</summary>
    public override void Write(Utf8JsonWriter writer, LineNumber value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);

    private static LineNumber ReadNumber(Utf8JsonReader reader) {
        if (!reader.TryGetInt32(out var line) || !LineNumber.TryParse(line, out var result))
            throw new JsonException($"LineNumber 需要 >= {LineNumber.MinValue} 的行号，实际 token 为 {reader.TokenType}");
        return result;
    }
}
