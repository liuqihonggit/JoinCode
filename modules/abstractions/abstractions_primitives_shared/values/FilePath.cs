namespace JoinCode.Abstractions.Values;

/// <summary>
/// 文件路径 — 跨接口传递的强类型文件路径；构造时归一化分隔符与尾分隔符，不执行文件系统 IO。
/// <para>null/空白串归一化为空路径（<see cref="IsEmpty"/>），与 default 等值；不检查存在性、可写性，
/// 不做真实路径解析（安全判定仍由 PathValidator 负责）。JSON 线上格式为裸字符串。</para>
/// </summary>
[JsonConverter(typeof(FilePathJsonConverter))]
public readonly record struct FilePath : IComparable<FilePath> {
    /// <summary>空路径 — 与 default(FilePath) 等值。</summary>
    public static FilePath Empty => default;

    private readonly string? _value;

    /// <summary>获取归一化后的路径文本 — 空路径返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空路径。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>是否为绝对路径（仅按当前平台语义做纯字符串判断，不访问文件系统）。</summary>
    public bool IsAbsolute => _value is not null && Path.IsPathFullyQualified(_value);

    /// <summary>从字符串构造 FilePath — null/空白归一化为空路径；其余按 PathNormalizer 归一化分隔符与尾分隔符。</summary>
    /// <param name="value">原始路径字符串，允许 null/空白。</param>
    public static FilePath From(string? value) {
        if (string.IsNullOrWhiteSpace(value)) return Empty;
        var normalized = PathNormalizer.Normalize(value);
        return normalized.Length == 0 ? Empty : new FilePath(normalized);
    }

    /// <summary>解析字符串为 FilePath — null/空白或归一化后为空时抛出。</summary>
    /// <param name="value">路径字符串，不得为 null/空白。</param>
    public static FilePath Parse(string value) {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var normalized = PathNormalizer.Normalize(value);
        if (normalized.Length == 0) throw new ArgumentException("路径归一化后为空", nameof(value));
        return new FilePath(normalized);
    }

    /// <summary>尝试解析字符串为 FilePath — null/空白或归一化后为空返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空路径。</param>
    public static bool TryParse(string? value, out FilePath result) {
        result = From(value);
        return !result.IsEmpty;
    }

    /// <summary>相对路径按指定根目录解析为完整路径；已是绝对路径或空路径时原样返回。</summary>
    /// <param name="root">相对路径的根目录。</param>
    public FilePath ResolveAgainst(DirectoryPath root) {
        if (IsEmpty || IsAbsolute || root.IsEmpty) return this;
        return From(Path.Combine(root.Value, Value));
    }

    /// <summary>按归一化后的路径字符串序比较 FilePath。</summary>
    public int CompareTo(FilePath other) => string.CompareOrdinal(Value, other.Value);

    private FilePath(string? value) => _value = value;

    /// <summary>返回归一化后的路径文本。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// FilePath 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空路径，非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class FilePathJsonConverter : JsonConverter<FilePath> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空路径。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 FilePath（按 From 规则归一化）。</summary>
    public override FilePath Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => FilePath.Empty,
        JsonTokenType.String => FilePath.From(reader.GetString()),
        _ => throw new JsonException($"FilePath 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 FilePath 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, FilePath value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}
