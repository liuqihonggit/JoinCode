namespace Core.Context;

/// <summary>
/// 对话历史存储实现 — 管理按 SessionId 分桶的 AppendOnlyLog
/// <para>单一数据源: ImmutableHamT&lt;string, AppendOnlyLog&gt; _logs</para>
/// <para>线程安全: SwitchSession 可在外部线程调用，GetOrAddLog 使用 CAS 无锁并发;</para>
/// <para>Append/CompactInPlace/TrimLastTurn/TruncateTo 由 Actor Consumer 串行调用。</para>
/// <para>ADR 0167: 全部成员支持显式 sessionId（null = 当前指针）— 在途查询按出生时的会话代次读写，
/// /clear 换指针后不会把它搬去新代。</para>
/// </summary>
internal sealed class SessionStore : ISessionStore {
    /// <summary>保留的会话代次上限（TASK135 B3）— /clear 保守不回收旧桶（在途查询还要写），
    /// 靠这个上限防止长会话内存线性增长；按最近访问淘汰，在途查询每回合 GetLog 都会刷新访问时间。</summary>
    internal static readonly int MaxRetainedSessions = FeatureFlagCatalog.GetInt("SessionStore.MaxRetainedSessions"); // yaml默认 16

    private SessionId _sessionId;
    private ImmutableHamT<SessionId, AppendOnlyLog> _logs = ImmutableHamT<SessionId, AppendOnlyLog>.Empty;

    /// <summary>代次最近访问时间戳（Stopwatch tick）— 只用于淘汰排序，不参与数据语义。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<SessionId, long> _lastAccess = new();

    /// <summary>构造对话历史存储</summary>
    /// <param name="sessionId">初始会话标识</param>
    public SessionStore(SessionId sessionId) {
        _sessionId = sessionId;
    }

    private AppendOnlyLog GetOrAddLog(SessionId sessionId) {
        _lastAccess[sessionId] = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_logs.TryGetValue(sessionId, out var existing)) return existing;
        var newLog = new AppendOnlyLog();
        while (true) {
            var current = _logs;
            if (current.TryGetValue(sessionId, out existing)) return existing;
            var updated = current.Add(sessionId, newLog);
            if (Interlocked.CompareExchange(ref _logs, updated, current) == current) {
                // 新建代也要触发淘汰：否则「翻页产生新桶」的路径会让数量越界一格
                EvictExcessEpochs(sessionId);
                return newLog;
            }
        }
    }

    /// <summary>当前保留的代次数量（TASK135 B3 — 淘汰逻辑的可观测点）。</summary>
    internal int RetainedSessionCount => _logs.Count;

    /// <summary>显式 sessionId 解析 — null/空时用当前指针（ADR 0167）。</summary>
    private SessionId Resolve(SessionId? sessionId) =>
        sessionId is { IsEmpty: false } ? sessionId.Value : _sessionId;

    /// <inheritdoc />
    public int Count => CountOf(null);

    /// <inheritdoc />
    public AppendOnlyLog Log => GetLog(null);

    /// <inheritdoc />
    public IReadOnlyList<ApiMessage> ToMessages() => ToMessages(null);

    /// <inheritdoc />
    public void Append(ApiMessage message) => Append(message, null);

    /// <inheritdoc />
    public void CompactInPlace(IReadOnlyList<ApiMessage> messages) => CompactInPlace(messages, null);

    /// <inheritdoc />
    public int TrimLastTurn() => TrimLastTurn(null);

    /// <inheritdoc />
    public int TruncateTo(int index) => TruncateTo(index, null);

    /// <inheritdoc />
    public void SwitchSession(SessionId sessionId) {
        _sessionId = sessionId;
        EvictExcessEpochs(sessionId);
    }

    /// <summary>代次数量超过上限时，按最近访问时间淘汰最久未用的其它代（TASK135 B3）。
    /// 当前代与正在访问的代受保护；在途查询每回合都会 GetLog 刷新时间戳，正常情况下不会被选中。</summary>
    private void EvictExcessEpochs(SessionId protectedSessionId) {
        var snapshot = _logs;
        var excess = snapshot.Count - MaxRetainedSessions;
        if (excess <= 0) return;

        var current = _sessionId;
        var victims = snapshot
            .Where(kv => kv.Key != current && kv.Key != protectedSessionId)
            .OrderBy(kv => _lastAccess.TryGetValue(kv.Key, out var tick) ? tick : long.MinValue)
            .Take(excess)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var victim in victims) {
            ReleaseSession(victim);
        }
    }

    /// <inheritdoc />
    public int CountOf(SessionId? sessionId) => GetOrAddLog(Resolve(sessionId)).Count;

    /// <inheritdoc />
    public AppendOnlyLog GetLog(SessionId? sessionId) => GetOrAddLog(Resolve(sessionId));

    /// <inheritdoc />
    public IReadOnlyList<ApiMessage> ToMessages(SessionId? sessionId) => GetOrAddLog(Resolve(sessionId)).ToMessages();

    /// <inheritdoc />
    public void Append(ApiMessage message, SessionId? sessionId) => GetOrAddLog(Resolve(sessionId)).Append(message);

    /// <inheritdoc />
    public void CompactInPlace(IReadOnlyList<ApiMessage> messages, SessionId? sessionId) =>
        GetOrAddLog(Resolve(sessionId)).CompactInPlace(messages);

    /// <inheritdoc />
    public int TrimLastTurn(SessionId? sessionId) => GetOrAddLog(Resolve(sessionId)).TrimLastTurn();

    /// <inheritdoc />
    public int TruncateTo(int index, SessionId? sessionId) => GetOrAddLog(Resolve(sessionId)).TruncateTo(index);

    /// <inheritdoc />
    public bool ReleaseSession(SessionId sessionId) {
        if (sessionId.IsEmpty) return false;
        while (true) {
            var current = _logs;
            if (!current.TryGetValue(sessionId, out _)) return false;
            var updated = current.Remove(sessionId);
            if (Interlocked.CompareExchange(ref _logs, updated, current) == current) {
                _lastAccess.TryRemove(sessionId, out _);
                return true;
            }
        }
    }
}
