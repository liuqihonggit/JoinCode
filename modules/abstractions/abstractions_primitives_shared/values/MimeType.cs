namespace JoinCode.Abstractions.Values;

/// <summary>
/// MIME 类型（开放集合）— 跨接口传递的强类型内容类型；构造时剥离 ";charset=..." 等参数、归一化为小写并校验 type/subtype 形式。
/// <para>default(MimeType) 为「未设置」空类型（<see cref="IsEmpty"/>），不是合法 MIME；只做纯语法归一化与校验，不访问网络、不读写文件。
/// 已有闭集 HTTP 头场景继续使用 <c>HttpContentType</c> 枚举；本类型用于文件/工具内容等开放集合。
/// JSON 线上格式为裸字符串（归一化后的 type/subtype）。</para>
/// </summary>
[JsonConverter(typeof(MimeTypeJsonConverter))]
public readonly record struct MimeType : IComparable<MimeType> {
    /// <summary>空 MIME — 与 default(MimeType) 等值，不是合法 MIME。</summary>
    public static MimeType Empty => default;

    private readonly string? _value;

    /// <summary>获取归一化后的 MIME 字符串（type/subtype，小写）— 空类型返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空类型（未设置）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>获取顶层类型段（type 段，如 "image"）— 空类型返回空串。</summary>
    public string TopLevel {
        get {
            if (_value is null) return string.Empty;
            var slash = _value.IndexOf('/');
            return slash > 0 ? _value[..slash] : string.Empty;
        }
    }

    /// <summary>获取子类型（subtype 段，如 "png"、"svg+xml"）— 空类型返回空串。</summary>
    public string Subtype {
        get {
            if (_value is null) return string.Empty;
            var slash = _value.IndexOf('/');
            return slash >= 0 && slash < _value.Length - 1 ? _value[(slash + 1)..] : string.Empty;
        }
    }

    /// <summary>从字符串宽松构造 MimeType — null/空白或非法形式归一化为空类型；合法输入剥离参数并归一化为小写。</summary>
    /// <param name="value">原始 MIME 字符串，可包含 charset 等参数，允许 null/空白。</param>
    public static MimeType From(string? value) {
        if (TryNormalize(value, out var normalized))
            return new MimeType(normalized);
        return Empty;
    }

    /// <summary>解析字符串为 MimeType — null/空白、缺参数外的非法形式抛出 <see cref="ArgumentException"/>。</summary>
    /// <param name="value">MIME 字符串，不得为 null/空白。</param>
    public static MimeType Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (!TryNormalize(value, out var normalized))
            throw new ArgumentException($"MimeType 需要 type/subtype 形式，实际为 \"{value}\"", nameof(value));
        return new MimeType(normalized);
    }

    /// <summary>尝试解析字符串为 MimeType — null/空白或非法形式返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空类型。</param>
    public static bool TryParse(string? value, out MimeType result) {
        if (TryNormalize(value, out var normalized)) {
            result = new MimeType(normalized);
            return true;
        }
        result = Empty;
        return false;
    }

    /// <summary>按已知映射表从文件扩展名推断 MIME — 未命中返回空类型。</summary>
    /// <param name="extension">文件扩展名（不含点）。</param>
    public static MimeType FromExtension(FileExtension extension) =>
        MimeExtensionMap.TryGetMimeType(extension.Value, out var mimeType) ? Parse(mimeType) : Empty;

    /// <summary>按已知映射表推断对应的文件扩展名（不含点）— 未命中返回空扩展名。</summary>
    /// <param name="extension">命中时输出扩展名；未命中输出空扩展名。</param>
    public bool TryGetExtension(out FileExtension extension) {
        if (!IsEmpty && MimeExtensionMap.TryGetExtension(Value, out var ext)) {
            extension = FileExtension.From(ext);
            return true;
        }
        extension = FileExtension.Empty;
        return false;
    }

    /// <summary>按归一化后的 MIME 字符串序比较 MimeType。</summary>
    public int CompareTo(MimeType other) => string.CompareOrdinal(Value, other.Value);

    private MimeType(string? value) => _value = value;

    /// <summary>返回归一化后的 MIME 字符串。</summary>
    public override string ToString() => Value;

    private static bool TryNormalize(string? value, out string normalized) {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var raw = value;
        var semiIndex = raw.IndexOf(';');
        if (semiIndex >= 0) raw = raw[..semiIndex];
        raw = raw.Trim().ToLowerInvariant();
        if (raw.Length == 0) return false;

        var slashIndex = raw.IndexOf('/');
        if (slashIndex <= 0 || slashIndex == raw.Length - 1) return false;
        var type = raw[..slashIndex];
        var subType = raw[(slashIndex + 1)..];
        if (!IsToken(type) || !IsToken(subType)) return false;

        normalized = raw;
        return true;
    }

    private static bool IsToken(ReadOnlySpan<char> token) {
        if (token.Length == 0) return false;
        foreach (var c in token) {
            var isTokenChar = char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '+' or '!' or '#' or '$' or '&' or '^';
            if (!isTokenChar) return false;
        }
        return true;
    }
}

/// <summary>
/// MimeType 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空类型，非法格式或非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class MimeTypeJsonConverter : JsonConverter<MimeType> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空类型。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 MimeType。</summary>
    public override MimeType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => MimeType.Empty,
        JsonTokenType.String => ReadString(reader.GetString()),
        _ => throw new JsonException($"MimeType 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 MimeType 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, MimeType value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);

    private static MimeType ReadString(string? text) =>
        MimeType.TryParse(text, out var mime) ? mime
            : throw new JsonException($"MimeType 需要 type/subtype 形式，实际为 \"{text}\"");
}

/// <summary>
/// MIME 与扩展名的纯内存映射表 — 只做字符串互查，不访问文件系统或网络；与 <c>MimeExtensionCatalog</c> 同一组常见类型。
/// </summary>
internal static class MimeExtensionMap {
    private static readonly IReadOnlyDictionary<string, string> MimeToExtension =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            ["application/pdf"] = "pdf",
            ["application/json"] = "json",
            ["text/csv"] = "csv",
            ["text/plain"] = "txt",
            ["text/html"] = "html",
            ["text/markdown"] = "md",
            ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"] = "docx",
            ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"] = "xlsx",
            ["application/vnd.openxmlformats-officedocument.presentationml.presentation"] = "pptx",
            ["application/msword"] = "doc",
            ["application/vnd.ms-excel"] = "xls",
            ["audio/mpeg"] = "mp3",
            ["audio/wav"] = "wav",
            ["audio/ogg"] = "ogg",
            ["video/mp4"] = "mp4",
            ["video/webm"] = "webm",
            ["image/png"] = "png",
            ["image/jpeg"] = "jpg",
            ["image/gif"] = "gif",
            ["image/webp"] = "webp",
            ["image/svg+xml"] = "svg",
            ["application/zip"] = "zip",
            ["application/gzip"] = "gz",
        };

    private static readonly IReadOnlyDictionary<string, string> ExtensionToMime =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            ["png"] = "image/png",
            ["jpg"] = "image/jpeg",
            ["jpeg"] = "image/jpeg",
            ["gif"] = "image/gif",
            ["webp"] = "image/webp",
            ["svg"] = "image/svg+xml",
            ["pdf"] = "application/pdf",
            ["json"] = "application/json",
            ["csv"] = "text/csv",
            ["txt"] = "text/plain",
            ["html"] = "text/html",
            ["md"] = "text/markdown",
            ["docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ["xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ["pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            ["doc"] = "application/msword",
            ["xls"] = "application/vnd.ms-excel",
            ["mp3"] = "audio/mpeg",
            ["wav"] = "audio/wav",
            ["ogg"] = "audio/ogg",
            ["mp4"] = "video/mp4",
            ["webm"] = "video/webm",
            ["zip"] = "application/zip",
            ["gz"] = "application/gzip",
        };

    /// <summary>按 MIME 查扩展名（不含点）— 未命中返回 false。</summary>
    internal static bool TryGetExtension(string mimeType, [NotNullWhen(true)] out string? extension) =>
        MimeToExtension.TryGetValue(mimeType, out extension);

    /// <summary>按扩展名（不含点）查 MIME — 未命中返回 false。</summary>
    internal static bool TryGetMimeType(string extension, [NotNullWhen(true)] out string? mimeType) =>
        ExtensionToMime.TryGetValue(extension, out mimeType);
}
