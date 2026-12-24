namespace Api.LLM.QueryServices.Nodes;

/// <summary>Jev 协议实现节点。</summary>
[NodeFactory(LlmProviderNodes.ConsumerId, "jev")]
public sealed class JevProviderNode : IProtocolQueryServiceNode {
    /// <inheritdoc />
    public NodeId NodeId => NodeId.From("jev");

    /// <inheritdoc />
    public ProtocolKind Kind => ProtocolKind.Jev;

    /// <inheritdoc />
    public IQueryService Create(ProviderConfig config, HttpClient? httpClient, ILogger? logger, IFileSystem? fileSystem, ResilientHttpExecutor? resilientExecutor)
        => new JevQueryService(config, httpClient, logger, fileSystem, resilientExecutor);
}
