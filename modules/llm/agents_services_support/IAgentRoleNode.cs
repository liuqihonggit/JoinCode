namespace Core.Agents;

/// <summary>
/// 内置角色节点 — 一个节点 = 一份 <see cref="AgentRoleProfile"/>（role + 可选 variant）。
/// <para>
/// TASK100 S3：9 份内置档案此前只存在于 <c>BuildBuiltInProfiles()</c> 的一个大数组里，
/// 既无法被 profile 单独开关，也不在 <c>--dump-nodes</c> 视野内。
/// 抽成节点后：档案数据仍只写一次（<c>BuildBuiltInProfiles</c> 是唯一来源，节点只是按 ID 取视图），
/// 启停由 profile 消费点 <c>agent-roles</c> 决定。
/// </para>
/// </summary>
public interface IAgentRoleNode {
    /// <summary>节点 ID（kebab-case，如 executor-code）。</summary>
    string NodeId { get; }

    /// <summary>该节点对应的角色档案。</summary>
    AgentRoleProfile Profile { get; }
}
