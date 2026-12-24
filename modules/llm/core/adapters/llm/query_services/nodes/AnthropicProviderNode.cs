namespace Api.LLM.QueryServices.Nodes;

/// <summary>Anthropic v1/messages 协议实现节点。</summary>
[NodeFactory(LlmProviderNodes.ConsumerId, "anthropic")]
public sealed class AnthropicProviderNode : IProtocolQueryServiceNode {
    /// <inheritdoc />
    public NodeId NodeId => NodeId.From("anthropic");

    /// <inheritdoc />
    public ProtocolKind Kind => ProtocolKind.Anthropic;

    /// <inheritdoc />
    public IQueryService Create(ProviderConfig config, HttpClient? httpClient, ILogger? logger, IFileSystem? fileSystem, ResilientHttpExecutor? resilientExecutor)
        => new AnthropicQueryService(config, httpClient, logger, fileSystem, resilientExecutor);
}
