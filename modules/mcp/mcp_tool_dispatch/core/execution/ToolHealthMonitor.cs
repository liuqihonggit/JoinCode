namespace McpToolDispatch;

/// <summary>
/// 工具健康监控命令 — Actor 消息类型
/// </summary>
public interface IToolHealthCommand;

/// <summary>
/// 记录工具成功执行命令 — Actor 消息
/// </summary>
/// <param name="ToolName">工具名称</param>
/// <param name="Tcs">用于回传健康记录的任务完成源</param>
public sealed record RecordSuccessCmd(string ToolName, TaskCompletionSource<ToolHealthRecord> Tcs) : IToolHealthCommand;

/// <summary>
/// 记录工具执行失败命令 — Actor 消息
/// </summary>
/// <param name="ToolName">工具名称</param>
/// <param name="ErrorMessage">错误消息（可为空）</param>
/// <param name="Tcs">用于回传健康记录的任务完成源</param>
public sealed record RecordFailureCmd(string ToolName, string? ErrorMessage, TaskCompletionSource<ToolHealthRecord> Tcs) : IToolHealthCommand;

/// <summary>
/// 重置工具健康记录命令 — Actor 消息
/// </summary>
/// <param name="ToolName">工具名称</param>
/// <param name="Tcs">用于通知完成的重置任务完成源</param>
public sealed record ResetToolCmd(string ToolName, TaskCompletionSource Tcs) : IToolHealthCommand;

/// <summary>
/// 时间衰减周期命令 — Actor 消息，触发所有工具评分的时间衰减
/// </summary>
public sealed record DecayTickCmd : IToolHealthCommand;

/// <summary>
/// 主动加热工具命令 — Actor 消息，设置临时评分增量
/// </summary>
/// <param name="ToolName">工具名称</param>
/// <param name="BoostScore">临时评分增量</param>
/// <param name="Expiry">加热过期时间（UTC）</param>
/// <param name="Tcs">用于回传健康记录的任务完成源</param>
public sealed record BoostToolCmd(string ToolName, int BoostScore, DateTime Expiry, TaskCompletionSource<ToolHealthRecord> Tcs) : IToolHealthCommand;

/// <summary>
/// 批量加热冷工具命令 — Actor 消息，扫描评分低于阈值的工具并加热
/// </summary>
/// <param name="ColdThreshold">冷工具评分阈值</param>
/// <param name="BoostScore">临时评分增量</param>
/// <param name="Expiry">加热过期时间（UTC）</param>
/// <param name="Tcs">用于回传加热工具数量的任务完成源</param>
public sealed record HeatColdToolsCmd(int ColdThreshold, int BoostScore, DateTime Expiry, TaskCompletionSource<int> Tcs) : IToolHealthCommand;

/// <summary>
/// 记录工具转移命令 — Actor 消息，更新 fromTool 的转移频率映射
/// </summary>
/// <param name="FromTool">源工具名称</param>
/// <param name="ToTool">目标工具名称</param>
/// <param name="Tcs">用于通知完成的任务完成源</param>
public sealed record RecordTransitionCmd(string FromTool, string ToTool, TaskCompletionSource Tcs) : IToolHealthCommand;

/// <summary>
/// Flush 哨兵命令 — 排到邮箱末尾，处理到此命令时前面所有命令已处理完，TrySetResult 通知 FlushAsync 返回。
/// 消除 InputCount==0 竞态（Consumer 可能正在 Handle 最后一个命令，_records 还没更新）。
/// </summary>
/// <param name="Tcs">用于通知 FlushAsync 返回的任务完成源</param>
public sealed record FlushSentinelCmd(TaskCompletionSource Tcs) : IToolHealthCommand;

/// <summary>
/// 工具健康监控服务 — Actor 化：复合操作（RecordSuccess/RecordFailure/Decay）由 Consumer 串行处理，消除 AsyncLock。
/// <para>_records 保留 ConcurrentDictionary 供 GetEffectiveScore 等读多写少方法直接读取（最终一致性）。</para>
/// <para>_blacklistSnapshot/_penalties 保留 volatile 双变量切换。</para>
/// 设计原则：永远不禁用工具，连续失败只注入提示词提醒LLM换策略
/// </summary>
public sealed class ToolHealthMonitor : ActorBase<IToolHealthCommand, Unit>, IToolHealthMonitor, IDisposable {
    private readonly ToolHealthPolicy _policy = ToolHealthPolicy.Default;
    private readonly ILogger<ToolHealthMonitor>? _logger;
    private readonly IFileSystem _fs;
    private readonly ToolScoreConfig _config;
    internal ToolScoreConfig Config => _config;
    private volatile ImmutableHamT<string, ToolHealthRecord> _records = ImmutableHamT.Create<string, ToolHealthRecord>(StringComparer.OrdinalIgnoreCase);
    private readonly string _configPath;
    private readonly ActorTimers<IToolHealthCommand> _timers;
    private readonly FireAndForgetTask<Unit> _loadTask;
    private volatile BlacklistSnapshot _blacklistSnapshot;
    private volatile Dictionary<string, int> _penalties;
    private int _disposed;

    private sealed record BlacklistSnapshot {
        /// <summary>获取精确匹配黑名单集合。</summary>
        public required FrozenSet<string> Exact { get; init; }
        /// <summary>获取模式匹配黑名单集合。</summary>
        public required FrozenSet<string> Patterns { get; init; }
    }

    /// <summary>
    /// 构造工具健康监控器 — 加载持久化记录并启动每小时衰减定时器
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="config">可选评分配置，默认使用 <see cref="ToolScoreConfig"/> 默认值</param>
    /// <param name="blacklist">初始黑名单集合，可含通配符</param>
    /// <param name="penalties">初始降权配置字典</param>
    public ToolHealthMonitor(IFileSystem fs, ILogger<ToolHealthMonitor>? logger = null, ToolScoreConfig? config = null,
        HashSet<string>? blacklist = null, Dictionary<string, int>? penalties = null)
        : base() {
        _fs = fs;
        _logger = logger;
        _config = config ?? new ToolScoreConfig();
        var bl = blacklist ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _blacklistSnapshot = new BlacklistSnapshot {
            Exact = bl.Where(b => !b.Contains('*')).ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            Patterns = bl.Where(b => b.Contains('*')).ToFrozenSet(StringComparer.OrdinalIgnoreCase)
        };
        _penalties = penalties ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        _configPath = Path.Combine(
            JoinCode.Abstractions.Configuration.AppData.AppDataConstants.JccDirectory,
            "tool-health.json");
        _timers = new ActorTimers<IToolHealthCommand>(this);
        _timers.StartPeriodicTimer("decay", new DecayTickCmd(), FeatureFlagCatalog.GetTimeSpan("ToolHealthMonitor.IntervalMs"), FeatureFlagCatalog.GetTimeSpan("ToolHealthMonitor.Interval1Ms"));
        _loadTask = FireAndForgetTask<Unit>.FromExistingTask(LoadFromDiskAsync(), "ToolHealthMonitor init");
    }


    /// <summary>
    /// 热更新黑名单 — 双变量切换模式：构建新快照 → 原子替换引用
    /// </summary>
    public void UpdateBlacklist(HashSet<string> newBlacklist) {
        var snapshot = new BlacklistSnapshot {
            Exact = newBlacklist.Where(b => !b.Contains('*')).ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            Patterns = newBlacklist.Where(b => b.Contains('*')).ToFrozenSet(StringComparer.OrdinalIgnoreCase)
        };
        _blacklistSnapshot = snapshot;
        _logger?.LogInformation("黑名单已热更新: {Exact} 个精确匹配, {Pattern} 个通配符模式",
            snapshot.Exact.Count, snapshot.Patterns.Count);
    }

    /// <summary>
    /// 热更新降权配置 — 双变量切换模式：构建新字典 → 原子替换引用
    /// </summary>
    public void UpdatePenalties(Dictionary<string, int> newPenalties) {
        _penalties = new Dictionary<string, int>(newPenalties, StringComparer.OrdinalIgnoreCase);
        _logger?.LogInformation("降权配置已热更新: {Count} 条规则", newPenalties.Count);
    }

    /// <summary>
    /// 判断工具是否在黑名单中 — 支持精确匹配与通配符模式匹配
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <returns>命中黑名单返回 true，否则返回 false</returns>
    public bool IsBlacklisted(string toolName) {
        var snapshot = _blacklistSnapshot;
        if (snapshot.Exact.Contains(toolName)) return true;

        foreach (var pattern in snapshot.Patterns) {
            if (MatchesPattern(pattern, toolName)) return true;
        }

        return false;
    }

    /// <summary>
    /// 简单通配符匹配 — 支持 * 通配任意字符
    /// </summary>
    internal static bool MatchesPattern(string pattern, string toolName) {
        var parts = pattern.Split('*');
        if (parts.Length == 1) return string.Equals(parts[0], toolName, StringComparison.OrdinalIgnoreCase);

        if (!toolName.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase)) return false;
        if (!toolName.EndsWith(parts[^1], StringComparison.OrdinalIgnoreCase)) return false;

        var idx = parts[0].Length;
        for (var i = 1; i < parts.Length - 1; i++) {
            var pos = toolName.IndexOf(parts[i], idx, StringComparison.OrdinalIgnoreCase);
            if (pos < 0) return false;
            idx = pos + parts[i].Length;
        }

        return true;
    }

    /// <summary>
    /// 获取工具降权分值 — 精确匹配优先，其次通配符模式匹配
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <returns>降权分值，未命中返回 0</returns>
    public int GetPenalty(string toolName) {
        var penalties = _penalties;
        if (penalties.TryGetValue(toolName, out var penalty)) return penalty;

        foreach (var kvp in penalties) {
            if (kvp.Key.Contains('*') && MatchesPattern(kvp.Key, toolName))
                return kvp.Value;
        }

        return 0;
    }

    /// <summary>
    /// 获取工具有效评分 — 黑名单返回最低分，否则为独立评分加降权后钳制到配置范围
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <returns>有效评分值，范围 [<see cref="ToolScoreConfig.ScoreMin"/>, <see cref="ToolScoreConfig.ScoreMax"/>]</returns>
    public int GetEffectiveScore(string toolName) {
        if (IsBlacklisted(toolName)) return _config.ScoreMin;
        _records.TryGetValue(toolName, out var record);
        var baseScore = record?.Score ?? 0;
        var boost = record is { IsBoostActive: true } ? record.BoostScore : 0;
        return Math.Clamp(baseScore + boost + GetPenalty(toolName), _config.ScoreMin, _config.ScoreMax);
    }

    /// <summary>
    /// 异步记录工具成功执行 — fire-and-forget 语义：Tell 投递后立即返回当前快照，不阻塞调用方。
    /// <para>原 AskAwait 模式在 514 工具巡检时 Actor Consumer 串行处理 + SaveToDiskAsync 排队导致 10s 超时
    /// （ActorAskDeadlockException / TaskCanceledException）。统计记录不应阻塞主流程，改 fire-and-forget。</para>
    /// <para>返回当前快照（可能 stale，最终一致性 — Actor 后台处理 + 批量保存）。需同步等待用 <see cref="FlushAsync"/>。</para>
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="ct">取消令牌（fire-and-forget 模式下未使用，保留为签名兼容）</param>
    /// <returns>当前快照（stale 可能），非最新值</returns>
    public Task<ToolHealthRecord> RecordSuccessAsync(string toolName, CancellationToken ct = default) {
        Tell(new RecordSuccessCmd(toolName, TcsFactory.Create<ToolHealthRecord>()));
        return Task.FromResult(_records.GetValueOrDefault(toolName) ?? new ToolHealthRecord { ToolName = toolName });
    }

    /// <summary>
    /// 异步记录工具执行失败 — fire-and-forget 语义：Tell 投递后立即返回当前快照，不阻塞调用方。
    /// <para>对齐 <see cref="RecordSuccessAsync"/> 的 fire-and-forget 改造理由同上。</para>
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="errorMessage">错误消息（可为空）</param>
    /// <param name="ct">取消令牌（fire-and-forget 模式下未使用，保留为签名兼容）</param>
    /// <returns>当前快照（stale 可能），非最新值</returns>
    public Task<ToolHealthRecord> RecordFailureAsync(string toolName, string? errorMessage, CancellationToken ct = default) {
        Tell(new RecordFailureCmd(toolName, errorMessage, TcsFactory.Create<ToolHealthRecord>()));
        return Task.FromResult(_records.GetValueOrDefault(toolName) ?? new ToolHealthRecord { ToolName = toolName });
    }

    /// <summary>
    /// 记录工具转移 — fire-and-forget 语义：Tell 投递后立即返回，不阻塞调用方。
    /// <para>转移频率是统计行为，无需同步等待结果。原 AskAwait 模式在线程池饥饿时 10s 超时抛
    /// ActorAskDeadlockException 导致工具执行失败。</para>
    /// </summary>
    /// <param name="fromTool">源工具名称</param>
    /// <param name="toTool">目标工具名称</param>
    /// <param name="ct">取消令牌（fire-and-forget 模式下未使用，保留为签名兼容）</param>
    public Task RecordTransitionAsync(string fromTool, string toTool, CancellationToken ct = default) {
        Tell(new RecordTransitionCmd(fromTool, toTool, TcsFactory.Create()));
        return Task.CompletedTask;
    }

    /// <summary>
    /// 等待邮箱所有命令处理完 — 供测试在 fire-and-forget 记录后确保 Actor 处理完再断言。
    /// <para>投递 <see cref="FlushSentinelCmd"/> 哨兵到邮箱末尾，Actor 串行处理到哨兵时前面所有命令已处理完，
    /// TrySetResult 通知本方法返回。消除 InputCount==0 竞态（Consumer 可能正在 Handle 最后一个命令，_records 还没更新）。</para>
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public async Task FlushAsync(CancellationToken ct = default) {
        await _loadTask.Task.ConfigureAwait(false);
        var tcs = TcsFactory.Create();
        Tell(new FlushSentinelCmd(tcs));
        await AskAwait(tcs, ct).ConfigureAwait(false);
    }


    /// <summary>
    /// 异步获取单个工具的健康记录 — 直接读取并发字典，无 Actor 投递
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>工具健康记录，不存在则返回 null</returns>
    public Task<ToolHealthRecord?> GetRecordAsync(string toolName, CancellationToken ct = default) {
        _records.TryGetValue(toolName, out var record);
        return Task.FromResult(record);
    }

    /// <summary>
    /// 异步获取所有工具的健康记录快照 — 冻结字典保证调用方持有不可变视图
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>工具名到健康记录的只读字典</returns>
    public Task<IReadOnlyDictionary<string, ToolHealthRecord>> GetAllRecordsAsync(CancellationToken ct = default) {
        return Task.FromResult<IReadOnlyDictionary<string, ToolHealthRecord>>(_records.ToFrozenDictionary());
    }

    /// <summary>
    /// 异步重置指定工具的健康记录 — 评分归零、连续失败清零、重新启用
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步操作的任务</returns>
    public async Task ResetToolAsync(string toolName, CancellationToken ct = default) {
        var tcs = TcsFactory.Create();
        Tell(new ResetToolCmd(toolName, tcs));
        await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 主动加热指定工具 — 设置临时评分增量，ttl 过期后自动回落
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="boostScore">临时评分增量（正数）</param>
    /// <param name="ttl">加热有效期</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>更新后的工具健康记录</returns>
    public async Task<ToolHealthRecord> BoostToolAsync(string toolName, int boostScore, TimeSpan ttl, CancellationToken ct = default) {
        var tcs = TcsFactory.Create<ToolHealthRecord>();
        Tell(new BoostToolCmd(toolName, boostScore, DateTime.UtcNow + ttl, tcs));
        return await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 主动加热所有冷工具 — 扫描评分低于阈值的工具，批量设置临时评分增量
    /// </summary>
    /// <param name="coldThreshold">冷工具评分阈值（低于此值视为冷工具）</param>
    /// <param name="boostScore">临时评分增量</param>
    /// <param name="ttl">加热有效期（默认 1 小时）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>被加热的工具数量</returns>
    public async Task<int> HeatColdToolsAsync(int coldThreshold = -20, int boostScore = 30, TimeSpan? ttl = null, CancellationToken ct = default) {
        var actualTtl = ttl ?? FeatureFlagCatalog.GetTimeSpan("ToolHealthMonitor.DurationMs");
        var tcs = TcsFactory.Create<int>();
        Tell(new HeatColdToolsCmd(coldThreshold, boostScore, DateTime.UtcNow + actualTtl, tcs));
        return await AskAwait(tcs, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 处理工具健康命令，按命令类型更新健康记录。
    /// </summary>
    /// <param name="command">健康监控命令。</param>
    /// <param name="ct">取消令牌。</param>
    protected override void Handle(IToolHealthCommand command, CancellationToken ct) {
        switch (command) {
            case RecordSuccessCmd success: HandleRecordSuccess(success); break;
            case RecordFailureCmd failure: HandleRecordFailure(failure); break;
            case ResetToolCmd reset: HandleReset(reset); break;
            case DecayTickCmd: ApplyTimeDecay(); break;
            case BoostToolCmd boost: HandleBoost(boost); break;
            case HeatColdToolsCmd heat: HandleHeatCold(heat); break;
            case RecordTransitionCmd transition: HandleTransition(transition); break;
            case FlushSentinelCmd sentinel: sentinel.Tcs.TrySetResult(); break;
        }
    }

    private ToolHealthRecord ApplyTransition(ToolHealthRecord updated, ToolHealthEvent evt, string toolName) {
        if (!Enum.IsDefined(evt)) {
            Diag.WriteLine($"[TOOL-HEALTH] 非法事件 {evt} 被拒绝：{toolName} 保留原状态 {updated.State}");
            return updated;
        }
        var next = _policy.DeriveState(updated);
        if (next != updated.State) {
            _logger?.LogInformation("[ToolHealth] 工具 {ToolName} 状态迁移 {From} -> {To} (事件 {Event})", toolName, updated.State, next, evt);
            Diag.WriteLine($"[TOOL-HEALTH] {toolName}: {updated.State} -> {next} ({evt})");
        }
        return updated with { State = next };
    }

    private void HandleRecordSuccess(RecordSuccessCmd success) {
        var record = GetOrCreate(success.ToolName);
        var updated = ApplyTransition(record with {
            Score = Math.Clamp(record.Score + _config.SuccessDelta, _config.ScoreMin, _config.ScoreMax),
            SuccessCount = record.SuccessCount + 1,
            ConsecutiveFailures = 0,
            LastAdjusted = DateTime.UtcNow,
            LastErrorMessage = null,
        }, ToolHealthEvent.Success, success.ToolName);
        _records = _records.SetItem(success.ToolName, updated);
        RegisterInFlight(SaveToDiskAsync());
        success.Tcs.TrySetResult(updated);
    }

    private void HandleRecordFailure(RecordFailureCmd failure) {
        var record = GetOrCreate(failure.ToolName);
        var updated = ApplyTransition(record with {
            Score = Math.Clamp(record.Score + _config.FailDelta, _config.ScoreMin, _config.ScoreMax),
            FailCount = record.FailCount + 1,
            ConsecutiveFailures = record.ConsecutiveFailures + 1,
            LastAdjusted = DateTime.UtcNow,
            LastErrorMessage = failure.ErrorMessage,
        }, ToolHealthEvent.Failure, failure.ToolName);
        _records = _records.SetItem(failure.ToolName, updated);
        if (updated.ConsecutiveFailures >= _config.WarningThreshold) {
            _logger?.LogWarning("工具 {ToolName} 连续失败 {Count} 次，评分 {Score}，将在下次调用时注入提示词",
                failure.ToolName, updated.ConsecutiveFailures, updated.Score);
        }
        RegisterInFlight(SaveToDiskAsync());
        failure.Tcs.TrySetResult(updated);
    }

    private void HandleReset(ResetToolCmd reset) {
        if (_records.TryGetValue(reset.ToolName, out var record)) {
            _records = _records.SetItem(reset.ToolName, ApplyTransition(record with {
                Score = 0,
                ConsecutiveFailures = 0,
                IsEnabled = true,
                LastAdjusted = DateTime.UtcNow,
            }, ToolHealthEvent.Reset, reset.ToolName));
            RegisterInFlight(SaveToDiskAsync());
        }
        reset.Tcs.TrySetResult();
    }

    private void HandleBoost(BoostToolCmd boost) {
        var record = GetOrCreate(boost.ToolName);
        var updated = ApplyTransition(record with { BoostScore = boost.BoostScore, BoostExpiry = boost.Expiry }, ToolHealthEvent.Boost, boost.ToolName);
        _records = _records.SetItem(boost.ToolName, updated);
        _logger?.LogInformation("工具 {ToolName} 已主动加热 +{Boost}，过期时间 {Expiry:O}",
            boost.ToolName, boost.BoostScore, boost.Expiry);
        RegisterInFlight(SaveToDiskAsync());
        boost.Tcs.TrySetResult(updated);
    }

    private void HandleHeatCold(HeatColdToolsCmd heat) {
        var records = _records;
        var heatedCount = 0;
        foreach (var (toolName, record) in records) {
            if (record.Score >= heat.ColdThreshold) continue;
            if (record.IsBoostActive) continue;
            records = records.SetItem(toolName, ApplyTransition(record with { BoostScore = heat.BoostScore, BoostExpiry = heat.Expiry }, ToolHealthEvent.Boost, toolName));
            heatedCount++;
        }
        _records = records;
        if (heatedCount > 0) {
            _logger?.LogInformation("已主动加热 {Count} 个冷工具（评分 < {Threshold}），加热 +{Boost}，过期 {Expiry:O}",
                heatedCount, heat.ColdThreshold, heat.BoostScore, heat.Expiry);
            RegisterInFlight(SaveToDiskAsync());
        }
        heat.Tcs.TrySetResult(heatedCount);
    }

    private void HandleTransition(RecordTransitionCmd transition) {
        if (string.Equals(transition.FromTool, transition.ToTool, StringComparison.OrdinalIgnoreCase)) {
            transition.Tcs.TrySetResult();
            return;
        }
        var record = GetOrCreate(transition.FromTool);
        var freq = record.NextToolFrequency;
        var newCount = freq.TryGetValue(transition.ToTool, out var existingCount) ? existingCount + 1 : 1;
        var newFreq = freq.ToDictionary();
        newFreq[transition.ToTool] = newCount;
        _records = _records.SetItem(transition.FromTool, record with { NextToolFrequency = newFreq });
        RegisterInFlight(SaveToDiskAsync());
        transition.Tcs.TrySetResult();
    }

    /// <summary>
    /// 消费者异常回调，记录错误日志。
    /// </summary>
    /// <param name="ex">发生的异常。</param>
    protected override void OnConsumerError(Exception ex) {
        _logger?.LogError(ex, "[ToolHealthMonitor] 消费者异常");
    }

    private ToolHealthRecord GetOrCreate(string toolName) {
        var records = _records;
        if (records.TryGetValue(toolName, out var existing)) return existing;
        var newRecord = new ToolHealthRecord { ToolName = toolName };
        _records = records.SetItem(toolName, newRecord);
        return newRecord;
    }

    internal void SetRecordForTest(string toolName, ToolHealthRecord record) {
        _records = _records.SetItem(toolName, record);
    }

    internal void ApplyTimeDecay() {
        var now = DateTime.UtcNow;
        var records = _records;
        foreach (var (toolName, record) in records) {
            if (!record.IsEnabled) continue;

            var idleHours = (now - record.LastAdjusted).TotalHours;
            if (idleHours < 1) continue;

            var decay = (int)Math.Floor(idleHours * _config.DecayRatePerHour * _config.DecayRecoveryScore);
            if (record.Score < 0 && decay > 0) {
                records = records.SetItem(toolName, ApplyTransition(record with { Score = Math.Min(0, record.Score + decay) }, ToolHealthEvent.Decay, toolName));
            }
        }

        var expiryNow = DateTime.UtcNow;
        foreach (var (toolName, record) in records) {
            if (record.BoostExpiry is { } expiry && expiryNow >= expiry) {
                var expired = record with { BoostScore = 0, BoostExpiry = null };
                records = records.SetItem(toolName, ApplyTransition(expired, ToolHealthEvent.BoostExpired, toolName));
            }
        }

        _records = records;

        RegisterInFlight(SaveToDiskAsync());
    }

    private async Task LoadFromDiskAsync() {
        try {
            if (!_fs.FileExists(_configPath)) return;
            var json = await _fs.ReadAllText(_configPath).ConfigureAwait(false);
            var data = RelaxedJsonSerializer.Deserialize(json, ToolHealthJsonContext.Default.DictionaryStringToolHealthRecord);
            if (data is null) return;

            while (true) {
                var current = _records;
                var upgraded = data.ToDictionary(kv => kv.Key, kv => kv.Value with { State = _policy.DeriveState(kv.Value) }, StringComparer.OrdinalIgnoreCase);
                var updated = current.SetItems(upgraded);
                if (Interlocked.CompareExchange(ref _records, updated, current) == current) break;
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "加载工具健康记录失败，使用空记录");
        }
    }

    private async Task SaveToDiskAsync() {
        try {
            var dir = Path.GetDirectoryName(_configPath);
            if (dir is not null && !_fs.DirectoryExists(dir)) _fs.CreateDirectory(dir);
            var dict = _records.ToDictionary();
            var json = JsonSerializer.Serialize(dict, ToolHealthJsonContext.Default.DictionaryStringToolHealthRecord);
            await _fs.WriteAllText(_configPath, json).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "保存工具健康记录失败");
        }
    }

    /// <summary>
    /// 同步释放 — 释放衰减定时器。Actor 的异步释放由 <see cref="DisposeAsync"/> 负责。
    /// </summary>
    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _timers.CancelAll();
    }

    /// <summary>
    /// 异步释放资源 — 释放衰减定时器并停止 Actor(基类)。幂等，多次调用安全。
    /// </summary>
    /// <returns>表示异步释放操作的任务。</returns>
    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _timers.DisposeAsync().ConfigureAwait(false);
        await _loadTask.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }
}

[JsonSerializable(typeof(Dictionary<string, ToolHealthRecord>))]
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class ToolHealthJsonContext : JsonSerializerContext;