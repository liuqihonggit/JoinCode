namespace Core.Agents.Coordinator;

/// <summary>
/// 团队注册表 — 成对管理团队房间(ChatRoomState)与 agent→team 映射，
/// 提供按 teamId / agentId / sessionId / teamName 的查询入口。
/// <para>唯一数据源 _rooms(ImmutableDictionary) + 2 个冗余查询索引 _bySessionId/_byTeamName(O(1)查询),写入时同步更新,读取时验证一致性。</para>
/// <para>TryRemoveRoom 内聚清理 agent 映射 + 冗余索引,保证一致性,调用方无需手动清理。</para>
/// </summary>
internal sealed class TeamRegistry {
    private ImmutableHamT<TeamId, ChatRoomState> _rooms = ImmutableHamT<TeamId, ChatRoomState>.Empty;
    private ImmutableHamT<AgentId, TeamId> _agentToTeam = ImmutableHamT<AgentId, TeamId>.Empty;
    private ImmutableHamT<string, TeamId> _bySessionId = ImmutableHamT<string, TeamId>.Empty;
    private ImmutableHamT<string, TeamId> _byTeamName = ImmutableHamT<string, TeamId>.Empty;

    /// <summary>
    /// 所有团队房间的快照拷贝 — 用于遍历查询。
    /// </summary>
    public ChatRoomState[] GetAllRooms() => _rooms.Values.ToArray();

    /// <summary>
    /// 已注册团队数量。
    /// </summary>
    public int Count => _rooms.Count;

    /// <summary>
    /// 团队房间快照 — 用于持久化序列化。返回不可变引用,无需拷贝。
    /// </summary>
    public IReadOnlyDictionary<TeamId, ChatRoomState> SnapshotRooms()
        => _rooms;

    /// <summary>
    /// agent→team 映射快照 — 用于持久化序列化。返回不可变引用,无需拷贝。
    /// </summary>
    public IReadOnlyDictionary<AgentId, TeamId> SnapshotAgentToTeam()
        => _agentToTeam;

    /// <summary>
    /// 查找指定团队房间。
    /// </summary>

    public bool TryGetRoom(TeamId teamId, [NotNullWhen(true)] out ChatRoomState? room)
        => _rooms.TryGetValue(teamId, out room);

    /// <summary>
    /// 查找 agent 所属的 teamId。
    /// </summary>
    public bool TryGetTeamIdForAgent(AgentId agentId, [MaybeNullWhen(false)] out TeamId teamId)
        => _agentToTeam.TryGetValue(agentId, out teamId);

    /// <summary>
    /// 更新团队房间内容（不更新 sessionId/teamName 索引，因为这两个字段不变）— 原子 SetItem。
    /// <para>用于修改房间内部状态（加消息/改成员/改路径等），比 AddRoom 轻量（跳过索引更新）。</para>
    /// </summary>
    public void UpdateRoom(TeamId teamId, ChatRoomState room)
        => ImmutableInterlocked.Update(ref _rooms, static (dict, arg) => dict.SetItem(arg.teamId, arg.room), (teamId, room));

    /// <summary>
    /// 添加或覆盖团队房间 — 原子 SetItem,同步更新冗余查询索引。
    /// </summary>
    public void AddRoom(TeamId teamId, ChatRoomState room) {
        var oldRoom = _rooms.TryGetValue(teamId, out var existing) ? existing : null;

        ImmutableInterlocked.Update(ref _rooms, static (dict, arg) => dict.SetItem(arg.teamId, arg.room), (teamId, room));

        if (oldRoom is not null && oldRoom.SessionId is not null && oldRoom.SessionId != room.SessionId)
            ImmutableInterlocked.Update(ref _bySessionId, static (dict, oldSid) => dict.Remove(oldSid), oldRoom.SessionId);
        if (room.SessionId is not null)
            ImmutableInterlocked.Update(ref _bySessionId, static (dict, arg) => dict.SetItem(arg.sid, arg.teamId), (sid: room.SessionId, teamId));

        var oldNameKey = oldRoom?.Info.TeamName.ToLowerInvariant();
        var newNameKey = room.Info.TeamName.ToLowerInvariant();
        if (oldNameKey is not null && oldNameKey != newNameKey)
            ImmutableInterlocked.Update(ref _byTeamName, static (dict, oldKey) => dict.Remove(oldKey), oldNameKey);
        if (newNameKey is not null)
            ImmutableInterlocked.Update(ref _byTeamName, static (dict, arg) => dict.SetItem(arg.nameKey, arg.teamId), (nameKey: newNameKey, teamId));
    }

    /// <summary>
    /// 移除团队房间,同时清理 agent 映射 + 冗余查询索引,保证无孤儿映射。
    /// </summary>
    public bool TryRemoveRoom(TeamId teamId, [MaybeNullWhen(false)] out ChatRoomState removedRoom) {
        var snapshot = _rooms;
        if (!snapshot.TryGetValue(teamId, out removedRoom)) return false;
        ImmutableInterlocked.Update(ref _rooms, static (dict, id) => dict.Remove(id), teamId);
        if (removedRoom.SessionId is not null)
            ImmutableInterlocked.Update(ref _bySessionId, static (dict, sid) => dict.Remove(sid), removedRoom.SessionId);
        var nameKey = removedRoom.Info.TeamName.ToLowerInvariant();
        if (nameKey is not null)
            ImmutableInterlocked.Update(ref _byTeamName, static (dict, nk) => dict.Remove(nk), nameKey);
        foreach (var member in removedRoom.Members) {
            ImmutableInterlocked.Update(ref _agentToTeam, static (dict, m) => dict.Remove(m), member);
        }
        return true;
    }

    /// <summary>
    /// 注册 agent→team 映射。
    /// </summary>
    public void RegisterAgentToTeam(AgentId agentId, TeamId teamId)
        => ImmutableInterlocked.Update(ref _agentToTeam, static (dict, arg) => dict.SetItem(arg.agentId, arg.teamId), (agentId, teamId));

    /// <summary>
    /// 注销 agent→team 映射。
    /// </summary>
    public bool UnregisterAgentFromTeam(AgentId agentId) {
        var existed = _agentToTeam.ContainsKey(agentId);
        if (existed) ImmutableInterlocked.Update(ref _agentToTeam, static (dict, id) => dict.Remove(id), agentId);
        return existed;
    }

    /// <summary>
    /// 按 sessionId 查找团队房间 — O(1) 冗余索引查找 + 一致性验证。
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="room">命中的团队房间</param>
    /// <returns>找到返回 true</returns>
    public bool TryGetRoomBySessionId(string sessionId, [NotNullWhen(true)] out ChatRoomState? room) {
        if (_bySessionId.TryGetValue(sessionId, out var teamId)
            && _rooms.TryGetValue(teamId, out var found)
            && found.SessionId == sessionId) {
            room = found;
            return true;
        }
        room = null;
        return false;
    }

    /// <summary>
    /// 按团队名称查找团队信息 — O(1) 冗余索引查找(忽略大小写)。
    /// </summary>
    /// <param name="teamName">团队名称</param>
    /// <param name="info">命中的团队信息</param>
    /// <returns>找到返回 true</returns>
    public bool TryGetTeamByName(string teamName, [NotNullWhen(true)] out TeamInfo? info) {
        var nameKey = teamName.ToLowerInvariant();
        if (_byTeamName.TryGetValue(nameKey, out var teamId)
            && _rooms.TryGetValue(teamId, out var room)) {
            info = room.Info;
            return true;
        }
        info = null;
        return false;
    }
}
