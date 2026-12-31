namespace JoinCode.Abstractions.Values;

/// <summary>
/// 行偏移（0-based） — 跨接口传递的强类型行偏移；合法值域为 >=0，构造时校验。
/// <para>与 <see cref="LineNumber"/>（1-based 行号）量纲分开，消除「1-based 行号 / 0-based 偏移」混用导致的 ±1 错位；
/// 不提供到 int 的隐式转换，取值必须显式 <see cref="Value"/>。
/// default(LineOffset) 为未设置（<see cref="IsEmpty"/>），不是合法偏移；<see cref="IsValid"/> 标识是否落在合法值域。
/// 与 <see cref="LineNumber"/> 之间只允许显式换算：<see cref="ToLineNumber"/>；禁止直接把行号当作偏移传递。
/// JSON 线上格式为裸数字（>=0）。</para>
/// </summary>
[JsonConverter(typeof(LineOffsetJsonConverter))]
public readonly record struct LineOffset : IComparable<LineOffset> {
    /// <summary>合法偏移下界（0）。</summary>
    public const int MinValue = 0;

    /// <summary>未设置偏移 — 与 default(LineOffset) 等值，不是合法偏移。</summary>
    public static LineOffset Empty => default;

    private readonly int? _value;

    /// <summary>获取偏移值 — 未设置时返回 0（调用前应先判断 <see cref="IsValid"/>）。</summary>
    public int Value => _value ?? 0;

    /// <summary>是否未设置（未传入偏移）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>是否落在合法值域 >=0。</summary>
    public bool IsValid => _value is >= MinValue;

    /// <summary>从整数构造 LineOffset — 负值抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <param name="value">0-based 行偏移。</param>
    public static LineOffset From(int value) {
        if (value < MinValue)
            throw new ArgumentOutOfRangeException(nameof(value), value, $"行偏移不能为负值（>= {MinValue}）");
        return new LineOffset(value);
    }

    /// <summary>解析整数为 LineOffset — 负值抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <param name="value">0-based 行偏移。</param>
    public static LineOffset Parse(int value) => From(value);

    /// <summary>尝试解析整数为 LineOffset — 负值返回 false 并给出未设置偏移。</summary>
    /// <param name="value">0-based 行偏移。</param>
    /// <param name="result">解析结果；失败时为未设置偏移。</param>
    public static bool TryParse(int value, out LineOffset result) {
        if (value >= MinValue) {
            result = new LineOffset(value);
            return true;
        }
        result = Empty;
        return false;
    }

    /// <summary>解析字符串为 LineOffset — 空白、非整数或负值抛出 <see cref="ArgumentException"/>。</summary>
    /// <param name="value">偏移字符串。</param>
    public static LineOffset Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (!int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < MinValue)
            throw new ArgumentException($"行偏移必须是 >= {MinValue} 的整数，实际为 \"{value}\"", nameof(value));
        return new LineOffset(parsed);
    }

    /// <summary>尝试解析字符串为 LineOffset — null/空白/非整数/负值返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为未设置偏移。</param>
    public static bool TryParse(string? value, out LineOffset result) {
        result = Empty;
        if (value is null) return false;
        return int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            && TryParse(parsed, out result);
    }

    /// <summary>换算为 1-based 行号（偏移 N 对应行号 N+1）；未设置时返回未设置行号。</summary>
    public LineNumber ToLineNumber() => IsEmpty ? LineNumber.Empty : LineNumber.From(Value + LineNumber.MinValue);

    /// <summary>按偏移值比较 LineOffset。</summary>
    public int CompareTo(LineOffset other) => Value.CompareTo(other.Value);

    private LineOffset(int? value) => _value = value;

    /// <summary>返回偏移字符串（未设置返回 "0"）。</summary>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// LineOffset 的 JSON 转换器 — 线上格式保持裸数字（>=0），null 反序列化为未设置偏移，负值/非数字 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class LineOffsetJsonConverter : JsonConverter<LineOffset> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为未设置偏移。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 数字为 LineOffset。</summary>
    public override LineOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => LineOffset.Empty,
        JsonTokenType.Number => ReadNumber(reader),
        _ => throw new JsonException($"LineOffset 需要数字，实际为 {reader.TokenType}")
    };

    /// <summary>把 LineOffset 写为 JSON 数字（偏移值）。</summary>
    public override void Write(Utf8JsonWriter writer, LineOffset value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);

    private static LineOffset ReadNumber(Utf8JsonReader reader) {
        if (!reader.TryGetInt32(out var offset) || !LineOffset.TryParse(offset, out var result))
            throw new JsonException($"LineOffset 需要 >= {LineOffset.MinValue} 的偏移，实际 token 为 {reader.TokenType}");
        return result;
    }
}
