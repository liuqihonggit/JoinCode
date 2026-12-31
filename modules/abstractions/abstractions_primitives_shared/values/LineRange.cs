namespace JoinCode.Abstractions.Values;

/// <summary>
/// 行范围（1-based，闭区间） — 跨接口传递的强类型行号范围；起点与终点必须同基准且起点不大于终点。
/// <para>内部唯一表示为一对 <see cref="LineNumber"/>（1-based 闭区间）；不提供到 int 的隐式转换，取值必须显式 <see cref="Start"/>/<see cref="End"/>。
/// 0-based 偏移口径由 <see cref="FromOffsets"/> 工厂显式换算进入，禁止混合基准构造。
/// default(LineRange) 为未设置（<see cref="IsEmpty"/>），不是合法范围；<see cref="IsValid"/> 标识两端均合法且起点不大于终点。
/// JSON 线上格式为裸数字数组 [start, end]（1-based，闭区间）。</para>
/// <para>当前无生产消费点：保留公共 API 与既有行为，冻结扩面，不新增生产依赖或实现；确需启用时先登记真实消费场景与验收。</para>
/// </summary>
[JsonConverter(typeof(LineRangeJsonConverter))]
public readonly record struct LineRange {
    /// <summary>未设置范围 — 与 default(LineRange) 等值，不是合法范围。</summary>
    public static LineRange Empty => default;

    private readonly (LineNumber Start, LineNumber End)? _fields;

    /// <summary>范围起点（1-based） — 未设置时返回未设置行号。</summary>
    public LineNumber Start => _fields?.Start ?? LineNumber.Empty;

    /// <summary>范围终点（1-based，闭区间） — 未设置时返回未设置行号。</summary>
    public LineNumber End => _fields?.End ?? LineNumber.Empty;

    /// <summary>是否未设置（未传入范围）。</summary>
    public bool IsEmpty => _fields is null;

    /// <summary>是否为合法范围：两端均已设置且合法、起点不大于终点。</summary>
    public bool IsValid => !IsEmpty && Start.IsValid && End.IsValid && Start.Value <= End.Value;

    /// <summary>闭区间包含的行数（终点 - 起点 + 1）；未设置返回 0。</summary>
    public int Count => IsEmpty ? 0 : End.Value - Start.Value + 1;

    /// <summary>规范形式字符串（如 "3-7"）；未设置返回空串。</summary>
    public string Value => IsEmpty ? string.Empty : $"{Start.Value}-{End.Value}";

    /// <summary>从一对 1-based 行号构造闭区间范围 — 未设置、非法或起点大于终点抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <param name="start">起点行号（1-based）。</param>
    /// <param name="end">终点行号（1-based，闭区间）。</param>
    public static LineRange FromNumbers(LineNumber start, LineNumber end) {
        if (start.IsEmpty || end.IsEmpty)
            throw new ArgumentException("行范围两端行号不能为未设置", nameof(start));
        if (start.Value > end.Value)
            throw new ArgumentOutOfRangeException(nameof(start), start.Value, $"行范围起点 {start.Value} 不能大于终点 {end.Value}");
        return new LineRange((start, end));
    }

    /// <summary>从一对 0-based 行偏移构造闭区间范围 — 偏移换算为行号后按 <see cref="FromNumbers"/> 校验。</summary>
    /// <param name="start">起点偏移（0-based）。</param>
    /// <param name="end">终点偏移（0-based，闭区间）。</param>
    public static LineRange FromOffsets(LineOffset start, LineOffset end) {
        if (start.IsEmpty || end.IsEmpty)
            throw new ArgumentException("行范围两端偏移不能为未设置", nameof(start));
        if (start.Value > end.Value)
            throw new ArgumentOutOfRangeException(nameof(start), start.Value, $"行范围起点偏移 {start.Value} 不能大于终点偏移 {end.Value}");
        return new LineRange((start.ToLineNumber(), end.ToLineNumber()));
    }

    private LineRange((LineNumber Start, LineNumber End)? fields) => _fields = fields;

    /// <summary>返回规范形式字符串（未设置返回空串）。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// LineRange 的 JSON 转换器 — 线上格式保持裸数字数组 [start, end]（1-based 闭区间），null 反序列化为未设置范围，
/// 长度不为 2、端点非法或起点大于终点、非数组 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class LineRangeJsonConverter : JsonConverter<LineRange> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为未设置范围。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 数组为 LineRange。</summary>
    public override LineRange Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => LineRange.Empty,
        JsonTokenType.StartArray => ReadArray(ref reader),
        _ => throw new JsonException($"LineRange 需要数字数组 [start, end]，实际为 {reader.TokenType}")
    };

    /// <summary>把 LineRange 写为 JSON 数字数组 [start, end]。</summary>
    public override void Write(Utf8JsonWriter writer, LineRange value, JsonSerializerOptions options) {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.Start.Value);
        writer.WriteNumberValue(value.End.Value);
        writer.WriteEndArray();
    }

    private static LineRange ReadArray(ref Utf8JsonReader reader) {
        using var document = JsonDocument.ParseValue(ref reader);
        var array = document.RootElement;
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() != 2)
            throw new JsonException("LineRange 需要长度为 2 的合法数字数组 [start, end]");
        if (!array[0].TryGetInt32(out var start) || !array[1].TryGetInt32(out var end)
            || !LineNumber.TryParse(start, out var startNumber) || !LineNumber.TryParse(end, out var endNumber))
            throw new JsonException($"LineRange 端点必须是 >= {LineNumber.MinValue} 的行号");
        if (startNumber.Value > endNumber.Value)
            throw new JsonException($"LineRange 起点 {startNumber.Value} 不能大于终点 {endNumber.Value}");
        return LineRange.FromNumbers(startNumber, endNumber);
    }
}
