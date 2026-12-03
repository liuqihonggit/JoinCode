namespace JoinCode.Pipelines;

/// <summary>DataDrivenPipelineComposition — NodeFactories（P1 起由 YAML 绑定 + 生成器提供）。</summary>
/// <remarks>
/// P1（ADR 0178 D2/D4）：本文件原来承载 200 条手写 <c>yield return F("consumer:node", ...)</c>。
/// 现在绑定表移到了 <c>resources/composition/nodes/*.yaml</c>，由 <c>PartCatalog.Generator</c>
/// 编成静态目录 <see cref="NodeFactoryBindings"/>；这里只做转发与方法签名保留。
/// <para>
/// 为什么保留 <see cref="BuildLocalNodeFactories"/> 的签名而不是删掉：
/// <c>--dump-nodes</c> 与门禁用它当「手写来源」的锚点（<c>factorySources.handwritten</c>），
/// P1 之后它恒为空序列 —— 这正是「手写双写已清零」的机器判据。
/// </para>
/// </remarks>
public static partial class DataDrivenPipelineComposition {
    /// <summary>
    /// 构建所有节点工厂映射 — (consumerId:nodeId) → 服务实例工厂。
    /// 来源两段：YAML 绑定（本程序集）+ 域内 <c>[NodeFactory]</c> 分布式贡献。
    /// </summary>
    /// <returns>键为 <c>consumer:nodeId</c> 的工厂序列。</returns>
    public static IEnumerable<KeyValuePair<string, Func<IServiceProvider, object>>> BuildNodeFactories() {
        foreach (var binding in NodeFactoryBindings.Create()) {
            yield return binding;
        }

        // ═══════════════════════════════════════════════════════════
        // 分布式贡献（TASK100）：域内 [NodeFactory] → 生成器静态目录 → 此处转发。
        // 目录由 Composition 持有（本程序集编译闭包看不到全部实现域，实证见 §12.8）。
        // ═══════════════════════════════════════════════════════════
        foreach (var contributed in Core.DependencyInjection.NodeFactoryContribution.Create()) {
            yield return contributed;
        }
    }

    /// <summary>
    /// 构建**本文件显式登记**的节点工厂（不含分布式贡献目录，也不含 YAML 绑定）。
    /// <para>
    /// TASK100 S8（§24.1）：运行期工厂其实是两份来源 —— 显式登记的实例型节点，
    /// 与 <c>[NodeFactory]</c> 生成目录里的声明型节点。两者边界此前没有机器可判的标记，
    /// 于是「新增实例型节点漏登记」只能等运行期静默跳过才发现。
    /// </para>
    /// <para>
    /// P1 起本方法**恒返回空序列**：200 条手写登记已迁到 <c>resources/composition/nodes/*.yaml</c>。
    /// 保留签名是为了让 dump/门禁继续用它当「手写来源」锚点（<c>factorySources.handwritten</c> = 0）。
    /// </para>
    /// </summary>
    /// <returns>空序列（保留签名，禁止再往这里加条目）。</returns>
    public static IEnumerable<KeyValuePair<string, Func<IServiceProvider, object>>> BuildLocalNodeFactories() {
        yield break;
    }
}
