namespace Api.LLM.QueryServices.Nodes;

/// <summary>
/// 协议实现节点的唯一清单 — 注册表、profile 校验、节点工厂都从它派生。
/// </summary>
public static class LlmProviderNodes {
    /// <summary>协议实现节点在 profile 中的消费点 ID（contract: provider）。</summary>
    public const string ConsumerId = "llm-providers";

    /// <summary>全部协议实现节点（顺序仅用于稳定输出，注册表按协议查找，与顺序无关）。</summary>
    public static IReadOnlyList<IProtocolQueryServiceNode> All { get; } = [
        new OpenAiCompatibleProviderNode(),
        new AnthropicProviderNode(),
        new AzureProviderNode(),
        new AgnesProviderNode(),
        new ResponsesProviderNode(),
        new JevProviderNode(),
        new HubProviderNode()
    ];

    /// <summary>全部节点 ID。</summary>
    public static IReadOnlyList<string> AllNodeIds { get; } =
        [.. All.Select(static node => node.NodeId)];

    /// <summary>按节点 ID 取协议类型；未知 ID 返回 null。</summary>
    /// <param name="nodeId">节点 ID（kebab-case）。</param>
    /// <returns>协议类型；未知时返回 null。</returns>
    public static ProtocolKind? KindOf(string nodeId) {
        foreach (var node in All) {
            if (string.Equals(node.NodeId, nodeId, StringComparison.OrdinalIgnoreCase))
                return node.Kind;
        }
        return null;
    }
}
