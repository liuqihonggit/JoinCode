namespace Api.LLM.QueryServices.Nodes;

/// <summary>Hub（本地 Pipe 服务）协议实现节点 — 构造参数与其它协议不同，差异封装在节点内。</summary>
[NodeFactory(LlmProviderNodes.ConsumerId, "hub")]
public sealed class HubProviderNode : IProtocolQueryServiceNode {
    /// <inheritdoc />
    public NodeId NodeId => NodeId.From("hub");

    /// <inheritdoc />
    public ProtocolKind Kind => ProtocolKind.Hub;

    /// <inheritdoc />
    public IQueryService Create(ProviderConfig config, HttpClient? httpClient, ILogger? logger, IFileSystem? fileSystem, ResilientHttpExecutor? resilientExecutor) {
        ArgumentNullException.ThrowIfNull(config);

        return new HubQueryService(
            new HubTransportConfig {
                Endpoint = HttpUrl.TryParse(config.Definition?.DefaultEndpoint, out var endpoint)
                    ? endpoint
                    : HttpUrl.Parse("http://localhost:3457"),
                ModelId = config.ModelId,
                AgentId = config.AgentId
            },
            config.ApiKey,
            logger as ILogger<HubQueryService>,
            resilientExecutor);
    }
}
