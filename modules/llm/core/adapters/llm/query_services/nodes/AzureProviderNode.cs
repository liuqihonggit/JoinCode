namespace Api.LLM.QueryServices.Nodes;

/// <summary>Azure OpenAI 协议实现节点。</summary>
[NodeFactory(LlmProviderNodes.ConsumerId, "azure")]
public sealed class AzureProviderNode : IProtocolQueryServiceNode {
    /// <inheritdoc />
    public string NodeId => "azure";

    /// <inheritdoc />
    public ProtocolKind Kind => ProtocolKind.Azure;

    /// <inheritdoc />
    public IQueryService Create(ProviderConfig config, HttpClient? httpClient, ILogger? logger, IFileSystem? fileSystem, ResilientHttpExecutor? resilientExecutor)
        => new AzureQueryService(config, httpClient, logger, fileSystem, resilientExecutor);
}
