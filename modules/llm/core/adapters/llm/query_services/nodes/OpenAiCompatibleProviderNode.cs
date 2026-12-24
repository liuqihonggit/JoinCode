namespace Api.LLM.QueryServices.Nodes;

/// <summary>
/// OpenAI 兼容协议（默认实现）节点 — <see cref="ProtocolKind.OpenAiCompatible"/>。
/// <para>
/// 这是使用面最广的协议（openai / deepseek / sensenova / agnes 等 vendor 都映射到它），
/// 因此必须是显式节点：漏掉它会让「任何 openai 兼容供应商」在 profile 校验阶段被整体拒绝。
/// </para>
/// </summary>
[NodeFactory(LlmProviderNodes.ConsumerId, "openai-compatible")]
public sealed class OpenAiCompatibleProviderNode : IProtocolQueryServiceNode {
    /// <inheritdoc />
    public NodeId NodeId => NodeId.From("openai-compatible");

    /// <inheritdoc />
    public ProtocolKind Kind => ProtocolKind.OpenAiCompatible;

    /// <inheritdoc />
    public IQueryService Create(ProviderConfig config, HttpClient? httpClient, ILogger? logger, IFileSystem? fileSystem, ResilientHttpExecutor? resilientExecutor)
        => new OpenAIQueryService(config, httpClient, logger, fileSystem, resilientExecutor);
}
