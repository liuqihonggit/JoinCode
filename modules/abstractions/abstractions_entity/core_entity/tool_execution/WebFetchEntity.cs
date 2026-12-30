namespace JoinCode.Abstractions.Entity;

/// <summary>
/// Web 请求实体 — 派生自 ToolExecutionEntity，追踪 HTTP 请求生命周期
/// 额外字段: Url, HttpStatusCode, ContentLength
/// </summary>
public sealed class WebFetchEntity : ToolExecutionEntity {
    /// <summary>获取或设置请求 URL — 非法/缺失输入归一化为空地址（<see cref="HttpUrl.IsEmpty"/>），不在构造期抛异常。</summary>
    public HttpUrl Url { get; init; }
    /// <summary>获取或设置 HTTP 状态码。</summary>
    public int? HttpStatusCode { get; set; }
    /// <summary>获取或设置内容长度。</summary>
    public long? ContentLength { get; set; }

    /// <summary>构造 Web 请求实体。</summary>
    /// <param name="url">工具参数中的原始 URL 字符串；非 http/https 绝对地址或为空时归一化为空地址，不抛异常。</param>
    /// <param name="toolUseId">工具使用 ID，可为空。</param>
    /// <param name="spanId">遥测跨度 ID，可为空。</param>
    /// <param name="displayName">展示名，可为空。</param>
    /// <param name="sessionId">关联会话 ObjectId，可为空。</param>
    public WebFetchEntity(
        string? url = null,
        ToolUseId? toolUseId = null,
        SpanId? spanId = null,
        string? displayName = null,
        ObjectId sessionId = default)
        : base(WebToolName.WebFetch.ToValue(), toolUseId, spanId, displayName ?? url, sessionId) {
        Url = HttpUrl.TryParse(url, out var parsed) ? parsed : HttpUrl.Empty;
    }

    /// <summary>
    /// 跨会话深拷贝 — 保留 Url/HttpStatusCode/ContentLength 等 Web 请求特有字段
    /// </summary>
    public override Entity Clone(CloneContext context) {
        var cloned = new WebFetchEntity(
            url: Url.IsEmpty ? null : Url.ToString(),
            toolUseId: ToolUseId,
            spanId: SpanId,
            displayName: DisplayName,
            sessionId: context.TargetSessionId) {
            HttpStatusCode = HttpStatusCode,
            ContentLength = ContentLength,
        };
        ApplyCloneState(cloned, context);
        return cloned;
    }
}