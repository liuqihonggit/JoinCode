namespace JoinCode.Abstractions.Parts;

/// <summary>
/// 参数化节点工厂 — 用于「同一个泛型实现按消费点给不同参数」的节点
/// （限流阈值、超时秒数、崩溃快照上下文类型等）。
/// <para>
/// ADR 0178 D4：无参节点由生成器直接生成 <c>sp.GetRequiredService&lt;T&gt;()</c>；
/// 带参数的节点把参数搬进一个实现本接口的小工厂类，标注
/// <c>[NodeFactory(consumer, node, Factory = typeof(XxxNodeFactory))]</c>，
/// 生成器生成 <c>sp =&gt; new XxxNodeFactory().Create(sp)</c>。
/// 因此工厂类必须可无参构造，且不得依赖 DI 之外的输入。
/// </para>
/// <para>P0 冻结签名：P1 按此实现各域工厂；生成器诊断 <c>JCC4023</c> 校验实现与构造。</para>
/// </summary>
public interface INodeFactory {
    /// <summary>创建节点实例。</summary>
    /// <param name="services">装配期服务提供者（工厂内部自行解析依赖）。</param>
    /// <returns>节点实例（消费点契约要求的类型）。</returns>
    object Create(IServiceProvider services);
}
