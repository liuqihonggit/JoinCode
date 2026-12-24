namespace Core.Agents.Coordinator;

/// <summary>
/// 聊天室状态持久化 DTO — 单房间序列化格式，用于 IChatRoomStore 按需加载 — ADR 0109 决策13。
/// </summary>
public sealed class ChatRoomStateData {
    /// <summary>团队/聊天室信息</summary>

    public TeamInfo? Info { get; set; }

    /// <summary>成员 ID 列表</summary>
    public List<AgentId> Members { get; set; } = [];

    /// <summary>消息列表</summary>
    public List<TeamMessage> Messages { get; set; } = [];

    /// <summary>会话 ID</summary>
    public SessionId? SessionId { get; set; }

    /// <summary>允许路径列表</summary>
    public List<TeamAllowedPath> AllowedPaths { get; set; } = [];

    /// <summary>成员详情列表</summary>
    public List<TeamMemberInfo> MemberDetails { get; set; } = [];

    /// <summary>最大消息保留数</summary>
    public int MaxMessageCount { get; set; } = 1000;

    /// <summary>发言模式（自由聊天/轮盘辩论）— DSG060 / ADR 0203。</summary>
    public SpeakingMode SpeakingMode { get; set; } = SpeakingMode.FreeChat;

    /// <summary>轮盘状态快照（null 表示未开局或未启用轮盘）— DSG060 / ADR 0203。</summary>
    public RoundRobinStateData? RoundRobin { get; set; }

    /// <summary>会议双层额度账本快照 — DSG061 / ADR 0204。</summary>
    public MeetingBudgetData Budget { get; set; } = new();

    /// <summary>从 ChatRoomState 创建可序列化 DTO — 消息列表从 MessagesByTime 读取(已按时间排序)</summary>
    public static ChatRoomStateData FromState(ChatRoomState state) => new() {
        Info = state.Info,
        Members = [.. state.Members],
        Messages = [.. state.MessagesByTime],
        SessionId = state.SessionId,
        AllowedPaths = [.. state.AllowedPaths.Values],
        MemberDetails = [.. state.MemberDetails.Values],
        MaxMessageCount = state.MaxMessageCount,
        SpeakingMode = state.SpeakingMode,
        RoundRobin = state.RoundRobin is null ? null : RoundRobinStateData.FromState(state.RoundRobin),
        Budget = MeetingBudgetData.FromState(state.Budget),
    };

    /// <summary>从 DTO 恢复 ChatRoomState（不可变集合 + WithMessages 构建双索引）</summary>
    public ChatRoomState ToState() {
        var state = new ChatRoomState {
            Info = Info ?? throw new InvalidOperationException("团队状态缺少 Info，无法恢复 ChatRoomState"),
            Members = Members.ToImmutableHamTSet(),
            SessionId = SessionId,
            AllowedPaths = AllowedPaths.ToImmutableHamT(p => p.Path),
            MemberDetails = MemberDetails.ToImmutableHamT(m => m.AgentId),
            MaxMessageCount = MaxMessageCount,
            SpeakingMode = SpeakingMode,
            RoundRobin = RoundRobin?.ToState(),
            Budget = Budget.ToState(),
        };
        return state.WithMessages(Messages);
    }
}

/// <summary>
/// 轮盘状态序列化 DTO — Spoken 用 List 承载（不可变集合不直接序列化）— DSG060 / ADR 0203。
/// </summary>
public sealed class RoundRobinStateData {
    /// <summary>下一发言者在有序活跃成员表中的下标。</summary>
    public int Cursor { get; set; }
    /// <summary>当前轮次，从 1 起。</summary>
    public int Round { get; set; } = 1;
    /// <summary>本轮已获机会（含沉默/让贤）的成员 ID 列表。</summary>
    public List<string> Spoken { get; set; } = [];
    /// <summary>本轮累计新消息数（压力水位）。</summary>
    public int Waterline { get; set; }

    /// <summary>从不可变轮盘状态创建 DTO。</summary>
    public static RoundRobinStateData FromState(RoundRobinState state) => new() {
        Cursor = state.Cursor,
        Round = state.Round,
        Spoken = [.. state.Spoken],
        Waterline = state.Waterline,
    };

    /// <summary>还原为不可变轮盘状态。</summary>
    public RoundRobinState ToState() => new() {
        Cursor = Cursor,
        Round = Round,
        Spoken = Spoken.ToImmutableHashSet(),
        Waterline = Waterline,
    };
}

/// <summary>
/// 会议额度账本序列化 DTO — 不可变字典转 Dictionary 承载 — DSG061 / ADR 0204。
/// </summary>
public sealed class MeetingBudgetData {
    /// <summary>会议总池上限（USD）。</summary>
    public decimal TotalUsd { get; set; } = MeetingBudget.DefaultTotalUsd;

    /// <summary>已结算的会议累计花费（USD）。</summary>
    public decimal SpentUsd { get; set; }

    /// <summary>在途预占（memberId → 估值 USD）。</summary>
    public Dictionary<string, decimal> Reserved { get; set; } = [];

    /// <summary>成员已结算花费（memberId → USD）。</summary>
    public Dictionary<string, decimal> MemberSpent { get; set; } = [];

    /// <summary>成员掉线记录（memberId → 原因快照）— DSG061 / ADR 0204。</summary>
    public Dictionary<string, MemberOfflineRecordData> Offline { get; set; } = [];

    /// <summary>成员连续错误次数（memberId → 次数）— 真实发言链路累计失败用。</summary>
    public Dictionary<string, int> MemberErrors { get; set; } = [];

    /// <summary>从不可变账本创建 DTO。</summary>
    public static MeetingBudgetData FromState(MeetingBudget budget) => new() {
        TotalUsd = budget.TotalUsd,
        SpentUsd = budget.SpentUsd,
        Reserved = budget.Reserved.ToDictionary(kvp => kvp.Key.Value, kvp => kvp.Value),
        MemberSpent = budget.MemberSpent.ToDictionary(kvp => kvp.Key.Value, kvp => kvp.Value),
        Offline = budget.Offline.ToDictionary(kvp => kvp.Key.Value, kvp => MemberOfflineRecordData.FromRecord(kvp.Value)),
        MemberErrors = budget.MemberErrors.ToDictionary(kvp => kvp.Key.Value, kvp => kvp.Value),
    };

    /// <summary>还原为不可变账本状态。</summary>
    public MeetingBudget ToState() => new() {
        TotalUsd = TotalUsd,
        SpentUsd = SpentUsd,
        Reserved = Reserved.ToImmutableDictionary(kvp => AgentId.From(kvp.Key), kvp => kvp.Value),
        MemberSpent = MemberSpent.ToImmutableDictionary(kvp => AgentId.From(kvp.Key), kvp => kvp.Value),
        Offline = Offline.ToDictionary(kvp => AgentId.From(kvp.Key), kvp => kvp.Value.ToRecord()).ToImmutableDictionary(),
        MemberErrors = MemberErrors.ToImmutableDictionary(kvp => AgentId.From(kvp.Key), kvp => kvp.Value),
    };
}

/// <summary>成员掉线记录序列化 DTO — DSG061 / ADR 0204。</summary>
public sealed class MemberOfflineRecordData {
    /// <summary>掉线原因状态。</summary>
    public PresenceStatus Status { get; set; }
    /// <summary>原因说明。</summary>
    public string Reason { get; set; } = string.Empty;
    /// <summary>掉线发生时间（UTC）。</summary>
    public DateTime AtUtc { get; set; }

    /// <summary>从不可变记录创建 DTO。</summary>
    public static MemberOfflineRecordData FromRecord(MemberOfflineRecord record) => new() {
        Status = record.Status,
        Reason = record.Reason,
        AtUtc = record.AtUtc,
    };

    /// <summary>还原为不可变记录。</summary>
    public MemberOfflineRecord ToRecord() => new() {
        Status = Status,
        Reason = Reason,
        AtUtc = AtUtc,
    };
}
