namespace Api.LLM.QueryServices.Nodes;

/// <summary>
/// 协议实现节点的唯一清单 — 注册表、profile 校验、节点工厂都从它派生。
/// </summary>
public static class LlmProviderNodes {
    /// <summary>协议实现节点在 profile 中的消费点 ID（contract: provider）。</summary>
    public const string ConsumerId = "llm-providers";

    /// <summary>
    /// 全部协议实现节点（清单由各节点上的 <c>[NodeFactory]</c> 经源码生成器汇总，
    /// 新增供应商只需标注节点类，不再维护第二份 <c>new</c> 清单；顺序为稳定的节点键序）。
    /// </summary>
    public static IReadOnlyList<IProtocolQueryServiceNode> All { get; } =
        [.. Core.DependencyInjection.NodeFactoryCatalog_JoinCodeLlm.CreateInstances(ConsumerId).Cast<IProtocolQueryServiceNode>()];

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
