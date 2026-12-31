namespace JoinCode.Abstractions.Values;

/// <summary>
/// Git 分支名 — 跨接口传递的强类型 Git 分支引用（短分支名，不含 refs/heads/ 前缀）；按 git check-ref-format 校验，只做纯格式校验，不执行任何 Git 或文件系统 IO。
/// <para>边界规则（对齐 git check-ref-format 的保守子集）：禁止空白与控制字符；禁止 ~ ^ : ? * [ \；
/// 禁止子串 ".."、"//"、"@{"；不能以 "/" 或 "." 开头；不能以 "/" 或 "." 结尾；不能是 "@"；不能以 ".lock" 结尾；长度不超过 <see cref="MaxLength"/>。
/// 分支名按原文保留（Git ref 大小写敏感，不做大小写或分隔符归一化）。不提供到 string 或 <see cref="CommitSha"/> 的隐式转换，取值必须显式 <see cref="Value"/>。
/// default(GitBranchName) 为「未设置」空分支（<see cref="IsEmpty"/>），不是合法分支名；<see cref="IsValid"/> 标识是否落在合法格式。
/// JSON 线上格式为裸字符串（原始分支名）。</para>
/// </summary>
[JsonConverter(typeof(GitBranchNameJsonConverter))]
public readonly record struct GitBranchName : IComparable<GitBranchName> {
    /// <summary>分支名长度上限（255，防御性上限，非 Git 协议硬限制）。</summary>
    public const int MaxLength = 255;

    /// <summary>空分支 — 与 default(GitBranchName) 等值，不是合法分支名。</summary>
    public static GitBranchName Empty => default;

    private readonly string? _value;

    /// <summary>获取分支名字符串 — 空分支返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空分支（未设置）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>是否为合法分支名（非空且通过 ref 格式校验）。</summary>
    public bool IsValid => _value is not null;

    /// <summary>从字符串构造 GitBranchName — null/空白或格式非法时返回空分支（宽松入口，不抛异常）。</summary>
    /// <param name="value">待构造的分支名。</param>
    public static GitBranchName From(string? value) => TryParse(value, out var result) ? result : Empty;

    /// <summary>解析 Git 分支名 — null/空白或违反 ref 格式时抛出 <see cref="ArgumentException"/>。</summary>
    /// <param name="value">分支名字符串。</param>
    public static GitBranchName Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (!TryParse(value, out var result))
            throw new ArgumentException($"Git 分支名违反 ref 格式: \"{value}\"", nameof(value));
        return result;
    }

    /// <summary>尝试解析 Git 分支名 — null/空白或格式非法返回 false 并给出空分支。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空分支。</param>
    public static bool TryParse(string? value, out GitBranchName result) {
        result = Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (!IsValidRef(value)) return false;
        result = new GitBranchName(value);
        return true;
    }

    private GitBranchName(string? value) => _value = value;

    /// <summary>按分支名 Ordinal 比较。</summary>
    public int CompareTo(GitBranchName other) => string.CompareOrdinal(Value, other.Value);

    /// <summary>返回分支名字符串（空分支返回空串）。</summary>
    public override string ToString() => Value;

    private static bool IsValidRef(string name) {
        if (name.Length == 0 || name.Length > MaxLength) return false;
        if (name[0] is '/' or '.') return false;
        if (name[^1] is '/' or '.') return false;
        if (name == "@") return false;
        if (name.EndsWith(".lock", StringComparison.Ordinal)) return false;
        if (name.Contains("..", StringComparison.Ordinal)
            || name.Contains("//", StringComparison.Ordinal)
            || name.Contains("@{", StringComparison.Ordinal)) return false;
        foreach (var c in name) {
            if (char.IsWhiteSpace(c) || char.IsControl(c)) return false;
            if (c is '~' or '^' or ':' or '?' or '*' or '[' or '\\') return false;
        }
        return true;
    }
}

/// <summary>
/// GitBranchName 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空分支，格式非法或非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class GitBranchNameJsonConverter : JsonConverter<GitBranchName> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空分支。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 GitBranchName。</summary>
    public override GitBranchName Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => GitBranchName.Empty,
        JsonTokenType.String => ReadString(reader.GetString()),
        _ => throw new JsonException($"GitBranchName 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 GitBranchName 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, GitBranchName value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);

    private static GitBranchName ReadString(string? text) =>
        GitBranchName.TryParse(text, out var branch) ? branch
            : throw new JsonException($"GitBranchName 需要合法 Git ref 分支名，实际为 \"{text}\"");
}
