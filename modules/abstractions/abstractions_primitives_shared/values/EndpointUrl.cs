namespace JoinCode.Abstractions.Values;

/// <summary>
/// 端点地址 — 跨接口传递的强类型连接端点；构造时校验「绝对地址 + http/https/ws/wss + 非空主机」，不执行网络或 DNS 解析。
/// <para>与 <see cref="HttpUrl"/> 分开：EndpointUrl 额外接受 ws/wss（MCP/Bridge 实时通道），HttpUrl 只接受 http/https。
/// default(EndpointUrl) 为「未设置」空地址（<see cref="IsEmpty"/>）；JSON 线上格式为裸字符串（保留输入原文，仅去首尾空白）。</para>
/// </summary>
[JsonConverter(typeof(EndpointUrlJsonConverter))]
public readonly record struct EndpointUrl : IComparable<EndpointUrl> {
    /// <summary>空地址 — 与 default(EndpointUrl) 等值，不是合法端点。</summary>
    public static EndpointUrl Empty => default;

    private readonly Uri? _value;

    /// <summary>解析后的绝对 URI — 空地址访问时抛出 <see cref="InvalidOperationException"/>。</summary>
    public Uri Value => _value ?? throw new InvalidOperationException("空 EndpointUrl 没有 Uri 值，请先用 IsEmpty 判断");

    /// <summary>是否为空地址（未设置）。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>协议名（小写，http/https/ws/wss 之一）— 空地址返回空串。</summary>
    public string Scheme => _value?.Scheme ?? string.Empty;

    /// <summary>解析端点绝对地址 — null/空白、相对地址、协议不在 http/https/ws/wss 或主机为空时抛出。</summary>
    /// <param name="value">绝对端点 URL 字符串。</param>
    public static EndpointUrl Parse(string value) {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!UrlValueRules.TryCreate(value, UrlValueRules.EndpointSchemes, out var uri))
            throw new ArgumentException($"EndpointUrl 需要 http/https/ws/wss 绝对地址，实际为 \"{value}\"", nameof(value));
        return new EndpointUrl(uri);
    }

    /// <summary>尝试解析端点绝对地址 — 失败时返回 false 并给出空地址。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为空地址。</param>
    public static bool TryParse(string? value, out EndpointUrl result) {
        if (UrlValueRules.TryCreate(value, UrlValueRules.EndpointSchemes, out var uri)) {
            result = new EndpointUrl(uri);
            return true;
        }
        result = Empty;
        return false;
    }

    /// <summary>从已有 <see cref="Uri"/> 构造 EndpointUrl — null、相对地址、协议不在白名单或主机为空时抛出。</summary>
    /// <param name="parsed">绝对端点 URI。</param>
    public static EndpointUrl From(Uri parsed) {
        ArgumentNullException.ThrowIfNull(parsed);
        if (!UrlValueRules.IsAllowed(parsed, UrlValueRules.EndpointSchemes))
            throw new ArgumentException($"EndpointUrl 需要 http/https/ws/wss 绝对地址，实际为 \"{parsed.OriginalString}\"", nameof(parsed));
        return new EndpointUrl(parsed);
    }

    /// <summary>按 URL 原文（<see cref="Uri.OriginalString"/>）序比较 EndpointUrl。</summary>
    public int CompareTo(EndpointUrl other) => string.CompareOrdinal(ToString(), other.ToString());

    private EndpointUrl(Uri value) => _value = value;

    /// <summary>返回 URL 原文（空地址返回空串）。</summary>
    public override string ToString() => _value?.OriginalString ?? string.Empty;
}

/// <summary>
/// EndpointUrl 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空地址，非法格式或非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class EndpointUrlJsonConverter : JsonConverter<EndpointUrl> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空地址。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 EndpointUrl。</summary>
    public override EndpointUrl Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => EndpointUrl.Empty,
        JsonTokenType.String => ReadString(reader.GetString()),
        _ => throw new JsonException($"EndpointUrl 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 EndpointUrl 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, EndpointUrl value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());

    private static EndpointUrl ReadString(string? text) =>
        EndpointUrl.TryParse(text, out var url) ? url
            : throw new JsonException($"EndpointUrl 需要 http/https/ws/wss 绝对地址，实际为 \"{text}\"");
}
