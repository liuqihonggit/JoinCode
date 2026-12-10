namespace Api.LLM.QueryServices.Nodes;

/// <summary>OpenAI Responses API 协议实现节点。</summary>
[NodeFactory(LlmProviderNodes.ConsumerId, "openai-responses")]
public sealed class ResponsesProviderNode : IProtocolQueryServiceNode {
    /// <inheritdoc />
    public string NodeId => "openai-responses";

    /// <inheritdoc />
    public ProtocolKind Kind => ProtocolKind.OpenAiResponses;

    /// <inheritdoc />
    public IQueryService Create(ProviderConfig config, HttpClient? httpClient, ILogger? logger, IFileSystem? fileSystem, ResilientHttpExecutor? resilientExecutor)
        => new ResponsesQueryService(config, httpClient, logger, fileSystem, resilientExecutor);
}
