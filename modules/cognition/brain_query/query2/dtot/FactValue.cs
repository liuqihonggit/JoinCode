namespace Core.Query.DToT;

/// <summary>
/// D-ToT 谓词求值用的轻量事实值 — 只承载状态机 yml 里出现过的四类值。
/// </summary>
[JsonConverter(typeof(FactValueJsonConverter))]
internal readonly struct FactValue : IEquatable<FactValue> {
    private FactValue(FactKind kind, string stringValue, int intValue, bool boolValue, string[] items) {
        Kind = kind;
        StringValue = stringValue;
        IntValue = intValue;
        BoolValue = boolValue;
        Items = items;
    }

    /// <summary>值类别。</summary>
    public FactKind Kind { get; }

    /// <summary>字符串值（仅 <see cref="FactKind.String"/> 有效）。</summary>
    public string StringValue { get; }

    /// <summary>整数值（仅 <see cref="FactKind.Int"/> 有效）。</summary>
    public int IntValue { get; }

    /// <summary>布尔值（仅 <see cref="FactKind.Bool"/> 有效）。</summary>
    public bool BoolValue { get; }

    /// <summary>字符串数组值（仅 <see cref="FactKind.StringArray"/> 有效）。</summary>
    public string[] Items { get; }

    /// <summary>构造字符串事实。</summary>
    public static FactValue FromString(string value) => new(FactKind.String, value, 0, false, []);

    /// <summary>构造整数事实。</summary>
    public static FactValue FromInt(int value) => new(FactKind.Int, string.Empty, value, false, []);

    /// <summary>构造布尔事实。</summary>
    public static FactValue FromBool(bool value) => new(FactKind.Bool, string.Empty, 0, value, []);

    /// <summary>构造字符串数组事实。</summary>
    public static FactValue FromArray(string[] value) => new(FactKind.StringArray, string.Empty, 0, false, value);

    /// <summary>该值在语义上是否为空（空串/空白串/空数组/0/false）。</summary>
    public bool IsEmpty => Kind switch {
        FactKind.String => string.IsNullOrWhiteSpace(StringValue),
        FactKind.Int => IntValue == 0,
        FactKind.Bool => !BoolValue,
        FactKind.StringArray => Items.Length == 0,
        _ => true,
    };

    /// <inheritdoc />
    public bool Equals(FactValue other) {
        if (Kind != other.Kind) return false;
        return Kind switch {
            FactKind.String => string.Equals(StringValue, other.StringValue, StringComparison.Ordinal),
            FactKind.Int => IntValue == other.IntValue,
            FactKind.Bool => BoolValue == other.BoolValue,
            FactKind.StringArray => Items.AsSpan().SequenceEqual(other.Items),
            _ => false,
        };
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FactValue other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Kind switch {
        FactKind.String => HashCode.Combine(Kind, StringValue),
        FactKind.Int => HashCode.Combine(Kind, IntValue),
        FactKind.Bool => HashCode.Combine(Kind, BoolValue),
        FactKind.StringArray => CombineItems(Items),
        _ => (int)Kind,
    };

    private static int CombineItems(string[] items) {
        var hash = new HashCode();
        hash.Add(FactKind.StringArray);
        foreach (var item in items) {
            hash.Add(item, StringComparer.Ordinal);
        }
        return hash.ToHashCode();
    }

    /// <summary>以字符串形式呈现（用于证据文本与日志）。</summary>
    public override string ToString() => Kind switch {
        FactKind.String => StringValue,
        FactKind.Int => IntValue.ToString(CultureInfo.InvariantCulture),
        FactKind.Bool => BoolValue ? "true" : "false",
        FactKind.StringArray => string.Join(",", Items),
        _ => string.Empty,
    };
}
