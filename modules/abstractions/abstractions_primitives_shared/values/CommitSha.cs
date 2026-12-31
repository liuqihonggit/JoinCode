namespace JoinCode.Abstractions.Values;

/// <summary>
/// Git 提交 SHA — 跨接口传递的强类型提交摘要；允许 7–64 位十六进制字符，统一归一化为小写，只做纯格式校验，不执行任何 Git 或 IO。
/// <para>短 SHA（长度 7–39）与完整 SHA（40 位 SHA-1 或 64 位 SHA-256）通过 <see cref="IsShort"/> 显式区分；不提供到 <see cref="GitBranchName"/> 或 string 的隐式转换，取值必须显式 <see cref="Value"/>。
/// default(CommitSha) 为「未设置」空摘要（<see cref="IsEmpty"/>），不是合法 SHA；<see cref="IsValid"/> 标识是否落在合法值域。
/// JSON 线上格式为裸字符串（归一化后的小写 hex）。</para>
/// </summary>
[JsonConverter(typeof(CommitShaJsonConverter))]
public readonly record struct CommitSha : IComparable<CommitSha> {
    /// <summary>SHA 最短长度（7，Git 默认短 SHA 位数）。</summary>
    public const int MinLength = 7;

    /// <summary>SHA 最长长度（64，SHA-256 hex 位数）。</summary>
    public const int MaxLength = 64;

    /// <summary>空摘要 — 与 default(CommitSha) 等值，不是合法 SHA。</summary>
    public static CommitSha Empty => default;

    private readonly string? _value;

    /// <summary>获取小写 hex 摘要字符串 — 空摘要返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空摘要（未设置）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>是否为合法 SHA（非空且长度 7–64 全 hex）。</summary>
    public bool IsValid => _value is not null;

    /// <summary>是否为短 SHA（长度 7–39；完整 SHA 为 40 位 SHA-1 或 64 位 SHA-256）。</summary>
    public bool IsShort => _value is { Length: < 40 };

    /// <summary>摘要长度（空摘要返回 0）。</summary>
    public int Length => _value?.Length ?? 0;

    /// <summary>从字符串构造 CommitSha — null/空白或格式非法时返回空摘要（宽松入口，不抛异常）。</summary>
    /// <param name="value">待构造的 SHA 字符串。</param>
    public static CommitSha From(string? value) => TryParse(value, out var result) ? result : Empty;

    /// <summary>解析提交 SHA — null/空白、长度越界或含非 hex 字符时抛出 <see cref="ArgumentException"/>。</summary>
    /// <param name="value">SHA 字符串。</param>
    public static CommitSha Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (!TryParse(value, out var result))
            throw new ArgumentException($"CommitSha 需要 {MinLength}-{MaxLength} 位十六进制字符串，实际为 \"{value}\"", nameof(value));
        return result;
    }

    /// <summary>尝试解析提交 SHA — null/空白、长度越界或非 hex 返回 false 并给出空摘要。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空摘要。</param>
    public static bool TryParse(string? value, out CommitSha result) {
        result = Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var length = value.Length;
        if (length is < MinLength or > MaxLength) return false;
        foreach (var c in value) {
            if (!Uri.IsHexDigit(c)) return false;
        }
        result = new CommitSha(value.ToLowerInvariant());
        return true;
    }

    private CommitSha(string? value) => _value = value;

    /// <summary>按摘要 Ordinal 比较。</summary>
    public int CompareTo(CommitSha other) => string.CompareOrdinal(Value, other.Value);

    /// <summary>返回小写 hex 摘要字符串（空摘要返回空串）。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// CommitSha 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空摘要，格式非法或非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class CommitShaJsonConverter : JsonConverter<CommitSha> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空摘要。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 CommitSha。</summary>
    public override CommitSha Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => CommitSha.Empty,
        JsonTokenType.String => ReadString(reader.GetString()),
        _ => throw new JsonException($"CommitSha 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 CommitSha 写为 JSON 字符串（小写 hex）。</summary>
    public override void Write(Utf8JsonWriter writer, CommitSha value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);

    private static CommitSha ReadString(string? text) =>
        CommitSha.TryParse(text, out var sha) ? sha
            : throw new JsonException($"CommitSha 需要 {CommitSha.MinLength}-{CommitSha.MaxLength} 位十六进制字符串，实际为 \"{text}\"");
}
