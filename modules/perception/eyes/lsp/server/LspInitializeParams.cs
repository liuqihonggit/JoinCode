namespace Services.Lsp;

/// <summary>
/// LSP initialize 请求参数
/// </summary>
public sealed partial class LspInitializeParams {
    /// <summary>客户端进程 ID</summary>
    [JsonPropertyName("processId")]
    public required int ProcessId { get; init; }

    /// <summary>工作区根 URI</summary>
    [JsonPropertyName("rootUri")]
    public required string RootUri { get; init; }

    /// <summary>客户端能力声明</summary>
    [JsonPropertyName("capabilities")]
    public required JsonNode Capabilities { get; init; }
}
