namespace JoinCode.Abstractions.Ids;

/// <summary>
/// 客户端标识 — 协议型强类型 ID（sealed record class），统一 Bridge 连接、MCP 远程客户端、OAuth 客户端与 NativeGui 事件流的 clientId。
/// <para>既有值为 GUID 令牌、带语义前缀的客户端标识或配置字符串；线上格式保持裸字符串，null 保持引用类型 null，空白归一化为 <see cref="Empty"/>。</para>
/// </summary>
[JsonConverter(typeof(ClientIdJsonConverter))]
public sealed record class ClientId {
    private ClientId(string value) => Value = value;

    /// <summary>空客户端标识，表示无客户端身份。</summary>
    public static ClientId Empty { get; } = new(string.Empty);

    /// <summary>获取原始字符串值。</summary>
    public string Value { get; }

    /// <summary>是否为空客户端标识。</summary>
    public bool IsEmpty => Value.Length == 0;

    /// <summary>从字符串构造 ClientId — null/空白归一化为空标识。</summary>
    /// <param name="value">原始客户端标识字符串。</param>
    public static ClientId From(string? value) => StringIdCore.NormalizeNonWhiteSpace(value) is { } accepted ? new ClientId(accepted) : Empty;

    /// <summary>解析字符串为 ClientId — null/空白视为调用方缺陷，直接抛出。</summary>
    /// <param name="value">客户端标识字符串，不得为 null/空白。</param>
    public static ClientId Parse(string value) => new(StringIdCore.RequireNonWhiteSpaceOrThrow(value, nameof(ClientId)));

    /// <summary>尝试解析字符串为 ClientId — null/空白返回 false。</summary>
    /// <param name="value">待解析字符串。</param>
    /// <param name="result">解析结果；失败时为 null。</param>
    public static bool TryParse(string? value, out ClientId? result) =>
        StringIdCore.TryCreateNonWhiteSpace(value, static accepted => new ClientId(accepted), out result);

    /// <summary>生成新的客户端标识（32 位 GUID 十六进制）。</summary>
    public static ClientId New() => new(StringIdCore.NewGuidN());

    /// <summary>返回原始字符串值。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// ClientId 的 JSON 转换器 — 线上格式保持裸字符串，非字符串 token 抛 <see cref="JsonException"/>；null 由序列化框架按引用类型保持 null。
/// </summary>
public sealed class ClientIdJsonConverter : StringIdJsonConverter<ClientId> {
    /// <summary>创建 ClientId 的 JSON 边界适配器。</summary>
    public ClientIdJsonConverter() : base(ClientId.From, static id => id.Value) { }
}
