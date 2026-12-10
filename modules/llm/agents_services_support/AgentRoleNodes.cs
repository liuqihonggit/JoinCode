namespace Core.Agents;

/// <summary>
/// 内置角色节点清单与档案索引 — 节点 ID 由枚举的 <c>[EnumValue]</c> 派生（单一命名来源）。
/// </summary>
public static class AgentRoleNodes {
    /// <summary>角色节点在 profile 中的消费点 ID（contract: role）。</summary>
    public const string ConsumerId = AgentRoleDeclaration.ConsumerId;

    private static readonly Dictionary<string, AgentRoleProfile> s_profileByNodeId = BuildIndex();

    /// <summary>全部角色节点。</summary>
    public static IReadOnlyList<IAgentRoleNode> All { get; } = [
        new CoordinatorRoleNode(),
        new ExecutorCodeRoleNode(),
        new ExecutorSearchRoleNode(),
        new ExecutorExploreRoleNode(),
        new ExecutorPlanRoleNode(),
        new ExecutorDoctorRoleNode(),
        new ExecutorVerificationRoleNode(),
        new ExecutorJoinCodeGuideRoleNode(),
        new ExecutorContextCompressionRoleNode()
    ];

    /// <summary>全部节点 ID。</summary>
    public static IReadOnlyList<string> AllNodeIds { get; } =
        [.. All.Select(static node => node.NodeId)];

    /// <summary>节点 ID → 角色档案。</summary>
    /// <param name="nodeId">节点 ID（kebab-case）。</param>
    /// <returns>角色档案</returns>
    /// <exception cref="InvalidOperationException">节点 ID 在内置档案中不存在。</exception>
    public static AgentRoleProfile ProfileOf(string nodeId) {
        ArgumentException.ThrowIfNullOrEmpty(nodeId);
        return s_profileByNodeId.TryGetValue(nodeId, out var profile)
            ? profile
            : throw new InvalidOperationException(
                $"[AGENT-ROLE-UNKNOWN] 没有节点 ID 为 '{nodeId}' 的内置角色档案。可用: {string.Join(", ", s_profileByNodeId.Keys.Order(StringComparer.Ordinal))}。");
    }

    /// <summary>
    /// 取某份档案的节点 ID — 唯一命名规则：role 的枚举**名称** kebab 化，可选再拼 variant 名称。
    /// <para>
    /// 用名称而不是 <c>[EnumValue]</c>：后者是配置里的序列化值，历史上出现过 camelCase
    /// （<c>claudeCodeGuide</c> / <c>contextCompression</c>），拿它当节点 ID 会破坏 kebab 约定。
    /// </para>
    /// </summary>
    /// <param name="profile">角色档案</param>
    /// <returns>节点 ID</returns>
    internal static string NodeIdOf(AgentRoleProfile profile) {
        ArgumentNullException.ThrowIfNull(profile);
        var role = ToKebab(profile.Role.ToString());
        return profile.Variant is { } variant ? $"{role}-{ToKebab(variant.ToString())}" : role;
    }

    /// <summary>PascalCase → kebab-case（JoinCodeGuide → join-code-guide）。</summary>
    /// <param name="pascal">PascalCase 名称</param>
    /// <returns>kebab-case 名称</returns>
    private static string ToKebab(string pascal) {
        var sb = new StringBuilder(pascal.Length + 4);
        for (var i = 0; i < pascal.Length; i++) {
            var ch = pascal[i];
            if (char.IsUpper(ch) && i > 0)
                sb.Append('-');
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    private static Dictionary<string, AgentRoleProfile> BuildIndex() {
        var index = new Dictionary<string, AgentRoleProfile>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in AgentRoleProfileRegistry.BuildBuiltInProfiles()) {
            index[NodeIdOf(profile)] = profile;
        }
        return index;
    }
}
