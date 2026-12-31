namespace JoinCode.Abstractions.Values;

/// <summary>
/// 文件扩展名 — 跨接口传递的强类型扩展名；不含点号、归一化为小写。
/// <para>归一化规则：输入 ".PNG"、"png"、" .py " 均归一化为 "png"/"py"；前导点号全部剥离，首尾空白去除，其余点号视为非法。
/// default(FileExtension) 为「未设置」空扩展名（<see cref="IsEmpty"/>），不是合法扩展名；只做纯字符串归一化与校验，不访问文件系统。
/// JSON 线上格式为裸字符串（不含点、小写）。</para>
/// </summary>
[JsonConverter(typeof(FileExtensionJsonConverter))]
public readonly record struct FileExtension : IComparable<FileExtension> {
    /// <summary>空扩展名 — 与 default(FileExtension) 等值，不是合法扩展名。</summary>
    public static FileExtension Empty => default;

    private readonly string? _value;

    /// <summary>获取归一化后的扩展名（不含点、小写）— 空扩展名返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空扩展名（未设置）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串宽松构造扩展名 — null/空白或非法形式归一化为空扩展名；合法输入剥离前导点号并归一化为小写。</summary>
    /// <param name="value">原始扩展名，可带前导点号，允许 null/空白。</param>
    public static FileExtension From(string? value) {
        if (TryNormalize(value, out var normalized))
            return new FileExtension(normalized);
        return Empty;
    }

    /// <summary>解析字符串为扩展名 — null/空白或非法形式抛出 <see cref="ArgumentException"/>。</summary>
    /// <param name="value">扩展名字符串，不得为 null/空白。</param>
    public static FileExtension Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (!TryNormalize(value, out var normalized))
            throw new ArgumentException($"FileExtension 需要不含点号的扩展名，实际为 \"{value}\"", nameof(value));
        return new FileExtension(normalized);
    }

    /// <summary>尝试解析字符串为扩展名 — null/空白或非法形式返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空扩展名。</param>
    public static bool TryParse(string? value, out FileExtension result) {
        if (TryNormalize(value, out var normalized)) {
            result = new FileExtension(normalized);
            return true;
        }
        result = Empty;
        return false;
    }

    /// <summary>按已知映射表推断对应的 MIME — 未命中返回空 MIME。</summary>
    /// <param name="mimeType">命中时输出 MIME；未命中输出空 MIME。</param>
    public bool TryGetMimeType(out MimeType mimeType) {
        if (!IsEmpty && MimeExtensionMap.TryGetMimeType(Value, out var mime)) {
            mimeType = MimeType.Parse(mime);
            return true;
        }
        mimeType = MimeType.Empty;
        return false;
    }

    /// <summary>返回带前导点号的扩展名（如 ".png"）— 空扩展名返回空串，供文件拼接使用。</summary>
    public string ToDotPrefixed() => IsEmpty ? string.Empty : "." + Value;

    /// <summary>按归一化后的扩展名字符串序比较 FileExtension。</summary>
    public int CompareTo(FileExtension other) => string.CompareOrdinal(Value, other.Value);

    private FileExtension(string? value) => _value = value;

    /// <summary>返回归一化后的扩展名（不含点、小写）。</summary>
    public override string ToString() => Value;

    private static bool TryNormalize(string? value, out string normalized) {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var raw = value.Trim().TrimStart('.').ToLowerInvariant();
        if (raw.Length == 0 || raw.IndexOf('.') >= 0) return false;
        foreach (var c in raw) {
            var isTokenChar = char.IsAsciiLetterOrDigit(c) || c is '-' or '_';
            if (!isTokenChar) return false;
        }
        normalized = raw;
        return true;
    }
}

/// <summary>
/// FileExtension 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空扩展名，非法格式或非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class FileExtensionJsonConverter : JsonConverter<FileExtension> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空扩展名。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 FileExtension。</summary>
    public override FileExtension Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => FileExtension.Empty,
        JsonTokenType.String => ReadString(reader.GetString()),
        _ => throw new JsonException($"FileExtension 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 FileExtension 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, FileExtension value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);

    private static FileExtension ReadString(string? text) =>
        FileExtension.TryParse(text, out var extension) ? extension
            : throw new JsonException($"FileExtension 需要不含点号的扩展名，实际为 \"{text}\"");
}
