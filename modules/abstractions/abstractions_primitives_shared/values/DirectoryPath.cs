namespace JoinCode.Abstractions.Values;

/// <summary>
/// 目录路径 — 跨接口传递的强类型目录路径；构造时归一化分隔符与尾分隔符，不执行文件系统 IO。
/// <para>与 <see cref="FilePath"/> 语义分开、不可互相隐式转换；null/空白串归一化为空路径（<see cref="IsEmpty"/>），
/// 与 default 等值；不检查存在性。JSON 线上格式为裸字符串。</para>
/// </summary>
[JsonConverter(typeof(DirectoryPathJsonConverter))]
public readonly record struct DirectoryPath : IComparable<DirectoryPath> {
    /// <summary>空目录路径 — 与 default(DirectoryPath) 等值。</summary>
    public static DirectoryPath Empty => default;

    private readonly string? _value;

    /// <summary>获取归一化后的目录路径文本 — 空路径返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空目录路径。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>是否为绝对路径（仅按当前平台语义做纯字符串判断，不访问文件系统）。</summary>
    public bool IsAbsolute => _value is not null && Path.IsPathFullyQualified(_value);

    /// <summary>从字符串构造 DirectoryPath — null/空白归一化为空路径；其余按 PathNormalizer 归一化分隔符与尾分隔符。</summary>
    /// <param name="value">原始目录路径字符串，允许 null/空白。</param>
    public static DirectoryPath From(string? value) {
        if (string.IsNullOrWhiteSpace(value)) return Empty;
        var normalized = PathNormalizer.Normalize(value);
        return normalized.Length == 0 ? Empty : new DirectoryPath(normalized);
    }

    /// <summary>解析字符串为 DirectoryPath — null/空白或归一化后为空时抛出。</summary>
    /// <param name="value">目录路径字符串，不得为 null/空白。</param>
    public static DirectoryPath Parse(string value) {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var normalized = PathNormalizer.Normalize(value);
        if (normalized.Length == 0) throw new ArgumentException("目录路径归一化后为空", nameof(value));
        return new DirectoryPath(normalized);
    }

    /// <summary>尝试解析字符串为 DirectoryPath — null/空白或归一化后为空返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空路径。</param>
    public static bool TryParse(string? value, out DirectoryPath result) {
        result = From(value);
        return !result.IsEmpty;
    }

    /// <summary>按归一化后的目录路径字符串序比较 DirectoryPath。</summary>
    public int CompareTo(DirectoryPath other) => string.CompareOrdinal(Value, other.Value);

    private DirectoryPath(string? value) => _value = value;

    /// <summary>返回归一化后的目录路径文本。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// DirectoryPath 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空路径，非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class DirectoryPathJsonConverter : JsonConverter<DirectoryPath> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空路径。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 DirectoryPath（按 From 规则归一化）。</summary>
    public override DirectoryPath Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => DirectoryPath.Empty,
        JsonTokenType.String => DirectoryPath.From(reader.GetString()),
        _ => throw new JsonException($"DirectoryPath 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 DirectoryPath 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, DirectoryPath value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}
