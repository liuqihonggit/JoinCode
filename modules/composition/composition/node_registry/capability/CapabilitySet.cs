namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// 运行期能力视图 — 消费方（引擎上下文、插件装配）只拿这一个入口判断启停。
/// <para>
/// 每次判断都读 <see cref="IProfileManager.Current"/>：profile 支持运行期切换（DSG049），
/// 在这里快照会把切换变成「下次启动才生效」。没有 <see cref="IProfileManager"/> 的轻量宿主
/// （如若干诊断命令）走 <see cref="AllEnabled"/>，保持历史行为不变。
/// </para>
/// </summary>
public sealed class CapabilitySet {
    private readonly IProfileManager? _profiles;

    /// <summary>
    /// 构造能力视图。
    /// </summary>
    /// <param name="profiles">Profile 管理器；为 <see langword="null"/> 时视为全开。</param>
    public CapabilitySet(IProfileManager? profiles = null) => _profiles = profiles;

    /// <summary>全开视图 — 没有任何 profile 信息时的历史行为。</summary>
    public static CapabilitySet AllEnabled { get; } = new();

    /// <summary>
    /// 判断某能力是否启用。
    /// </summary>
    /// <param name="capabilityId">能力节点 ID（用 <see cref="CapabilityNodes"/> 的常量）。</param>
    /// <returns>启用返回 <see langword="true"/>。</returns>
    public bool IsEnabled(string capabilityId) => CapabilityNodes.IsEnabled(_profiles?.Current, capabilityId);

    /// <summary>
    /// 生成一行诊断文本（<c>[CAPS] todo=on dream=off</c>）——「配置到底生效了没」不该靠猜。
    /// </summary>
    /// <returns>诊断文本。</returns>
    public string Describe() => string.Join(' ', CapabilityNodes.AllNodeIds.Select(id => $"{id}={(IsEnabled(id) ? "on" : "off")}"));
}
