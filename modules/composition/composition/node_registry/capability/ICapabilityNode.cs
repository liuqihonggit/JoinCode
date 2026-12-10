namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// 能力节点 — 一个节点 = 引擎的一项可选业务能力（待办/任务/定时/目标/记忆目录/Dream/代码索引）。
/// <para>
/// TASK100 S4：这些能力此前只体现为「<c>EngineServiceContext</c> 里有个属性、某个插件被 new 了一次」，
/// 既无法按环境裁剪（headless 也想关 todo/dream），也不在 <c>--dump-nodes</c> 视野内。
/// </para>
/// <para>
/// capability 契约的语义是「存在即提供」：节点被 profile 声明 → 对应服务会被解析、对应插件会被加载；
/// 没声明 → 该属性为 <see langword="null"/>、插件不加载。与服务型的 <c>provider</c> 不同，
/// 能力之间不互斥，可以任意组合。
/// </para>
/// </summary>
public interface ICapabilityNode : INode {
    /// <summary>能力摘要（用于诊断与文档，不参与装配）。</summary>
    string Summary { get; }
}
