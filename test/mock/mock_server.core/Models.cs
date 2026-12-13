namespace MockServer.Core;

public sealed class CapturedRequest {
    /// <summary>获取或设置 HTTP 方法。</summary>
    public required string Method { get; init; }
    /// <summary>获取或设置请求路径。</summary>
    public required string Path { get; init; }
    /// <summary>获取或设置请求体。</summary>
    public required string Body { get; init; }
    /// <summary>获取或设置请求头。</summary>
    public required Dictionary<string, string> Headers { get; init; }
    /// <summary>获取或设置请求索引。</summary>
    public int Index { get; init; }
    /// <summary>响应状态码 — 请求处理完成后设置</summary>
    public int? ResponseStatusCode { get; set; }
    /// <summary>响应体 — 请求处理完成后设置（流式响应可能截断）</summary>
    public string? ResponseBody { get; set; }
}

public sealed class MockServerStats {
    /// <summary>获取或设置总请求数。</summary>
    public int TotalRequests { get; set; }
    /// <summary>获取或设置缓存命中数。</summary>
    public int CacheHits { get; set; }
    /// <summary>获取或设置缓存未命中数。</summary>
    public int CacheMisses { get; set; }
}

public sealed class CacheStats {
    /// <summary>获取或设置缓存创建令牌数。</summary>
    public required int CacheCreationTokens { get; init; }
    /// <summary>获取或设置缓存读取令牌数。</summary>
    public required int CacheReadTokens { get; init; }
    /// <summary>获取或设置输入令牌数。</summary>
    public required int InputTokens { get; init; }
    /// <summary>获取或设置输出令牌数。</summary>
    public required int OutputTokens { get; init; }
}

/// <summary>
/// OpenAI 兼容模型清单响应 — GET /models 与 GET /v1/models 的响应体。
/// <para>客户端启动时会按供应商 <c>modelsEndpoint</c> 拉取模型列表（ModelListFetcher → providers_llm/{vendor}/models.yml），
/// 没有该端点就只能看 405，无法在无真实凭据时验证「模型清单获取」链路。</para>
/// </summary>
public sealed class MockModelsResponse {
    /// <summary>获取或设置对象类型（固定 "list"）。</summary>
    public string Object { get; init; } = "list";
    /// <summary>获取或设置模型项列表。</summary>
    public List<MockModelItem> Data { get; init; } = [];
}

/// <summary>模型清单中的单项 — 只保留客户端解析所需字段（id/object/owned_by）。</summary>
public sealed class MockModelItem {
    /// <summary>获取或设置模型 ID。</summary>
    public required string Id { get; init; }
    /// <summary>获取或设置对象类型（固定 "model"）。</summary>
    public string Object { get; init; } = "model";
    /// <summary>获取或设置归属方。</summary>
    public string OwnedBy { get; init; } = "mock";
}
