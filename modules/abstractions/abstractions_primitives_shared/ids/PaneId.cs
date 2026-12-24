namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 终端面板标识 — 字符串型强类型 ID，替代跨接口传递的裸字符串 paneId。
/// <para>取值范围由各面板后端决定（tmux 的 %N、iTerm2 的 iterm2-N、进程内占位的队友 ID），此处不做格式校验。</para>
/// <para>空值语义由 <see cref="IsEmpty"/> 判定；null 与空串归一化为同一空标识，与 default(PaneId) 相等。</para>
/// </summary>
[JsonConverter(typeof(PaneIdJsonConverter))]
public readonly record struct PaneId {
    private readonly string? _value;

    /// <summary>从字符串构造 PaneId — null 与空串归一化为空标识。</summary>
    /// <param name="value">原始面板标识字符串。</param>
    public PaneId(string? value) => _value = string.IsNullOrEmpty(value) ? null : value;

    /// <summary>空标识 — 与 default(PaneId) 等值。</summary>
    public static PaneId Empty => default;

    /// <summary>获取原始字符串值 — 空标识返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串构造 PaneId（显式工厂别名）。</summary>
    /// <param name="value">原始面板标识字符串，允许 null/空串。</param>
    public static PaneId From(string? value) => new(value);

    /// <summary>解析字符串为 PaneId — null 视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">面板标识字符串，不得为 null。</param>
    public static PaneId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        return new PaneId(value);
    }

    /// <summary>尝试解析字符串为 PaneId — 空串或 null 返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空标识。</param>
    public static bool TryParse(string? value, out PaneId result) {
        result = new PaneId(value);
        return !result.IsEmpty;
    }

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => _value ?? string.Empty;
}

/// <summary>
/// PaneId 的 JSON 转换器 — 线上格式保持裸字符串（与历史 string 字段完全兼容），null 反序列化为空标识。
/// </summary>
public sealed class PaneIdJsonConverter : JsonConverter<PaneId> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空标识。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 PaneId。</summary>
    public override PaneId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => PaneId.Empty,
        JsonTokenType.String => new PaneId(reader.GetString()),
        _ => throw new JsonException($"PaneId 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 PaneId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, PaneId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}