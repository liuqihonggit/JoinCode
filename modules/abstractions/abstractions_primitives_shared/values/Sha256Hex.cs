namespace JoinCode.Abstractions.Values;

/// <summary>
/// SHA-256 十六进制摘要 — 固定 64 位小写十六进制字符串的强类型值；统一长度/字符集校验并归一化小写。
/// <para>default(Sha256Hex) 为「未设置」空摘要（<see cref="IsEmpty"/>），不是合法摘要；不同算法请另建类型（如 Md5Hex），不要复用。
/// 只做纯格式校验，不执行任何 IO。JSON 线上格式为裸字符串（64 位小写 hex）。</para>
/// </summary>
[JsonConverter(typeof(Sha256HexJsonConverter))]
public readonly record struct Sha256Hex : IComparable<Sha256Hex> {
    /// <summary>空摘要 — 与 default(Sha256Hex) 等值，不是合法摘要值。</summary>
    public static Sha256Hex Empty => default;

    /// <summary>SHA-256 十六进制字符串长度（64）。</summary>
    public const int Length = 64;

    private readonly string? _value;

    /// <summary>获取 64 位小写十六进制摘要字符串 — 空摘要返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空摘要（未设置）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>解析 SHA-256 十六进制摘要 — 必须为 64 位十六进制字符（大小写均可），归一化为小写。</summary>
    /// <param name="value">64 位十六进制字符串。</param>
    public static Sha256Hex Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (!TryNormalize(value, out var normalized))
            throw new ArgumentException($"Sha256Hex 需要 64 位十六进制字符串，实际长度 {value.Length}", nameof(value));
        return new Sha256Hex(normalized);
    }

    /// <summary>尝试解析 SHA-256 十六进制摘要 — null/空串/长度或字符不合法返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空摘要。</param>
    public static bool TryParse(string? value, out Sha256Hex result) {
        if (value is not null && TryNormalize(value, out var normalized)) {
            result = new Sha256Hex(normalized);
            return true;
        }
        result = Empty;
        return false;
    }

    /// <summary>计算字节序列的 SHA-256 摘要（64 位小写十六进制）。</summary>
    /// <param name="bytes">待计算摘要的字节序列。</param>
    public static Sha256Hex FromBytes(ReadOnlySpan<byte> bytes) {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(bytes, hash);
        return new Sha256Hex(Convert.ToHexStringLower(hash));
    }

    /// <summary>按摘要字符串序比较 Sha256Hex。</summary>
    public int CompareTo(Sha256Hex other) => string.CompareOrdinal(Value, other.Value);

    private Sha256Hex(string? value) => _value = value;

    /// <summary>返回 64 位小写十六进制摘要字符串。</summary>
    public override string ToString() => Value;

    private static bool TryNormalize(string value, out string normalized) {
        normalized = string.Empty;
        if (value.Length != Length) return false;
        foreach (var c in value) {
            if (!Uri.IsHexDigit(c)) return false;
        }
        normalized = value.ToLowerInvariant();
        return true;
    }
}

/// <summary>
/// Sha256Hex 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空摘要，格式非法或非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class Sha256HexJsonConverter : JsonConverter<Sha256Hex> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空摘要。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 Sha256Hex。</summary>
    public override Sha256Hex Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => Sha256Hex.Empty,
        JsonTokenType.String => ReadString(reader.GetString()),
        _ => throw new JsonException($"Sha256Hex 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 Sha256Hex 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, Sha256Hex value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);

    private static Sha256Hex ReadString(string? text) =>
        Sha256Hex.TryParse(text, out var hash) ? hash
            : throw new JsonException($"Sha256Hex 需要 64 位十六进制字符串，实际为 \"{text}\"");
}
