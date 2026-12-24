
namespace Core.Agents.Coordinator;

/// <summary>
/// 团队管理器实现
/// 使用 Actor 邮箱管道串行化写操作，消除显式锁 — TASK001
/// </summary>
public sealed partial class TeamManager : ServiceEntity, ITeamManager, IDisposable {
    private readonly TeamRegistry _registry = new();
    private readonly TeamActor _actor;
    private readonly TeamMessageDispatcher _messageDispatcher;
    private readonly TeammateStatusBuilder _teammateStatusBuilder;
    private readonly ChatRoomViewBuilder _chatRoomViewBuilder;
    private readonly ITelemetryService? _telemetryService;
    private readonly ITeammateMailboxService? _mailboxService;
    private readonly IMailboxHub? _mailboxHub;
    private readonly IServiceProvider? _serviceProvider;
    private readonly IClockService _clock;
    private readonly ISubAgentContextAccessor _subAgentContextAccessor;
    private readonly ILogger<TeamManager>? _logger;
    private int _teamCounter;
    private int _messageCounter;

    /// <summary>
    /// 延迟解析 ITeammateObserver，打破循环依赖：
    /// AgentCoordinator → ITeammateReconnectService → ITeamManager → ITeammateObserver → AgentCoordinator
    /// </summary>
    private ITeammateObserver? ResolvedTeammateObserver =>
        _serviceProvider?.GetService(typeof(ITeammateObserver)) as ITeammateObserver;

    /// <summary>
    /// 初始化团队管理器，可选加载持久化状态
    /// </summary>
    /// <param name="clock">时钟服务</param>
    /// <param name="telemetryService">遥测服务</param>
    /// <param name="mailboxService">邮箱服务（文件通道遗留路由）</param>
    /// <param name="mailboxHub">邮箱中枢（跨通道广播 NamedPipe/Network — ADR 0111）</param>
    /// <param name="serviceProvider">服务提供者（用于延迟解析 ITeammateObserver）</param>
    /// <param name="subAgentContextAccessor">子智能体上下文访问器</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="fileSystem">文件系统（提供则启用持久化）</param>
    public TeamManager(IClockService clock, ITelemetryService? telemetryService = null, ITeammateMailboxService? mailboxService = null, IMailboxHub? mailboxHub = null, IServiceProvider? serviceProvider = null, ISubAgentContextAccessor? subAgentContextAccessor = null, ILogger<TeamManager>? logger = null, IFileSystem? fileSystem = null) {

        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _telemetryService = telemetryService;
        _mailboxService = mailboxService;
        _mailboxHub = mailboxHub;
        _serviceProvider = serviceProvider;
        _subAgentContextAccessor = subAgentContextAccessor ?? new SubAgentContextAccessor();
        _logger = logger;
        _messageDispatcher = new TeamMessageDispatcher(_registry, mailboxService, mailboxHub, _logger);
        _teammateStatusBuilder = new TeammateStatusBuilder(_registry, () => ResolvedTeammateObserver);
        _chatRoomViewBuilder = new ChatRoomViewBuilder(_registry, _teammateStatusBuilder.GetTeammateStatusesAsync);
        _persistenceFs = fileSystem;
        _stateFilePath = fileSystem is not null ? GetStateFilePath() : null;
        // 启动诊断：轮盘开关必须有据可查（AGENTS.md §3.2-10）；构造发生在装配期，只打一次。
        Diag.WriteLine($"[CHAT-ROUND] roundRobin={JccFeatureFlags.TeamRoundRobinEnabled} waterline={JccFeatureFlags.TeamWaterline}");
        _actor = new TeamActor(this, logger);
        _loadTask = FireAndForgetTask<Unit>.FromExistingTask(LoadStateAsync(), "TeamManager init");
    }

    /// <summary>
    /// 异步创建团队，校验名称唯一性与单团队限制后写入状态
    /// </summary>
    /// <param name="teamName">团队名称</param>
    /// <param name="description">团队描述</param>
    /// <param name="initialMembers">初始成员列表</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>创建结果（成功包含团队信息，失败包含错误消息）</returns>
    public async Task<OperationResult<TeamInfo?>> CreateTeamAsync(
        string teamName,
        string? description = null,
        List<string>? initialMembers = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(teamName)) {
            return OperationResult<TeamInfo?>.Fail("团队名称不能为空");
        }

        // 单团队限制：当前会话已存在团队时不允许再创建（对齐 TS TeamCreateTool）
        var sessionId = _subAgentContextAccessor.Current?.SessionId;
        if (sessionId is { } ownerSessionId && _registry.TryGetRoomBySessionId(ownerSessionId, out _)) {
            return OperationResult<TeamInfo?>.Fail("已在团队中，请先使用 TeamDelete 删除当前团队");
        }

        // 名称唯一性检查（对齐 TS generateUniqueTeamName）
        if (_registry.TryGetTeamByName(teamName, out _)) {
            return OperationResult<TeamInfo?>.Fail($"团队名称 '{teamName}' 已存在，请使用其他名称");
        }

        var teamId = GenerateTeamId();
        var room = BuildNewTeamRoom(teamId, teamName, description, initialMembers, sessionId);

        _registry.AddRoom(teamId, room);
        RegisterInitialMembers(teamId, initialMembers);

        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(room.Info);
    }

    private ChatRoomState BuildNewTeamRoom(TeamId teamId, string teamName, string? description, List<string>? initialMembers, SessionId? sessionId) {
        // 加入时间必须按声明顺序单调递增：轮盘公平性以 JoinedAt 为稳定序（ADR 0203）。
        // 早先在无序集合上逐成员取时钟，微秒抖动会把顺序打乱（真机实测 alice→carol→bob），
        // 故这里先固定顺序快照，再用 +1 tick 保序（tick=100ns，显示精度不受影响）。
        var orderedMembers = initialMembers is null ? new List<AgentId>() : initialMembers.Select(AgentId.From).ToList();
        var joinedBase = _clock.GetUtcNow();
        var members = orderedMembers.ToImmutableHamTSet();
        var memberDetails = orderedMembers
            .Select((id, index) => (Id: id, JoinedAt: joinedBase.AddTicks(index)))
            .ToImmutableHamT(
                x => x.Id,
                x => new TeamMemberInfo { AgentId = x.Id, JoinedAt = x.JoinedAt });

        AgentId? leadAgentId = orderedMembers.Count > 0 ? orderedMembers[0] : null;

        var team = new TeamInfo {
            TeamId = teamId,
            TeamName = teamName,
            Description = description,
            LeadAgentId = leadAgentId,
            Members = members,
            MemberDetails = memberDetails.Values.ToList(),
            CreatedAt = _clock.GetUtcNow(),
            LastActivityAt = _clock.GetUtcNow()
        };

        var room = new ChatRoomState {
            Info = team,
            Members = members,
            MemberDetails = memberDetails,
        };

        return sessionId is not null ? room with { SessionId = sessionId } : room;
    }

    private void RegisterInitialMembers(TeamId teamId, List<string>? initialMembers) {
        if (initialMembers is null) return;

        foreach (var member in initialMembers) {
            _registry.RegisterAgentToTeam(AgentId.From(member), teamId);
        }
    }

    /// <summary>
    /// 异步删除团队，要求无活跃成员才能删除
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除结果（成功包含已删除团队信息）</returns>
    public async Task<OperationResult<TeamInfo?>> DeleteTeamAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            RecordTeamMetrics("delete", false);
            return OperationResult<TeamInfo?>.Fail($"团队 {teamId} 不存在");
        }

        var team = room.Info;

        // Active member 安全检查（对齐 TS TeamDeleteTool）
        {
            var activeMembers = room.MemberDetails.Values.Where(m => m.IsActive);
            if (activeMembers.Any()) {
                var activeNames = string.Join(", ", activeMembers.Select(m => m.AgentId));
                return OperationResult<TeamInfo?>.Fail($"团队仍有活跃成员: {activeNames}，请先优雅关闭所有队友再删除团队");
            }
        }

        _registry.TryRemoveRoom(teamId, out _);

        RecordTeamMetrics("delete", true);
        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(team);
    }

    /// <summary>
    /// 异步获取指定团队信息
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>团队信息，不存在则返回 null</returns>
    public Task<TeamInfo?> GetTeamAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default) {
        _registry.TryGetRoom(teamId, out var room);
        return Task.FromResult(room?.Info);
    }

    /// <summary>
    /// 异步列出所有团队
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>团队信息只读列表</returns>
    public Task<IReadOnlyList<TeamInfo>> ListTeamsAsync(
        CancellationToken cancellationToken = default) {
        var teams = _registry.GetAllRooms().Select(r => r.Info).ToList();
        return Task.FromResult<IReadOnlyList<TeamInfo>>(teams);
    }

    /// <summary>
    /// 按团队名称获取团队 — O(1) 字典查找，委托到 TeamRegistry.FindTeamByName
    /// </summary>
    public Task<TeamInfo?> GetTeamByNameAsync(string teamName, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(teamName);
        return Task.FromResult(_registry.TryGetTeamByName(teamName, out var info) ? info : null);
    }

    /// <summary>
    /// 异步向团队添加成员
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="agentId">智能体标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>添加结果（成功包含更新后的团队信息）</returns>
    public async Task<OperationResult<TeamInfo?>> AddTeamMemberAsync(
        TeamId teamId,
        AgentId agentId,
        CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<OperationResult<TeamInfo?>>();
        _actor.Tell(new AddMemberCmd(teamId, agentId, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<TeamInfo?>> AddMemberInternalAsync(
        TeamId teamId, AgentId agentId, CancellationToken cancellationToken) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<TeamInfo?>.Fail($"团队 {teamId} 不存在");
        }

        if (room.Members.Contains(agentId)) {
            return OperationResult<TeamInfo?>.Fail($"代理 {agentId} 已经是团队成员");
        }

        room = room with {
            Members = room.Members.Add(agentId),
            MemberDetails = room.MemberDetails.Add(agentId, new TeamMemberInfo { AgentId = agentId, JoinedAt = _clock.GetUtcNow() })
        };
        room = UpdateRoomMembers(teamId, room);

        _registry.RegisterAgentToTeam(agentId, teamId);

        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(room.Info);
    }

    /// <summary>
    /// 异步从团队移除成员
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="agentId">智能体标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>移除结果（成功包含更新后的团队信息）</returns>
    public async Task<OperationResult<TeamInfo?>> RemoveTeamMemberAsync(
        TeamId teamId,
        AgentId agentId,
        CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<OperationResult<TeamInfo?>>();
        _actor.Tell(new RemoveMemberCmd(teamId, agentId, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<TeamInfo?>> RemoveMemberInternalAsync(
        TeamId teamId, AgentId agentId, CancellationToken cancellationToken) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<TeamInfo?>.Fail($"团队 {teamId} 不存在");
        }

        if (!room.Members.Contains(agentId)) {
            return OperationResult<TeamInfo?>.Fail($"代理 {agentId} 不是团队成员");
        }

        room = room with {
            Members = room.Members.Remove(agentId),
            MemberDetails = room.MemberDetails.Remove(agentId)
        };

        _registry.UnregisterAgentFromTeam(agentId);

        room = UpdateRoomMembers(teamId, room);

        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(room.Info);
    }

    /// <summary>
    /// 异步获取团队成员列表
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>成员标识只读集合</returns>
    public Task<IReadOnlyCollection<string>> GetTeamMembersAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return Task.FromResult<IReadOnlyCollection<string>>(Array.Empty<string>());
        }

        return Task.FromResult<IReadOnlyCollection<string>>(room.Members.Select(m => m.Value).ToArray());
    }

    /// <summary>
    /// 异步向团队发送消息，要求发送者是团队成员
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="senderId">发送者标识</param>
    /// <param name="content">消息内容</param>
    /// <param name="messageType">消息类型（默认 broadcast）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>发送结果（成功包含更新后的团队信息）</returns>
    public async Task<OperationResult<TeamInfo?>> SendMessageAsync(
        TeamId teamId,
        string senderId,
        string content,
        string? messageType = null,
        CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<OperationResult<TeamInfo?>>();
        _actor.Tell(new SendMsgCmd(teamId, senderId, content, messageType, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<TeamInfo?>> SendMsgInternalAsync(
        TeamId teamId, string senderId, string content, string? messageType, CancellationToken cancellationToken) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<TeamInfo?>.Fail($"团队 {teamId} 不存在");
        }

        if (!room.Members.Contains(AgentId.From(senderId))) {
            return OperationResult<TeamInfo?>.Fail($"发送者 {senderId} 不是团队成员");
        }

        var message = new TeamMessage {
            MessageId = GenerateMessageId(),
            TeamId = teamId,
            SenderId = senderId,
            Content = content,
            MessageType = messageType ?? "broadcast",
            Timestamp = _clock.GetUtcNow()
        };

        if (room.Messages.ContainsKey(message.MessageId)) {
            _logger?.LogDebug("Duplicate team message {MessageId} skipped in SendMessageAsync", message.MessageId);
            return OperationResult<TeamInfo?>.Ok(room.Info);
        }

        room = room.TryAddMessage(message).State;
        room = TouchRoomActivity(teamId, room);

        await _messageDispatcher.PersistTeamMessageToMailboxAsync(teamId, message, cancellationToken).ConfigureAwait(false);

        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(room.Info);
    }

    /// <summary>
    /// 异步向团队中指定智能体发送私信
    /// </summary>
    /// <param name="targetAgentId">目标智能体标识</param>
    /// <param name="senderId">发送者标识</param>
    /// <param name="content">消息内容</param>
    /// <param name="messageType">消息类型（默认 direct）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>发送结果（成功包含团队信息）</returns>
    public async Task<OperationResult<TeamInfo?>> SendMessageToAgentAsync(
        string targetAgentId,
        string senderId,
        string content,
        string? messageType = null,
        CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<OperationResult<TeamInfo?>>();
        _actor.Tell(new SendDirectMsgCmd(targetAgentId, senderId, content, messageType, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<TeamInfo?>> SendDirectMsgInternalAsync(
        string targetAgentId, string senderId, string content, string? messageType, CancellationToken cancellationToken) {
        if (!_registry.TryGetTeamIdForAgent(AgentId.From(targetAgentId), out var teamId)) {
            return OperationResult<TeamInfo?>.Fail($"代理 {targetAgentId} 不属于任何团队");
        }

        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<TeamInfo?>.Fail($"团队 {teamId} 不存在");
        }

        if (!room.Members.Contains(AgentId.From(senderId))) {
            return OperationResult<TeamInfo?>.Fail($"发送者 {senderId} 不是团队成员");
        }

        var message = new TeamMessage {
            MessageId = GenerateMessageId(),
            TeamId = teamId,
            SenderId = senderId,
            Content = $"[私信给 {targetAgentId}] {content}",
            MessageType = messageType ?? "direct",
            Timestamp = _clock.GetUtcNow()
        };

        if (room.Messages.ContainsKey(message.MessageId)) {
            _logger?.LogDebug("Duplicate team message {MessageId} skipped in SendMessageToAgentAsync", message.MessageId);
            return OperationResult<TeamInfo?>.Ok(room.Info);
        }

        room = room.TryAddMessage(message).State;
        _registry.UpdateRoom(teamId, room);

        await _messageDispatcher.PersistDirectMessageToMailboxAsync(targetAgentId, senderId, content, messageType ?? "direct", teamId, cancellationToken).ConfigureAwait(false);

        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(room.Info);
    }

    /// <summary>
    /// 异步获取团队消息列表，按时间倒序返回指定条数
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="limit">返回消息上限（默认 50）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>团队消息只读列表</returns>
    public async Task<IReadOnlyList<TeamMessage>> GetTeamMessagesAsync(
        TeamId teamId,
        int limit = 50,
        CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<IReadOnlyList<TeamMessage>>();
        _actor.Tell(new GetMsgsCmd(teamId, limit, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    private IReadOnlyList<TeamMessage> GetMsgsInternal(TeamId teamId, int limit) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return Array.Empty<TeamMessage>();
        }

        return room.GetMessages(limit);
    }

    /// <summary>
    /// 异步广播消息到团队所有成员，要求发送者是团队成员
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="senderId">发送者标识</param>
    /// <param name="content">消息内容</param>
    /// <param name="messageType">消息类型（默认 broadcast）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>广播结果（成功包含更新后的团队信息）</returns>
    public async Task<OperationResult<TeamInfo?>> BroadcastMessageAsync(
        TeamId teamId,
        string senderId,
        string content,
        string? messageType = null,
        CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<OperationResult<TeamInfo?>>();
        _actor.Tell(new BroadcastMsgCmd(teamId, senderId, content, messageType, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 设置聊天室发言模式（仅群主/管理员）— DSG060 / ADR 0203。
    /// </summary>
    public async Task<OperationResult<TeamInfo?>> SetSpeakingModeAsync(
        TeamId teamId, SpeakingMode mode, string moderatorId, CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<OperationResult<TeamInfo?>>();
        _actor.Tell(new SetSpeakingModeCmd(teamId, mode, moderatorId, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 获取聊天室发言模式（读操作，直读 Registry）— DSG060 / ADR 0203。
    /// </summary>
    public Task<SpeakingMode> GetSpeakingModeAsync(TeamId teamId, CancellationToken cancellationToken = default) {
        return Task.FromResult(_registry.TryGetRoom(teamId, out var room) ? room.SpeakingMode : SpeakingMode.FreeChat);
    }

    /// <summary>获取房间会议额度账本 — DSG061 / ADR 0204。</summary>
    public Task<MeetingBudget> GetBudgetAsync(TeamId teamId, CancellationToken cancellationToken = default) {
        return Task.FromResult(_registry.TryGetRoom(teamId, out var room) ? room.Budget : new MeetingBudget());
    }

    /// <summary>提交会议额度账本变更（写操作进 Actor 串行）— DSG061 / ADR 0204。</summary>
    public async Task<OperationResult<MeetingBudget?>> UpdateBudgetAsync(
        TeamId teamId,
        MeetingBudget budget,
        IReadOnlyList<string>? offlineMemberIds = null,
        CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<OperationResult<MeetingBudget?>>();
        _actor.Tell(new UpdateBudgetCmd(teamId, budget, offlineMemberIds, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<MeetingBudget?>> UpdateBudgetInternalAsync(
        TeamId teamId,
        MeetingBudget budget,
        IReadOnlyList<string>? offlineMemberIds,
        CancellationToken cancellationToken) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<MeetingBudget?>.Fail($"团队 {teamId} 不存在");
        }

        var newDetails = room.MemberDetails;
        if (offlineMemberIds is not null) {
            foreach (var memberId in offlineMemberIds) {
                if (newDetails.TryGetValue(AgentId.From(memberId), out var member) && member.IsActive) {
                    newDetails = newDetails.SetItem(AgentId.From(memberId), member with { IsActive = false });
                }
            }
        }

        room = room with {
            Budget = budget,
            MemberDetails = newDetails,
            Info = room.Info with { MemberDetails = [.. newDetails.Values] },
        };
        _registry.UpdateRoom(teamId, room);
        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<MeetingBudget?>.Ok(budget);
    }

    /// <summary>
    /// 推进一轮轮盘，点名下一发言者 — DSG060 / ADR 0203。
    /// </summary>
    public async Task<OperationResult<RoundTurn?>> AdvanceRoundAsync(TeamId teamId, CancellationToken cancellationToken = default, int waterlineThreshold = 0) {
        var reply = TcsFactory.Create<OperationResult<RoundTurn?>>();
        _actor.Tell(new AdvanceRoundCmd(teamId, waterlineThreshold, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 提交被点名者的发言选择 — DSG060 / ADR 0203。
    /// </summary>
    public async Task<OperationResult<RoundTurn?>> SubmitSpeechAsync(
        TeamId teamId, string speakerId, SpeechChoice choice, string? content, CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<OperationResult<RoundTurn?>>();
        _actor.Tell(new SubmitSpeechCmd(teamId, speakerId, choice, content, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<TeamInfo?>> SetSpeakingModeInternalAsync(
        TeamId teamId, SpeakingMode mode, string moderatorId, CancellationToken cancellationToken) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<TeamInfo?>.Fail($"团队 {teamId} 不存在");
        }
        if (!TeamMessageDispatcher.IsAdminOrOwner(AgentId.From(moderatorId), room.MemberDetails, room.Info)) {
            return OperationResult<TeamInfo?>.Fail($"成员 {moderatorId} 无权切换发言模式（仅群主/管理员）");
        }
        // 开关守卫（领域层，挡住所有调用路径）：轮盘模式需 JCC_TEAM_ROUND_ROBIN=1；切回自由聊天永远允许。
        if (mode == SpeakingMode.RoundRobin && !JccFeatureFlags.TeamRoundRobinEnabled) {
            return OperationResult<TeamInfo?>.Fail("轮盘辩论模式未启用：请设置环境变量 JCC_TEAM_ROUND_ROBIN=1");
        }

        var newRoundRobin = mode == SpeakingMode.RoundRobin
            ? (room.RoundRobin ?? new RoundRobinState())
            : null;
        room = room with { SpeakingMode = mode, RoundRobin = newRoundRobin };
        _registry.UpdateRoom(teamId, room);
        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(room.Info);
    }

    private async Task<OperationResult<RoundTurn?>> AdvanceRoundInternalAsync(TeamId teamId, int waterlineThreshold, CancellationToken cancellationToken) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<RoundTurn?>.Fail($"团队 {teamId} 不存在");
        }
        if (room.SpeakingMode != SpeakingMode.RoundRobin) {
            return OperationResult<RoundTurn?>.Fail("当前为自由聊天模式，无需推进轮盘");
        }

        var orderedActive = GetOrderedActiveMembers(room);
        var current = room.RoundRobin ?? new RoundRobinState();
        var context = room.GetMessages(AdvanceContextLimit);
        var result = RoundRobinScheduler.Advance(current, orderedActive, context, waterlineThreshold);

        room = room with { RoundRobin = result.State };
        _registry.UpdateRoom(teamId, room);
        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<RoundTurn?>.Ok(result.Turn);
    }

    private async Task<OperationResult<RoundTurn?>> SubmitSpeechInternalAsync(
        TeamId teamId, string speakerId, SpeechChoice choice, string? content, CancellationToken cancellationToken) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<RoundTurn?>.Fail($"团队 {teamId} 不存在");
        }
        if (room.SpeakingMode != SpeakingMode.RoundRobin) {
            return OperationResult<RoundTurn?>.Fail("当前非轮盘辩论模式");
        }
        var current = room.RoundRobin ?? new RoundRobinState();
        var orderedActive = GetOrderedActiveMembers(room);
        // 主持人可代提交，故不强制 speakerId 必须等于被点名者；但必须是在线成员。
        if (!room.Members.Contains(AgentId.From(speakerId))) {
            return OperationResult<RoundTurn?>.Fail($"成员 {speakerId} 不在团队中");
        }

        var updated = RoundRobinScheduler.ApplyChoice(current, orderedActive, speakerId, choice);
        room = room with { RoundRobin = updated };

        // 发言：走现有广播管道真实投递。
        if (choice == SpeechChoice.Speak) {
            if (string.IsNullOrWhiteSpace(content)) {
                return OperationResult<RoundTurn?>.Fail("发言内容不能为空");
            }
            var message = new TeamMessage {
                MessageId = GenerateMessageId(),
                TeamId = teamId,
                SenderId = speakerId,
                Content = content,
                MessageType = "broadcast",
                Timestamp = _clock.GetUtcNow()
            };
            if (!room.Messages.ContainsKey(message.MessageId)) {
                room = room.TryAddMessage(message).State;
                await _messageDispatcher.PersistTeamMessageToMailboxAsync(teamId, message, cancellationToken).ConfigureAwait(false);
            }
        }

        room = TouchRoomActivity(teamId, room);
        await SaveStateAsync(cancellationToken).ConfigureAwait(false);

        // 让贤：立即推进到下一位；沉默/发言：返回空 Turn（由调用方再 Advance）。
        var nextTurn = choice == SpeechChoice.Yield
            ? RoundRobinScheduler.Advance(room.RoundRobin ?? updated, orderedActive, room.GetMessages(AdvanceContextLimit)).Turn
            : new RoundTurn { Round = updated.Round, Waterline = updated.Waterline };
        return OperationResult<RoundTurn?>.Ok(nextTurn);
    }

    /// <summary>上下文消息条数上限（避免全量注入）。</summary>
    private static readonly int AdvanceContextLimit = FeatureFlagCatalog.GetInt("TeamManager.AdvanceContextLimit"); // yaml默认 10

    /// <summary>
    /// 生成有序活跃成员表：按 MemberDetails.JoinedAt 稳定排序，取活跃成员。
    /// <para>稳定序是公平轮转的基础；成员增减后每轮重算，cursor 由调度器取模收缩。</para>
    /// </summary>
    private static IReadOnlyList<string> GetOrderedActiveMembers(ChatRoomState room) {
        return room.MemberDetails.Values
            .Where(m => m.IsActive)
            .OrderBy(m => m.JoinedAt)
            .ThenBy(m => m.AgentId.Value, StringComparer.Ordinal)
            .Select(m => m.AgentId.Value)
            .ToList();
    }

    private async Task<OperationResult<TeamInfo?>> BroadcastMsgInternalAsync(
        TeamId teamId, string senderId, string content, string? messageType, CancellationToken cancellationToken) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<TeamInfo?>.Fail($"团队 {teamId} 不存在");
        }

        if (!room.Members.Contains(AgentId.From(senderId))) {
            return OperationResult<TeamInfo?>.Fail($"发送者 {senderId} 不是团队成员");
        }

        var message = new TeamMessage {
            MessageId = GenerateMessageId(),
            TeamId = teamId,
            SenderId = senderId,
            Content = $"[广播] {content}",
            MessageType = messageType ?? "broadcast",
            Timestamp = _clock.GetUtcNow()
        };

        if (room.Messages.ContainsKey(message.MessageId)) {
            _logger?.LogDebug("Duplicate team message {MessageId} skipped in BroadcastMessageAsync", message.MessageId);
            return OperationResult<TeamInfo?>.Ok(room.Info);
        }

        room = room.TryAddMessage(message).State;
        room = TouchRoomActivity(teamId, room);

        await _messageDispatcher.PersistTeamMessageToMailboxAsync(teamId, message, cancellationToken).ConfigureAwait(false);

        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(room.Info);
    }

    private TeamId GenerateTeamId() {
        var counter = Interlocked.Increment(ref _teamCounter);
        return TeamId.From($"team_{counter:D4}_{_clock.GetUtcNow():yyyyMMddHHmmss}");
    }

    private MessageId GenerateMessageId() {
        var counter = Interlocked.Increment(ref _messageCounter);
        return MessageId.From($"msg_{counter:D6}_{_clock.GetUtcNow():yyyyMMddHHmmssfff}");
    }

    private void RecordTeamMetrics(string operation, bool isSuccess)
        => ToolTelemetryHelper.RecordToolCount(_telemetryService, "team.operation.count", operation, isSuccess, "Team operation count");

    /// <summary>
    /// 更新房间最后活动时间 — 返回新 room 并同步到 registry。
    /// </summary>
    private ChatRoomState TouchRoomActivity(TeamId teamId, ChatRoomState room) {
        var newRoom = room with { Info = room.Info with { LastActivityAt = _clock.GetUtcNow() } };
        _registry.UpdateRoom(teamId, newRoom);
        return newRoom;
    }

    /// <summary>
    /// 更新房间成员信息(成员列表+成员详情+最后活动时间) — 返回新 room 并同步到 registry。
    /// </summary>
    private ChatRoomState UpdateRoomMembers(TeamId teamId, ChatRoomState room) {
        var newRoom = room with {
            Info = room.Info with {
                Members = room.Members,
                MemberDetails = [.. room.MemberDetails.Values],
                LastActivityAt = _clock.GetUtcNow()
            }
        };
        _registry.UpdateRoom(teamId, newRoom);
        return newRoom;
    }

    /// <summary>
    /// 异步设置团队成员的活跃状态
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="agentId">智能体标识</param>
    /// <param name="isActive">是否活跃</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>设置结果（成功包含更新后的团队信息）</returns>
    public async Task<OperationResult<TeamInfo?>> SetMemberActiveAsync(
        TeamId teamId,
        AgentId agentId,
        bool isActive,
        CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<OperationResult<TeamInfo?>>();
        _actor.Tell(new SetMemberActiveCmd(teamId, agentId, isActive, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 设置成员模型画像 — DSG061 / ADR 0204。
    /// </summary>
    /// <param name="teamId">团队 ID</param>
    /// <param name="agentId">成员 ID</param>
    /// <param name="model">模型画像；null 表示清空并回落全局供应商</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>设置结果（成功包含更新后的团队信息）</returns>
    public async Task<OperationResult<TeamInfo?>> SetMemberModelAsync(
        TeamId teamId,
        AgentId agentId,
        ModelRef? model,
        CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<OperationResult<TeamInfo?>>();
        _actor.Tell(new SetMemberModelCmd(teamId, agentId, model, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<TeamInfo?>> SetMemberModelInternalAsync(
        TeamId teamId, AgentId agentId, ModelRef? model, CancellationToken cancellationToken) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<TeamInfo?>.Fail($"团队 {teamId} 不存在");
        }

        if (!room.MemberDetails.TryGetValue(agentId, out var existing)) {
            return OperationResult<TeamInfo?>.Fail($"代理 {agentId} 不是团队成员");
        }

        var newMemberDetails = room.MemberDetails.SetItem(agentId, existing with { Model = model });
        room = room with {
            MemberDetails = newMemberDetails,
            Info = room.Info with {
                MemberDetails = [.. newMemberDetails.Values],
                LastActivityAt = _clock.GetUtcNow()
            }
        };
        _registry.UpdateRoom(teamId, room);

        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(room.Info);
    }

    private async Task<OperationResult<TeamInfo?>> SetMemberActiveInternalAsync(
        TeamId teamId, AgentId agentId, bool isActive, CancellationToken cancellationToken) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<TeamInfo?>.Fail($"团队 {teamId} 不存在");
        }

        if (!room.MemberDetails.TryGetValue(agentId, out var existing)) {
            return OperationResult<TeamInfo?>.Fail($"代理 {agentId} 不是团队成员");
        }

        var newMemberDetails = room.MemberDetails.SetItem(agentId, existing with { IsActive = isActive });
        room = room with {
            MemberDetails = newMemberDetails,
            Info = room.Info with {
                MemberDetails = [.. newMemberDetails.Values],
                LastActivityAt = _clock.GetUtcNow()
            }
        };
        _registry.UpdateRoom(teamId, room);

        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(room.Info);
    }

    /// <summary>
    /// 异步获取团队允许的路径列表
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>允许路径只读列表</returns>
    public Task<IReadOnlyCollection<TeamAllowedPath>> GetTeamAllowedPathsAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return Task.FromResult<IReadOnlyCollection<TeamAllowedPath>>(Array.Empty<TeamAllowedPath>());
        }

        return Task.FromResult<IReadOnlyCollection<TeamAllowedPath>>((IReadOnlyCollection<TeamAllowedPath>)room.AllowedPaths.Values);
    }

    /// <summary>
    /// 异步向团队添加允许路径，已存在则更新访问级别
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="path">路径</param>
    /// <param name="accessLevel">访问级别（默认 Read）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>添加结果（成功包含更新后的团队信息）</returns>
    public async Task<OperationResult<TeamInfo?>> AddTeamAllowedPathAsync(
        TeamId teamId,
        string path,
        AccessLevel accessLevel = AccessLevel.Read,
        CancellationToken cancellationToken = default) {
        var reply = TcsFactory.Create<OperationResult<TeamInfo?>>();
        _actor.Tell(new AddAllowedPathCmd(teamId, path, accessLevel, reply));
        return await _actor.AskReplyAsync(reply, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<TeamInfo?>> AddAllowedPathInternalAsync(
        TeamId teamId, string path, AccessLevel accessLevel, CancellationToken cancellationToken) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<TeamInfo?>.Fail($"团队 {teamId} 不存在");
        }

        if (string.IsNullOrWhiteSpace(path)) {
            return OperationResult<TeamInfo?>.Fail("路径不能为空");
        }

        var newPaths = room.AllowedPaths.TryGetValue(path, out var existing)
            ? room.AllowedPaths.SetItem(path, existing with { AccessLevel = accessLevel })
            : room.AllowedPaths.Add(path, new TeamAllowedPath { Path = path, AccessLevel = accessLevel });

        room = room with {
            AllowedPaths = newPaths,
            Info = room.Info with {
                AllowedPaths = [.. newPaths.Values],
                LastActivityAt = _clock.GetUtcNow()
            }
        };
        _registry.UpdateRoom(teamId, room);

        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(room.Info);
    }

    /// <summary>
    /// 异步获取指定团队所有 Teammate 的状态 — 委托给 TeammateStatusBuilder
    /// </summary>
    /// <param name="teamId">团队标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>Teammate 状态只读列表</returns>
    public Task<IReadOnlyList<TeammateStatus>> GetTeammateStatusesAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default) {
        return _teammateStatusBuilder.GetTeammateStatusesAsync(teamId, cancellationToken);
    }

    /// <summary>
    /// 异步获取所有团队的所有 Teammate 状态 — 委托给 TeammateStatusBuilder
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>所有 Teammate 状态只读列表</returns>
    public Task<IReadOnlyList<TeammateStatus>> GetAllTeammateStatusesAsync(
        CancellationToken cancellationToken = default) {
        return _teammateStatusBuilder.GetAllTeammateStatusesAsync(cancellationToken);
    }

    /// <summary>
    /// 获取聊天室信息 — 委托给 ChatRoomViewBuilder
    /// </summary>
    public Task<ChatRoomInfo?> GetChatRoomInfoAsync(
        TeamId teamId,
        CancellationToken cancellationToken = default) {
        return _chatRoomViewBuilder.GetChatRoomInfoAsync(teamId, cancellationToken);
    }

    /// <summary>
    /// 撤回团队消息 — 对标 QQ 消息撤回（2 分钟内可撤回）— ADR 0109 决策11。
    /// </summary>
    public async Task<OperationResult<TeamInfo?>> RevokeMessageAsync(
        TeamId teamId,
        MessageId messageId,
        string revokerId,
        string? reason = null,
        CancellationToken cancellationToken = default) {
        if (!_registry.TryGetRoom(teamId, out var room)) {
            return OperationResult<TeamInfo?>.Fail($"团队 {teamId} 不存在");
        }

        if (!room.Messages.TryGetValue(messageId, out var originalMsg)) {
            return OperationResult<TeamInfo?>.Fail($"消息 {messageId} 不存在");
        }

        var isSender = originalMsg.SenderId == revokerId;
        var isAdmin = TeamMessageDispatcher.IsAdminOrOwner(AgentId.From(revokerId), room.MemberDetails, room.Info);
        if (!isSender && !isAdmin) {
            return OperationResult<TeamInfo?>.Fail($"撤回者 {revokerId} 无权限：仅发送者或管理员可撤回");
        }

        var revokeTimeLimit = FeatureFlagCatalog.GetTimeSpan("TeamManager.RevokeTimeLimitMs");
        if (!isAdmin && _clock.GetUtcNow() - originalMsg.Timestamp > revokeTimeLimit) {
            return OperationResult<TeamInfo?>.Fail("消息发送超过 2 分钟，非管理员无法撤回");
        }

        var revokedMsg = originalMsg with {
            Visibility = MessageVisibility.Hidden,
            RevokeReason = reason ?? "撤回",
        };
        room = room.ReplaceMessage(messageId, revokedMsg);

        var notice = SystemNoticeFactory.Create(SystemNoticeKind.MessageRevoked, teamId, revokerId);
        var noticeAdded = !room.Messages.ContainsKey(notice.MessageId);
        if (noticeAdded) {
            room = room.TryAddMessage(notice).State;
        }

        room = TouchRoomActivity(teamId, room);

        if (noticeAdded) {
            await _messageDispatcher.PersistTeamMessageToMailboxAsync(teamId, notice, cancellationToken).ConfigureAwait(false);
        }

        await SaveStateAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult<TeamInfo?>.Ok(room.Info);
    }

    /// <summary>异步释放资源 — await Actor 完全退出</summary>
    public override async ValueTask DisposeAsync() {
        await _loadTask.DisposeAsync().ConfigureAwait(false);
        await _actor.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 团队管理 Actor — 串行化所有写操作，消除显式锁 — TASK001
    /// <para>命令通过 Channel 投递，Consumer 单线程串行处理，天然无竞态。</para>
    /// </summary>
    private sealed class TeamActor : ActorBase<TeamCommand, Unit> {
        private readonly TeamManager _owner;
        private readonly ILogger<TeamManager>? _logger;

        /// <summary>
        /// 构造团队 Actor。
        /// </summary>
        /// <param name="owner">所属团队管理器。</param>
        /// <param name="logger">日志记录器，可选。</param>
        public TeamActor(TeamManager owner, ILogger<TeamManager>? logger) : base() {
            _owner = owner;
            _logger = logger;
        }

        /// <summary>Ask 模式等待回复 — 暴露 protected AskAwait 供 TeamManager 调用</summary>
        public async Task<T> AskReplyAsync<T>(TaskCompletionSource<T> tcs, CancellationToken ct = default)
            => await base.AskAwait(tcs, ct).ConfigureAwait(false);

        protected override void Handle(TeamCommand cmd, CancellationToken ct) { RegisterInFlight(HandleAsyncImpl(cmd, ct).AsTask()); }

        private async ValueTask HandleAsyncImpl(TeamCommand cmd, CancellationToken ct) {
            switch (cmd) {
                case AddMemberCmd(var teamId, var agentId, var reply):
                reply.SetResult(await _owner.AddMemberInternalAsync(teamId, agentId, ct).ConfigureAwait(false));
                break;
                case RemoveMemberCmd(var teamId, var agentId, var reply):
                reply.SetResult(await _owner.RemoveMemberInternalAsync(teamId, agentId, ct).ConfigureAwait(false));
                break;
                case SendMsgCmd(var teamId, var senderId, var content, var msgType, var reply):
                reply.SetResult(await _owner.SendMsgInternalAsync(teamId, senderId, content, msgType, ct).ConfigureAwait(false));
                break;
                case SendDirectMsgCmd(var targetId, var senderId, var content, var msgType, var reply):
                reply.SetResult(await _owner.SendDirectMsgInternalAsync(targetId, senderId, content, msgType, ct).ConfigureAwait(false));
                break;
                case GetMsgsCmd(var teamId, var limit, var reply):
                reply.SetResult(_owner.GetMsgsInternal(teamId, limit));
                break;
                case BroadcastMsgCmd(var teamId, var senderId, var content, var msgType, var reply):
                reply.SetResult(await _owner.BroadcastMsgInternalAsync(teamId, senderId, content, msgType, ct).ConfigureAwait(false));
                break;
                case SetMemberActiveCmd(var teamId, var agentId, var isActive, var reply):
                reply.SetResult(await _owner.SetMemberActiveInternalAsync(teamId, agentId, isActive, ct).ConfigureAwait(false));
                break;
                case SetMemberModelCmd(var teamId, var agentId, var model, var reply):
                reply.SetResult(await _owner.SetMemberModelInternalAsync(teamId, agentId, model, ct).ConfigureAwait(false));
                break;
                case SetSpeakingModeCmd(var teamId, var mode, var moderatorId, var reply):
                reply.SetResult(await _owner.SetSpeakingModeInternalAsync(teamId, mode, moderatorId, ct).ConfigureAwait(false));
                break;
                case UpdateBudgetCmd(var teamId, var budget, var offlineMemberIds, var reply):
                reply.SetResult(await _owner.UpdateBudgetInternalAsync(teamId, budget, offlineMemberIds, ct).ConfigureAwait(false));
                break;
                case AdvanceRoundCmd(var teamId, var waterlineThreshold, var reply):
                reply.SetResult(await _owner.AdvanceRoundInternalAsync(teamId, waterlineThreshold, ct).ConfigureAwait(false));
                break;
                case SubmitSpeechCmd(var teamId, var speakerId, var choice, var content, var reply):
                reply.SetResult(await _owner.SubmitSpeechInternalAsync(teamId, speakerId, choice, content, ct).ConfigureAwait(false));
                break;
                case AddAllowedPathCmd(var teamId, var path, var accessLevel, var reply):
                reply.SetResult(await _owner.AddAllowedPathInternalAsync(teamId, path, accessLevel, ct).ConfigureAwait(false));
                break;
            }
        }

        protected override void OnConsumerError(Exception ex)
            => _logger?.LogWarning(ex, "TeamActor 命令处理异常");
    }
}