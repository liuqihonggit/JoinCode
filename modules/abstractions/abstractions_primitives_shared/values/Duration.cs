namespace JoinCode.Abstractions.Values;

/// <summary>
/// 时长 — 跨接口传递的强类型时间间隔；内部唯一表示为 <see cref="TimeSpan"/>，只能通过显式单位工厂构造。
/// <para>消除「秒/毫秒/分钟同为 int」的量纲混用；不提供到 int/TimeSpan 的隐式转换，取值必须显式。
/// default 表示零时长（<see cref="Zero"/>）。不替代「参数目录声明单位」的 <c>DurationUnit</c> 元数据。
/// JSON 线上格式为 ISO 8601 常量格式字符串（如 <c>00:01:30</c>）；配置 DTO 仍保留原 int 字段，由映射层转换。</para>
/// </summary>
[JsonConverter(typeof(DurationJsonConverter))]
public readonly record struct Duration : IComparable<Duration> {
    /// <summary>零时长 — 与 default(Duration) 等值。</summary>
    public static Duration Zero => default;

    /// <summary>底层时间间隔值。</summary>
    public TimeSpan Value { get; }

    /// <summary>是否为零时长。</summary>
    public bool IsZero => Value == TimeSpan.Zero;

    /// <summary>从毫秒构造 Duration。</summary>
    /// <param name="value">毫秒数。</param>
    public static Duration FromMilliseconds(long value) => new(TimeSpan.FromMilliseconds(value));

    /// <summary>从毫秒构造 Duration（小数毫秒）。</summary>
    /// <param name="value">毫秒数。</param>
    public static Duration FromMilliseconds(double value) => new(TimeSpan.FromMilliseconds(value));

    /// <summary>从秒构造 Duration。</summary>
    /// <param name="value">秒数。</param>
    public static Duration FromSeconds(double value) => new(TimeSpan.FromSeconds(value));

    /// <summary>从分钟构造 Duration。</summary>
    /// <param name="value">分钟数。</param>
    public static Duration FromMinutes(double value) => new(TimeSpan.FromMinutes(value));

    /// <summary>从 TimeSpan 构造 Duration。</summary>
    /// <param name="value">已有 TimeSpan 值。</param>
    public static Duration FromTimeSpan(TimeSpan value) => new(value);

    /// <summary>整毫秒总时长（向零截断）。</summary>
    public long TotalMilliseconds => (long)Value.TotalMilliseconds;

    /// <summary>总秒数（含小数）。</summary>
    public double TotalSeconds => Value.TotalSeconds;

    /// <summary>按时间间隔长短比较 Duration。</summary>
    public int CompareTo(Duration other) => Value.CompareTo(other.Value);

    /// <summary>按 ISO 8601 常量格式（"c"，如 <c>00:01:30</c>）输出。</summary>
    public override string ToString() => Value.ToString("c", CultureInfo.InvariantCulture);

    private Duration(TimeSpan value) => Value = value;
}

/// <summary>
/// Duration 的 JSON 转换器 — 线上格式为 ISO 8601 常量格式字符串，null 反序列化为零时长，非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class DurationJsonConverter : JsonConverter<Duration> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为零时长。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 Duration。</summary>
    public override Duration Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => Duration.Zero,
        JsonTokenType.String => ReadConstant(reader.GetString()),
        _ => throw new JsonException($"Duration 需要 ISO 8601 字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 Duration 写为 ISO 8601 常量格式字符串。</summary>
    public override void Write(Utf8JsonWriter writer, Duration value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value.ToString("c", CultureInfo.InvariantCulture));

    private static Duration ReadConstant(string? text) {
        if (string.IsNullOrWhiteSpace(text) || !TimeSpan.TryParseExact(text, "c", CultureInfo.InvariantCulture, out var span))
            throw new JsonException($"Duration 需要 ISO 8601 常量格式字符串（如 00:01:30），实际为 {text}");
        return Duration.FromTimeSpan(span);
    }
}
