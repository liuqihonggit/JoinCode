namespace JoinCode.Abstractions.Values;

/// <summary>
/// 凭据字符串 — 跨接口传递的强类型敏感值（API Key、OAuth Token、私钥、口令等）；只做防误泄漏，不做加密。
/// <para>取值唯一入口是 <see cref="Reveal"/>；<see cref="ToString"/> 与 <see cref="DebuggerDisplayAttribute"/> 统一脱敏为 "***"，
/// 禁止把该值直接写入日志、异常消息或用户可见文本。JSON 线上格式保持裸字符串（配置回写/读取需要明文），
/// 由 <see cref="SecretStringJsonConverter"/> 在序列化边界显式明文转换。</para>
/// <para>不提供到 string 的隐式转换；default(SecretString) 与 <see cref="Empty"/> 等值为空凭据（<see cref="IsEmpty"/>）。
/// 原串不做裁剪或归一化，避免改变口令/密钥的字面语义。</para>
/// </summary>
[JsonConverter(typeof(SecretStringJsonConverter))]
[DebuggerDisplay("{DebugDisplay,nq}")]
public readonly record struct SecretString {
    /// <summary>脱敏显示替换文本。</summary>
    public const string Masked = "***";

    /// <summary>空凭据 — 与 default(SecretString) 等值。</summary>
    public static SecretString Empty => default;

    private readonly string? _value;

    /// <summary>是否为空凭据（未设置或空串）。</summary>
    public bool IsEmpty => string.IsNullOrEmpty(_value);

    private string DebugDisplay => Masked;

    /// <summary>唯一取值入口 — 返回保存的原始凭据明文（空凭据返回空串）；仅在真正使用凭据的边界（HTTP 头、加密输入、请求参数）显式调用。</summary>
    public string Reveal() => _value ?? string.Empty;

    /// <summary>从字符串构造 SecretString — null/空串归一化为 <see cref="Empty"/>，其余原样保留（不裁剪空白，避免改变口令语义）。</summary>
    /// <param name="value">原始凭据字符串。</param>
    public static SecretString From(string? value) => string.IsNullOrEmpty(value) ? Empty : new SecretString(value);

    /// <summary>解析凭据字符串 — null 抛 <see cref="ArgumentNullException"/>，空串归一化为 <see cref="Empty"/>，其余原样保留。</summary>
    /// <param name="value">待解析的凭据字符串。</param>
    public static SecretString Parse(string value) {
        ArgumentNullException.ThrowIfNull(value);
        return From(value);
    }

    /// <summary>尝试解析凭据字符串 — null 返回 false 并给出空凭据；空串与非空串均成功（SecretString 接受任意内容，不做格式校验）。</summary>
    /// <param name="value">待解析的凭据字符串。</param>
    /// <param name="result">解析结果；null 时为空凭据。</param>
    public static bool TryParse(string? value, out SecretString result) {
        if (value is null) {
            result = Empty;
            return false;
        }
        result = From(value);
        return true;
    }

    private SecretString(string? value) => _value = value;

    /// <summary>返回脱敏文本（"***"） — 禁止用于取值，取值请调用 <see cref="Reveal"/>。</summary>
    public override string ToString() => Masked;
}

/// <summary>
/// SecretString 的 JSON 转换器 — 线上格式保持裸字符串（配置读写需要明文），null 反序列化为空凭据，非字符串 token 抛 <see cref="JsonException"/>。
/// 序列化输出为明文仅用于配置落盘；禁止把该 JSON 写入日志。
/// </summary>
public sealed class SecretStringJsonConverter : StringValueJsonConverter<SecretString> {
    /// <inheritdoc/>
    protected override SecretString Parse(string? text) => SecretString.From(text);

    /// <inheritdoc/>
    protected override string Format(SecretString value) => value.Reveal();
}
