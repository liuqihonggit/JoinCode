namespace Services.Lsp;

/// <summary>
/// LSP JSON-RPC 消息 DTO — 路由时一次性反序列化 id/method/params/result/error，替代 TryGetPropertyValue 链式提取
/// </summary>
public sealed class LspJsonRpcMessageDto {
    /// <summary>消息 ID（请求/响应），通知无此字段</summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    /// <summary>方法名（请求/通知），响应无此字段</summary>
    [JsonPropertyName("method")]
    public string? Method { get; set; }

    /// <summary>参数（请求/通知）</summary>
    [JsonPropertyName("params")]
    public JsonNode? Params { get; set; }

    /// <summary>结果（响应）</summary>
    [JsonPropertyName("result")]
    public JsonNode? Result { get; set; }

    /// <summary>错误（响应）</summary>
    [JsonPropertyName("error")]
    public JsonNode? Error { get; set; }
}
