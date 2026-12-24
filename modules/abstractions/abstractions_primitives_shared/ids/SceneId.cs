namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 桌面场景标识 — 字符串型强类型 ID（readonly record struct），统一桌面情景工具、场景状态存储与 CLI 场景命令之间的 sceneId。
/// <para>格式为工具生成的 <c>sc_{timestamp}</c>、测试/调用方自定义的非空场景名；null 与空白归一化为同一空标识；线上 JSON 保持裸字符串。</para>
/// </summary>
[JsonConverter(typeof(SceneIdJsonConverter))]
public readonly record struct SceneId {
    private readonly string? _value;

    /// <summary>从字符串构造 SceneId — null/空白归一化为空标识。</summary>
    /// <param name="value">原始场景标识字符串。</param>
    public SceneId(string? value) => _value = string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>空标识 — 与 default(SceneId) 等值。</summary>
    public static SceneId Empty => default;

    /// <summary>获取原始字符串值 — 空标识返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空标识。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串构造 SceneId（显式工厂别名）。</summary>
    /// <param name="value">原始场景标识字符串，允许 null/空白。</param>
    public static SceneId From(string? value) => new(value);

    /// <summary>解析字符串为 SceneId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">场景标识字符串，不得为 null/空白。</param>
    public static SceneId Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("SceneId 不能为空。", nameof(value));
        return new SceneId(value);
    }

    /// <summary>尝试解析字符串为 SceneId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空标识。</param>
    public static bool TryParse(string? value, out SceneId result) {
        result = new SceneId(value);
        return !result.IsEmpty;
    }

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => _value ?? string.Empty;
}

/// <summary>
/// SceneId 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空标识，非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class SceneIdJsonConverter : JsonConverter<SceneId> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空标识。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 SceneId。</summary>
    public override SceneId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => SceneId.Empty,
        JsonTokenType.String => new SceneId(reader.GetString()),
        _ => throw new JsonException($"SceneId 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 SceneId 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, SceneId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}