namespace JoinCode.Abstractions.Values;

/// <summary>/// 提示词槽位片段优先级 — 强类型整数，数值大者在同槽装配中先出现。
/// <para>合法值域为 0–1000，缺省值为 50；不提供到 int 的隐式转换，取值必须显式 <see cref="Value"/>。</para>
/// </summary>
[JsonConverter(typeof(PromptPriorityJsonConverter))]
public readonly record struct PromptPriority : IComparable<PromptPriority> {
    /// <summary>合法优先级下界（0）。</summary>
    public const int MinValue = 0;

    /// <summary>合法优先级上界（1000）。</summary>
    public const int MaxValue = 1000;

    /// <summary>片段未声明 priority 时的默认优先级（50）。</summary>
    public static PromptPriority Default => new(50);

    private readonly int _value;

    /// <summary>获取优先级数值。</summary>
    public int Value => _value;

    /// <summary>是否为零（最低优先级）。</summary>
    public bool IsZero => _value == 0;

    /// <summary>从整数构造 PromptPriority — 超出 0–1000 抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <param name="value">优先级数值。</param>
    public static PromptPriority From(int value) {
        if (!IsInRange(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, $"优先级必须在 {MinValue}-{MaxValue} 之间");
        return new PromptPriority(value);
    }

    /// <summary>尝试解析整数为 PromptPriority — 超出值域返回 false 并给出零值。</summary>
    /// <param name="value">优先级数值。</param>
    /// <param name="result">解析结果；失败时为零值。</param>
    public static bool TryParse(int value, out PromptPriority result) {
        if (IsInRange(value)) {
            result = new PromptPriority(value);
            return true;
        }
        result = default;
        return false;
    }

    /// <summary>按优先级数值比较 PromptPriority。</summary>
    public int CompareTo(PromptPriority other) => _value.CompareTo(other._value);

    private PromptPriority(int value) => _value = value;

    /// <summary>返回优先级数值字符串。</summary>
    public override string ToString() => _value.ToString(CultureInfo.InvariantCulture);

    private static bool IsInRange(int value) => value >= MinValue && value <= MaxValue;
}

/// <summary>
/// PromptPriority 的 JSON 转换器 — 线上格式为裸数字，越界或非数字 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class PromptPriorityJsonConverter : IntegerValueJsonConverter<PromptPriority> {
    /// <inheritdoc/>
    protected override long MinValue => PromptPriority.MinValue;

    /// <inheritdoc/>
    protected override long MaxValue => PromptPriority.MaxValue;

    /// <inheritdoc/>
    protected override PromptPriority FromRaw(long raw) => PromptPriority.From((int)raw);

    /// <inheritdoc/>
    protected override long ToRaw(PromptPriority value) => value.Value;
}
