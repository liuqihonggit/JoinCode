namespace JoinCode.Abstractions.Values;

/// <summary>
/// HTTP(S) 绝对地址 — 跨接口传递的强类型 URL；构造时校验「绝对地址 + http/https + 非空主机」，不执行网络或 DNS 解析。
/// <para>default(HttpUrl) 为「未设置」空地址（<see cref="IsEmpty"/>），不是合法 URL；私网段/重定向同源等安全判定仍由 SSRF 规则层负责。
/// 需要 ws/wss 的场景改用 <see cref="EndpointUrl"/>；JSON 线上格式为裸字符串（保留输入原文，仅去首尾空白）。</para>
/// </summary>
[JsonConverter(typeof(HttpUrlJsonConverter))]
public readonly record struct HttpUrl : IComparable<HttpUrl> {
    /// <summary>空地址 — 与 default(HttpUrl) 等值，不是合法 URL。</summary>
    public static HttpUrl Empty => default;

    private readonly Uri? _value;

    /// <summary>解析后的绝对 URI — 空地址访问时抛出 <see cref="InvalidOperationException"/>。</summary>
    public Uri Value => _value ?? throw new InvalidOperationException("空 HttpUrl 没有 Uri 值，请先用 IsEmpty 判断");

    /// <summary>是否为空地址（未设置）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>URL 协议名（小写，仅可能是 http 或 https）— 空地址返回空串。</summary>
    public string Scheme => _value?.Scheme ?? string.Empty;

    /// <summary>解析 HTTP(S) 绝对地址 — null/空白、相对地址、非 http/https 或主机为空时抛出。</summary>
    /// <param name="value">绝对 URL 字符串。</param>
    public static HttpUrl Parse(string value) {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!UrlValueRules.TryCreate(value, UrlValueRules.HttpSchemes, out var uri))
            throw new ArgumentException($"HttpUrl 需要 http/https 绝对地址，实际为 \"{value}\"", nameof(value));
        return new HttpUrl(uri);
    }

    /// <summary>尝试解析 HTTP(S) 绝对地址 — 失败时返回 false 并给出空地址。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空地址。</param>
    public static bool TryParse(string? value, out HttpUrl result) {
        if (UrlValueRules.TryCreate(value, UrlValueRules.HttpSchemes, out var uri)) {
            result = new HttpUrl(uri);
            return true;
        }
        result = Empty;
        return false;
    }

    /// <summary>从已有 <see cref="Uri"/> 构造 HttpUrl — null、相对地址、非 http/https 或主机为空时抛出。</summary>
    /// <param name="parsed">绝对 http/https URI。</param>
    public static HttpUrl From(Uri parsed) {
        ArgumentNullException.ThrowIfNull(parsed);
        if (!UrlValueRules.IsAllowed(parsed, UrlValueRules.HttpSchemes))
            throw new ArgumentException($"HttpUrl 需要 http/https 绝对地址，实际为 \"{parsed.OriginalString}\"", nameof(parsed));
        return new HttpUrl(parsed);
    }

    /// <summary>按 URL 原文（<see cref="Uri.OriginalString"/>）序比较 HttpUrl。</summary>
    public int CompareTo(HttpUrl other) => string.CompareOrdinal(ToString(), other.ToString());

    private HttpUrl(Uri value) => _value = value;

    /// <summary>返回 URL 原文（空地址返回空串）。</summary>
    public override string ToString() => _value?.OriginalString ?? string.Empty;
}

/// <summary>
/// HttpUrl 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空地址，非法格式或非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class HttpUrlJsonConverter : JsonConverter<HttpUrl> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空地址。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 HttpUrl。</summary>
    public override HttpUrl Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => HttpUrl.Empty,
        JsonTokenType.String => ReadString(reader.GetString()),
        _ => throw new JsonException($"HttpUrl 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 HttpUrl 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, HttpUrl value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());

    private static HttpUrl ReadString(string? text) =>
        HttpUrl.TryParse(text, out var url) ? url
            : throw new JsonException($"HttpUrl 需要 http/https 绝对地址，实际为 \"{text}\"");
}

/// <summary>
/// URL 值对象的共用校验规则 — 只做纯语法校验（绝对地址、协议白名单、主机非空），不访问网络。
/// </summary>
internal static class UrlValueRules {
    /// <summary>HttpUrl 允许的协议集合。</summary>
    internal static readonly string[] HttpSchemes = ["http", "https"];

    /// <summary>EndpointUrl 允许的协议集合（含 WebSocket）。</summary>
    internal static readonly string[] EndpointSchemes = ["http", "https", "ws", "wss"];

    /// <summary>按协议白名单校验字符串形式的绝对地址。</summary>
    /// <param name="value">待校验字符串。</param>
    /// <param name="allowedSchemes">允许的协议白名单。</param>
    /// <param name="canonical">成功时为绝对 URI；失败时为 null。</param>
    internal static bool TryCreate(string? value, string[] allowedSchemes, [NotNullWhen(true)] out Uri? canonical) {
        canonical = null;
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var candidate)) return false;
        if (!IsAllowed(candidate, allowedSchemes)) return false;
        canonical = candidate;
        return true;
    }

    /// <summary>按协议白名单校验已有 Uri（必须绝对地址且主机非空）。</summary>
    internal static bool IsAllowed(Uri candidate, string[] allowedSchemes) {
        if (!candidate.IsAbsoluteUri) return false;
        if (string.IsNullOrEmpty(candidate.Host)) return false;
        foreach (var scheme in allowedSchemes) {
            if (string.Equals(candidate.Scheme, scheme, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
