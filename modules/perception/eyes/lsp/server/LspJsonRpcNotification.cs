namespace Services.Lsp;

/// <summary>
/// LSP JSON-RPC 通知消息结构（无 ID，无响应）
/// </summary>
public sealed partial class LspJsonRpcNotification {
    /// <summary>JSON-RPC 协议版本，固定为 "2.0"</summary>
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    /// <summary>通知方法名</summary>
    [JsonPropertyName("method")]
    public required string Method { get; init; }

    /// <summary>通知参数，可为 null</summary>
    [JsonPropertyName("params")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonNode? Params { get; init; }
}
