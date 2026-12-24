namespace Api.LLM.QueryServices.Nodes;

/// <summary>Agnes 协议实现节点。</summary>
[NodeFactory(LlmProviderNodes.ConsumerId, "agnes")]
public sealed class AgnesProviderNode : IProtocolQueryServiceNode {
    /// <inheritdoc />
    public NodeId NodeId => NodeId.From("agnes");

    /// <inheritdoc />
    public ProtocolKind Kind => ProtocolKind.Agnes;

    /// <inheritdoc />
    public IQueryService Create(ProviderConfig config, HttpClient? httpClient, ILogger? logger, IFileSystem? fileSystem, ResilientHttpExecutor? resilientExecutor)
        => new AgnesQueryService(config, httpClient, logger, fileSystem, resilientExecutor);
}
