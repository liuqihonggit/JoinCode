
namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// Teammate 运行时状态 - 聚合团队信息和运行时状态
/// </summary>
public sealed record TeammateStatus {
    /// <summary>获取代理标识。</summary>
    public required AgentId AgentId { get; init; }
    /// <summary>获取团队标识。</summary>
    public required TeamId TeamId { get; init; }
    /// <summary>获取团队名称。</summary>
    public string? TeamName { get; init; }
    /// <summary>获取代理类型。</summary>
    public string? AgentType { get; init; }
    /// <summary>获取显示名称。</summary>
    public string? DisplayName { get; init; }
    /// <summary>获取代理状态。</summary>
    public AgentStatus Status { get; init; } = AgentStatus.Pending;
    /// <summary>获取角色。</summary>
    public string? Role { get; init; }
    /// <summary>获取颜色十六进制值。</summary>
    public string? ColorHex { get; init; }
    /// <summary>获取工作树路径。</summary>
    public string? WorktreePath { get; init; }
    /// <summary>获取权限模式。</summary>
    public string? PermissionMode { get; init; }
    /// <summary>获取启动时间。</summary>
    public DateTime? StartedAt { get; init; }
    /// <summary>获取最后活动。</summary>
    public string? LastActivity { get; init; }
    /// <summary>获取是否活跃。</summary>
    public bool IsActive { get; init; } = true;

    /// <summary>投影为 AgentCoreIdentity（Role 从 string 转换为枚举）</summary>
    public AgentCoreIdentity ToIdentity() => new(AgentId, DisplayName, Role is not null && Enum.TryParse<AgentRole>(Role, out var role) ? role : null);

    /// <summary>投影为 TeamIdentity</summary>
    public TeamIdentity ToTeamIdentity() => new(TeamId, TeamName);
}

/// <summary>
/// 团队管理器接口
/// </summary>
public interface ITeamManager : IAsyncDisposable {
    /// <summary>
    /// 创建团队
    /// </summary>
    Task<OperationResult<TeamInfo?>> CreateTeamAsync(
        string teamName,
        string? description = null,
        List<string>? initialMembers = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 删除团队
    /// </summary>
    Task<OperationResult<TeamInfo?>> DeleteTeamAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取团队信息
    /// </summary>
    Task<TeamInfo?> GetTeamAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 列出所有团队
    /// </summary>
    Task<IReadOnlyList<TeamInfo>> ListTeamsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 按团队名称获取团队 — O(1) 字典查找，避免 ListTeamsAsync + FirstOrDefault 的 O(n) 线性检索
    /// </summary>
    /// <param name="teamName">团队名称（忽略大小写）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>团队信息；不存在返回 null</returns>
    Task<TeamInfo?> GetTeamByNameAsync(string teamName, CancellationToken cancellationToken = default);

    /// <summary>
    /// 添加团队成员
    /// </summary>
    Task<OperationResult<TeamInfo?>> AddTeamMemberAsync(
        TeamId teamId,
        AgentId agentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 移除团队成员
    /// </summary>
    Task<OperationResult<TeamInfo?>> RemoveTeamMemberAsync(
        TeamId teamId,
        AgentId agentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取团队成员
    /// </summary>
    Task<IReadOnlyCollection<string>> GetTeamMembersAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 发送消息给团队成员
    /// </summary>
    Task<OperationResult<TeamInfo?>> SendMessageAsync(
        TeamId teamId,
        AgentId senderId,
        string content,
        string? messageType = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 发送消息给指定代理
    /// </summary>
    Task<OperationResult<TeamInfo?>> SendMessageToAgentAsync(
        AgentId targetAgentId,
        AgentId senderId,
        string content,
        string? messageType = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取团队消息历史
    /// </summary>
    Task<IReadOnlyList<TeamMessage>> GetTeamMessagesAsync(
        TeamId teamId,
        int limit = 50,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 广播消息给所有团队成员
    /// </summary>
    Task<OperationResult<TeamInfo?>> BroadcastMessageAsync(
        TeamId teamId,
        AgentId senderId,
        string content,
        string? messageType = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 设置聊天室发言模式（仅群主/管理员）— DSG060 / ADR 0203。
    /// </summary>
    Task<OperationResult<TeamInfo?>> SetSpeakingModeAsync(
        TeamId teamId,
        SpeakingMode mode,
        AgentId moderatorId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取聊天室发言模式 — DSG060 / ADR 0203。
    /// </summary>
    Task<SpeakingMode> GetSpeakingModeAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 推进一轮轮盘，点名下一发言者并返回上下文+水位线+选项；非 RoundRobin 模式返回失败 — DSG060 / ADR 0203。
    /// </summary>
    Task<OperationResult<RoundTurn?>> AdvanceRoundAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default,
        int waterlineThreshold = 0);

    /// <summary>
    /// 提交被点名者的发言选择（发言/沉默/让贤）；发言走现有广播管道 — DSG060 / ADR 0203。
    /// </summary>
    Task<OperationResult<RoundTurn?>> SubmitSpeechAsync(
        TeamId teamId,
        AgentId speakerId,
        SpeechChoice choice,
        string? content,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取房间会议额度账本（不存在时返回默认总池 200 USD）— DSG061 / ADR 0204。
    /// </summary>
    Task<MeetingBudget> GetBudgetAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 提交额度账本变更（预占/冲正/掉线记录由编排层纯逻辑算好后写回）— DSG061 / ADR 0204。
    /// </summary>
    Task<OperationResult<MeetingBudget?>> UpdateBudgetAsync(
        TeamId teamId,
        MeetingBudget budget,
        IReadOnlyList<string>? offlineMemberIds = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 设置成员活跃状态
    /// </summary>
    Task<OperationResult<TeamInfo?>> SetMemberActiveAsync(
        TeamId teamId,
        AgentId agentId,
        bool isActive,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 设置成员的模型画像（模型/端点/密钥环境变量/成员额度）— DSG061 / ADR 0204。
    /// <para>模型为 null 表示清空画像，回落全局供应商配置。</para>
    /// </summary>
    Task<OperationResult<TeamInfo?>> SetMemberModelAsync(
        TeamId teamId,
        AgentId agentId,
        ModelRef? model,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取团队允许路径
    /// </summary>
    Task<IReadOnlyCollection<TeamAllowedPath>> GetTeamAllowedPathsAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 添加团队允许路径
    /// </summary>
    Task<OperationResult<TeamInfo?>> AddTeamAllowedPathAsync(
        TeamId teamId,
        string path,
        AccessLevel accessLevel = AccessLevel.Read,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取指定团队所有成员的运行时状态
    /// </summary>
    Task<IReadOnlyList<TeammateStatus>> GetTeammateStatusesAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取所有团队所有成员的运行时状态
    /// </summary>
    Task<IReadOnlyList<TeammateStatus>> GetAllTeammateStatusesAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取聊天室信息 — 团队的聊天室视图，包含房间名和成员显示名列表 — ADR 0109
    /// </summary>
    Task<ChatRoomInfo?> GetChatRoomInfoAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 撤回团队消息 — 对标 QQ 消息撤回（2 分钟内可撤回）— ADR 0109 决策11。
    /// <para>权限：发送者本人或管理员/群主可撤回。</para>
    /// <para>效果：消息 Visibility=Hidden + 广播撤回系统通知。</para>
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="messageId">消息标识</param>
    /// <param name="revokerId">撤回者标识</param>
    /// <param name="reason">撤回原因（可选）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>撤回结果（成功包含团队信息）</returns>
    Task<OperationResult<TeamInfo?>> RevokeMessageAsync(
        TeamId teamId,
        MessageId messageId,
        AgentId revokerId,
        string? reason = null,
        CancellationToken cancellationToken = default);
}