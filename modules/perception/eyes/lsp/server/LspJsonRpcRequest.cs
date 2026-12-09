namespace Services.Lsp;

/// <summary>
/// LSP JSON-RPC 请求消息结构
/// </summary>
public sealed partial class LspJsonRpcRequest {
    /// <summary>JSON-RPC 协议版本，固定为 "2.0"</summary>
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    /// <summary>请求 ID，用于匹配响应</summary>
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    /// <summary>请求方法名</summary>
    [JsonPropertyName("method")]
    public required string Method { get; init; }

    /// <summary>请求参数，可为 null</summary>
    [JsonPropertyName("params")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonNode? Params { get; init; }
}
