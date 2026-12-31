namespace JoinCode.Abstractions.Values;

/// <summary>
/// 工具名（开放集合）— 跨注册表/权限/钩子/路由传递的强类型工具标识。
/// <para>校验规则：非空、长度不超过 <see cref="MaxCharacters"/>、仅允许 ASCII 字符集 <c>[A-Za-z0-9_.:-]</c>；
/// 按原文保留大小写，不做小写或分隔符归一化，比较统一使用 Ordinal。
/// 不提供到 string 的隐式转换，取值必须显式 <see cref="Value"/>；禁止隐式依赖静态工具名枚举，
/// 常量子域继续使用 <c>*ToolNameEnumConstants</c>，调用点显式 <see cref="From"/>/<see cref="Parse"/>。
/// default(ToolName) 为「未设置」空工具名（<see cref="IsEmpty"/>），不是合法工具名；<see cref="IsValid"/> 标识是否落在合法格式。
/// MCP/插件动态工具名只做本类型格式校验，不要求登记到静态枚举。JSON 线上格式为裸字符串。</para>
/// </summary>
[JsonConverter(typeof(ToolNameJsonConverter))]
public readonly record struct ToolName : IComparable<ToolName> {
    /// <summary>工具名长度上限（256，覆盖 MCP 规范化前缀+双段 64 字符上限并防御异常输入）。</summary>
    public const int MaxCharacters = 256;

    /// <summary>空工具名 — 与 default(ToolName) 等值，不是合法工具名。</summary>
    public static ToolName Empty => default;

    private readonly string? _value;

    /// <summary>获取工具名字符串 — 空工具名返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空工具名（未设置）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>是否为合法工具名（非空且通过长度与字符集校验）。</summary>
    public bool IsValid => _value is not null;

    /// <summary>从字符串宽松构造 ToolName — null/空白或格式非法时返回空工具名（宽松入口，不抛异常）。</summary>
    /// <param name="value">待构造的工具名字符串。</param>
    public static ToolName From(string? value) => TryParse(value, out var result) ? result : Empty;

    /// <summary>解析工具名 — null/空白或违反长度/字符集约束时抛出 <see cref="ArgumentException"/>。</summary>
    /// <param name="value">工具名字符串。</param>
    public static ToolName Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        if (!TryParse(value, out var result))
            throw new ArgumentException($"工具名不合法（需非空、长度 ≤ {MaxCharacters}、字符集 [A-Za-z0-9_.:-]）: \"{value}\"", nameof(value));
        return result;
    }

    /// <summary>尝试解析工具名 — null/空白或格式非法返回 false 并给出空工具名。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空工具名。</param>
    public static bool TryParse(string? value, out ToolName result) {
        result = Empty;
        if (string.IsNullOrEmpty(value)) return false;
        if (value.Length > MaxCharacters) return false;
        foreach (var c in value) {
            if (!IsAllowedChar(c)) return false;
        }
        result = new ToolName(value);
        return true;
    }

    private ToolName(string? value) => _value = value;

    /// <summary>按工具名 Ordinal 比较。</summary>
    public int CompareTo(ToolName other) => string.CompareOrdinal(Value, other.Value);

    /// <summary>返回工具名字符串（空工具名返回空串）。</summary>
    public override string ToString() => Value;

    private static bool IsAllowedChar(char c) =>
        char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or ':' or '-';
}

/// <summary>
/// ToolName 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空工具名，格式非法或非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class ToolNameJsonConverter : StringValueJsonConverter<ToolName> {
    /// <inheritdoc/>
    protected override ToolName Parse(string? text) =>
        ToolName.TryParse(text, out var toolName) ? toolName
            : throw new JsonException($"ToolName 需要非空且符合 [A-Za-z0-9_.:-] 的工具名，实际为 \"{text}\"");

    /// <inheritdoc/>
    protected override string Format(ToolName value) => value.Value;
}
