namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 旧字符串强类型 ID 的统一值内核 — 统一空值归一化、取值、比较与格式化语义。
/// </summary>
internal readonly record struct StringIdValue : IComparable<StringIdValue> {
    private readonly string? _raw;

    private StringIdValue(string? raw) => _raw = raw;

    /// <summary>null 与空串归一化为空值，其余保留原始字符串。</summary>
    internal static StringIdValue FromNullOrEmpty(string? value) =>
        new(string.IsNullOrEmpty(value) ? null : value);

    /// <summary>null、空串与空白归一化为空值，其余保留原始字符串。</summary>
    internal static StringIdValue FromNullOrWhiteSpace(string? value) =>
        new(string.IsNullOrWhiteSpace(value) ? null : value);

    /// <summary>保留已校验的原始字符串。</summary>
    internal static StringIdValue FromExact(string value) => new(value);

    /// <summary>获取原始字符串值 — 空值返回空串。</summary>
    internal string Value => _raw ?? string.Empty;

    /// <summary>是否为空值。</summary>
    internal bool IsEmpty => _raw is null;

    /// <summary>按原始字符串序比较。</summary>
    public int CompareTo(StringIdValue other) => string.CompareOrdinal(Value, other.Value);

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}
