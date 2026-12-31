namespace JoinCode.Abstractions.Values;

/// <summary>
/// argv 确认码 — SHA-256 摘要前 6 位十六进制展示/确认码；固定 6 位小写 hex，统一大小写与可选 '#' 前缀归一化。
/// <para>default(ArgvHash) 为「未设置」空码（<see cref="IsEmpty"/>），不是合法确认码。
/// 长度语义与 <see cref="Sha256Hex"/>（64 位完整摘要）不同：本类型只截取前 6 位，禁止复用 <see cref="Sha256Hex"/>，两者也不可互相隐式转换。
/// 只做纯格式校验，不执行 IO；确认码只用于防意图反推/参数漂移，不是加密绑定，不能替代人类授权。</para>
/// <para>归一化规则（写死于此）：入参允许首尾空白与一个/多个前导 '#' 前缀；归一化时先去除首尾空白、再去除前导 '#'，
/// 余下内容必须恰为 6 位十六进制字符（0-9 a-f），最终统一归一化为小写；null/空串/长度不符/含非 hex 字符均视为非法。
/// JSON 线上格式为裸字符串（6 位小写 hex）。</para>
/// </summary>
[JsonConverter(typeof(ArgvHashJsonConverter))]
public readonly record struct ArgvHash : IComparable<ArgvHash> {
    /// <summary>空确认码 — 与 default(ArgvHash) 等值，不是合法确认码。</summary>
    public static ArgvHash Empty => default;

    /// <summary>确认码长度（SHA-256 前 6 位 hex，对应 3 字节摘要）。</summary>
    public const int HashChars = 6;

    private readonly string? _value;

    /// <summary>获取 6 位小写 hex 确认码字符串 — 空码返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空码（未设置）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>解析确认码字符串 — 允许首尾空白与前导 '#'，必须恰为 6 位十六进制字符，否则抛出。</summary>
    /// <param name="value">确认码字符串。</param>
    public static ArgvHash Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (!TryNormalize(value, out var normalized))
            throw new ArgumentException($"ArgvHash 需要 {HashChars} 位十六进制确认码，实际为 \"{value}\"", nameof(value));
        return new ArgvHash(normalized);
    }

    /// <summary>尝试解析确认码字符串 — null/空串/长度不符/含非 hex 字符返回 false 并给出空码。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空码。</param>
    public static bool TryParse(string? value, out ArgvHash result) {
        if (value is not null && TryNormalize(value, out var normalized)) {
            result = new ArgvHash(normalized);
            return true;
        }
        result = Empty;
        return false;
    }

    /// <summary>从已有 32 字节 SHA-256 摘要构造确认码 — 取前 3 字节对应的 6 位小写 hex。</summary>
    /// <param name="digest">SHA-256 摘要字节序列（至少 3 字节）。</param>
    public static ArgvHash FromSha256Digest(ReadOnlySpan<byte> digest) {
        if (digest.Length < 3)
            throw new ArgumentException("SHA-256 摘要至少需要 3 字节", nameof(digest));
        return new ArgvHash(Convert.ToHexStringLower(digest[..3]));
    }

    /// <summary>计算字节序列的 SHA-256 摘要并截取前 6 位小写 hex 确认码。</summary>
    /// <param name="bytes">待计算摘要的字节序列。</param>
    public static ArgvHash FromBytes(ReadOnlySpan<byte> bytes) {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(bytes, digest);
        return FromSha256Digest(digest);
    }

    /// <summary>按确认码字符串序比较 ArgvHash。</summary>
    public int CompareTo(ArgvHash other) => string.CompareOrdinal(Value, other.Value);

    private ArgvHash(string? value) => _value = value;

    /// <summary>返回 6 位小写 hex 确认码字符串（空码返回空串）。</summary>
    public override string ToString() => Value;

    private static bool TryNormalize(string value, out string normalized) {
        normalized = string.Empty;
        var trimmed = value.Trim().TrimStart('#');
        if (trimmed.Length != HashChars) return false;
        foreach (var c in trimmed) {
            if (!Uri.IsHexDigit(c)) return false;
        }
        normalized = trimmed.ToLowerInvariant();
        return true;
    }
}

/// <summary>
/// ArgvHash 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空码，空串/非法格式/非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class ArgvHashJsonConverter : JsonConverter<ArgvHash> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空码。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 ArgvHash。</summary>
    public override ArgvHash Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => ArgvHash.Empty,
        JsonTokenType.String => ReadString(reader.GetString()),
        _ => throw new JsonException($"ArgvHash 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 ArgvHash 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, ArgvHash value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);

    private static ArgvHash ReadString(string? text) =>
        ArgvHash.TryParse(text, out var hash) ? hash
            : throw new JsonException($"ArgvHash 需要 {ArgvHash.HashChars} 位十六进制确认码，实际为 \"{text}\"");
}
