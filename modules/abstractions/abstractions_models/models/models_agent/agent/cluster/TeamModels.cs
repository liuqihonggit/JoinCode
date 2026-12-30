namespace JoinCode.Abstractions.Models.Agent;

public sealed record TeamAllowedPath {
    /// <summary>获取允许的路径。</summary>
    public required string Path { get; init; }
    /// <summary>获取访问级别。</summary>
    public AccessLevel AccessLevel { get; init; } = AccessLevel.Read;
}

public sealed record TeamMemberInfo {
    /// <summary>获取 Agent 标识。</summary>
    public required AgentId AgentId { get; init; }
    /// <summary>获取角色。</summary>
    public string? Role { get; init; }
    /// <summary>获取是否活跃。</summary>
    public bool IsActive { get; init; } = true;
    /// <summary>获取加入时间。</summary>
    public DateTime JoinedAt { get; init; } = DateTime.UtcNow;
    /// <summary>获取颜色标识。</summary>
    public string? Color { get; init; }
    /// <summary>
    /// 成员模型连接画像 — DSG061 / ADR 0204：每成员可接不同模型/端点。
    /// <para>null 表示沿用全局 ProviderConfig.Current（向后兼容自由聊天成员）。</para>
    /// </summary>
    public ModelRef? Model { get; init; }
}

/// <summary>
/// 成员模型连接画像（DSG061 / ADR 0204）— 纯数据，零 IO。
/// <para>
/// 由 meeting.json 的成员项投影而来，connection-profile 零件把它转成 ProviderConfig 交给
/// <c>IQueryServiceFactory.Create</c>。<see cref="ApiKeyEnv"/> 只存环境变量名，绝不落明文密钥；
/// 免校验的反向代理也填名字，其值允许为空串。
/// </para>
/// </summary>
public sealed record ModelRef {
    /// <summary>供应商协议标识（如 openai-compatible），必须命中 llm-providers 契约的已启用节点。</summary>
    public required string Provider { get; init; }
    /// <summary>模型 ID（如 deepseek-chat / glm-5），投影到 QueryOptions.ModelId。</summary>
    public required string ModelId { get; init; }
    /// <summary>
    /// API 端点 — 任意 http(s)://host[:port]/path（含端口，反向代理天然可用）。
    /// null 时回落全局配置的 Endpoint。
    /// </summary>
    public string? Endpoint { get; init; }
    /// <summary>存放 API Key 的环境变量名（必填；只存名字，不存密钥明文）。</summary>
    public required string ApiKeyEnv { get; init; }
    /// <summary>成员级额度上限（USD）；null 表示不设成员额度，只用会议总池。</summary>
    public decimal? QuotaUsd { get; init; }
}

/// <summary>
/// 团队信息
/// </summary>
public sealed record TeamInfo {
    /// <summary>
    /// 团队ID
    /// </summary>
    public required TeamId TeamId { get; init; }

    /// <summary>
    /// 团队名称
    /// </summary>
    public required string TeamName { get; init; }

    /// <summary>
    /// 团队描述
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// 团队Leader的AgentId
    /// </summary>
    public AgentId? LeadAgentId { get; init; }

    /// <summary>
    /// 成员列表
    /// </summary>
    public IReadOnlyCollection<AgentId> Members { get; init; } = Array.Empty<AgentId>();

    /// <summary>
    /// 成员详细信息
    /// </summary>
    public IReadOnlyList<TeamMemberInfo> MemberDetails { get; init; } = Array.Empty<TeamMemberInfo>();

    /// <summary>
    /// 团队级允许路径
    /// </summary>
    public IReadOnlyList<TeamAllowedPath> AllowedPaths { get; init; } = Array.Empty<TeamAllowedPath>();

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// 最后活动时间
    /// </summary>
    public DateTime LastActivityAt { get; init; } = DateTime.UtcNow;

    private static readonly ConditionalWeakTable<TeamInfo, Dictionary<AgentId, TeamMemberInfo>> s_memberIndexes = new();

    /// <summary>按成员 AgentId 查成员详情（O(1)）；不是团队成员返回 null。索引按团队实例缓存一次，消费方不再各自扫描 MemberDetails。</summary>
    /// <param name="agentId">成员 AgentId。</param>
    /// <returns>成员详情；未登记返回 <see langword="null"/>。</returns>
    public TeamMemberInfo? FindMember(AgentId agentId) {
        var index = s_memberIndexes.GetValue(this, static team => {
            var map = new Dictionary<AgentId, TeamMemberInfo>(team.MemberDetails.Count);
            foreach (var member in team.MemberDetails)
                map.TryAdd(member.AgentId, member);
            return map;
        });
        return index.TryGetValue(agentId, out var found) ? found : null;
    }
}

/// <summary>
/// 团队消息
/// </summary>
public sealed record TeamMessage {
    /// <summary>
    /// 消息ID
    /// </summary>
    public required MessageId MessageId { get; init; }

    /// <summary>
    /// 团队ID
    /// </summary>
    public required TeamId TeamId { get; init; }

    /// <summary>
    /// 发送者ID
    /// </summary>
    public required AgentId SenderId { get; init; }

    /// <summary>
    /// 消息内容
    /// </summary>
    public required string Content { get; init; }

    /// <summary>
    /// 消息类型
    /// </summary>
    public string MessageType { get; init; } = AgentOutputChunkType.Text.ToValue();

    /// <summary>
    /// 发送时间
    /// </summary>
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// 是否已读
    /// </summary>
    public bool IsRead { get; set; }

    /// <summary>消息可见性 — 控制投递范围，对标 QQ 系统消息/私信/撤回 — ADR 0109 决策8。</summary>
    public MessageVisibility Visibility { get; init; } = MessageVisibility.Public;

    /// <summary>私信目标 AgentId（仅 Visibility=Private 时有效）</summary>
    public AgentId? ToAgentId { get; init; }

    /// <summary>撤回原因（仅 Visibility=Hidden 时有效，记录撤回原因供审计）</summary>
    public string? RevokeReason { get; init; }

    /// <summary>@提及的 AgentId 列表（null 表示无 @提及）— ADR 0109 决策12。</summary>
    public IReadOnlyList<string>? Mentions { get; init; }
}