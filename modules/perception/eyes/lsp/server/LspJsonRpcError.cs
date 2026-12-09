namespace Services.Lsp;

/// <summary>
/// LSP JSON-RPC 错误对象
/// </summary>
public sealed partial class LspJsonRpcError {
    /// <summary>错误代码</summary>
    [JsonPropertyName("code")]
    public int Code { get; init; }

    /// <summary>错误消息</summary>
    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}
