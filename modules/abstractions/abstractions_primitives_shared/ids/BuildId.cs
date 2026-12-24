namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 编译任务标识 — 字符串型强类型 ID，替代编译队列/拦截链路中传递的裸字符串 buildId。
/// <para>格式为 <c>b-{counter:D4}</c> 或测试/外部传入的任意非空字符串；null 与空串归一化为同一空标识。</para>
/// </summary>
[JsonConverter(typeof(BuildIdJsonConverter))]
public readonly record struct BuildId {
    private readonly string? _value;

    /// <summary>从字符串构造 BuildId — null 与空串归一化为空标识。</summary>
    /// <param name="value">原始编译标识字符串。</param>
    public BuildId(string? value) => _value = string.IsNullOrEmpty(value) ? null : value;

    /// <summary>空标识 — 与 default(BuildId) 等值。</summary>
    public static BuildId Empty => default;

    /// <summary>获取原始字符串值 — 空标识返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串构造 BuildId（显式工厂别名）。</summary>
    /// <param name="value">原始编译标识字符串，允许 null/空串。</param>
    public static BuildId From(string? value) => new(value);

    /// <summary>解析字符串为 BuildId — null/空串视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">编译标识字符串，不得为 null/空串。</param>
    public static BuildId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0) throw new ArgumentException("BuildId 不能为空。", nameof(value));
        return new BuildId(value);
    }

    /// <summary>尝试解析字符串为 BuildId — 空串或 null 返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空标识。</param>
    public static bool TryParse(string? value, out BuildId result) {
        result = new BuildId(value);
        return !result.IsEmpty;
    }

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => _value ?? string.Empty;
}

/// <summary>
/// BuildId 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空标识。
/// </summary>
public sealed class BuildIdJsonConverter : JsonConverter<BuildId> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空标识。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 BuildId。</summary>
    public override BuildId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => BuildId.Empty,
        JsonTokenType.String => new BuildId(reader.GetString()),
        _ => throw new JsonException($"BuildId 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 BuildId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, BuildId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}