namespace Core.DependencyInjection;

/// <summary>
/// 协议启用判定的装配层实现（TASK151 §8.2）— 从 profile 的 <c>llm-providers</c> 声明构造，
/// 判据与请求期的 <c>LlmProviderDeclaration</c> **同一个类**，不另写一套。
/// <para>为什么允许每次读 profile：profile 可以在运行期切换（<c>/profile</c>），
/// 缓存一份就会在切换后继续用旧声明放行——那正是请求期要拦的东西。</para>
/// <para>为什么拒绝文案取自 <c>AssertEnabled</c> 抛出的异常：那是这段规则的**唯一**措辞来源，
/// 另写一份文案迟早与请求期分叉（一个说「去 base.yaml 补节点」，一个说「检查配置」）。</para>
/// </summary>
[Register(typeof(IProtocolEnablement), ServiceLifetime.Singleton)]
public sealed class ProfileProtocolEnablement : ServiceEntity, IProtocolEnablement {
    private readonly IProfileManager? _profiles;

    /// <summary>
    /// 初始化协议启用判定。
    /// </summary>
    /// <param name="profiles">Profile 管理器（提供当前生效的消费点声明）；未注入时视为全部启用。</param>
    public ProfileProtocolEnablement(IProfileManager? profiles = null) {
        _profiles = profiles;
    }

    /// <inheritdoc />
    public bool IsEnabled(ProtocolKind protocol) {
        try {
            return Declaration().IsEnabled(protocol);
        } catch (InvalidOperationException) {
            // 声明本身写错（引用了不存在的节点）时 fail-closed：拒绝切换比放行到请求期报错安全。
            return false;
        }
    }

    /// <inheritdoc />
    public bool TryDescribeDisabled(ProtocolKind protocol, out string reason) {
        try {
            Declaration().AssertEnabled(protocol);
            reason = string.Empty;
            return false;
        } catch (InvalidOperationException ex) {
            reason = ex.Message;
            return true;
        }
    }

    /// <summary>当前 profile 的启用声明 — 未声明任何节点时返回「全部启用」（与请求期一致）。</summary>
    private Api.LLM.QueryServices.Nodes.LlmProviderDeclaration Declaration() {
        if (_profiles is null) return Api.LLM.QueryServices.Nodes.LlmProviderDeclaration.AllEnabled;

        var consumerId = Api.LLM.QueryServices.Nodes.LlmProviderNodes.ConsumerId;
        if (!_profiles.Current.Consumers.TryGetValue(consumerId, out var consumer) || consumer.Nodes.Count == 0)
            return Api.LLM.QueryServices.Nodes.LlmProviderDeclaration.AllEnabled;

        return Api.LLM.QueryServices.Nodes.LlmProviderDeclaration.FromDeclaredIds(
            consumer.Nodes.Select(static node => node.Id).ToArray());
    }
}
