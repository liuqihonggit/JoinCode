namespace Core.Agents.Coordinator;

/// <summary>
/// 蜂群服务 — 独立于 GoalEngine/GoalState 的蜂群任务执行原语：主代理直接给出节点 DAG，
/// 服务做确定性校验、DAG 调度、终态汇总与独立持久化；内部单写者邮箱串行更新状态，无显式锁。
/// </summary>
public sealed partial class SwarmService : ISwarmService, IAsyncDisposable {
    private static readonly TimeSpan WaitPollDelay = FeatureFlagCatalog.GetTimeSpan("SwarmFormation.WaitPollMs");
    private readonly IAgentService _agentService;
    private readonly IFileSystem _fs;
    private readonly IAgentWaker? _waker;
    private readonly IAgentWorktreeManager? _worktreeManager;
    private readonly IWorktreeMergeService? _mergeService;
    private readonly IProcessService? _processService;
    private readonly ISubAgentStallMonitor? _stallMonitor;
    private readonly IDisposable? _stallSubscription;
    private readonly IClockService _clock;
    private readonly ILogger<SwarmService>? _logger;
    private readonly SwarmFormationOptions _options;
    private readonly Channel<SwarmCommand> _mailbox;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Task _consumerTask;
    private readonly Dictionary<SwarmId, SwarmRecord> _records = [];
    private readonly Dictionary<SwarmId, SwarmStateMachine> _stateMachines = [];
    private readonly Dictionary<AgentId, BeeRoute> _routes = [];
    private readonly Dictionary<AgentId, Task> _trackTasks = [];
    private readonly List<Task> _spawnTasks = [];
    private readonly List<Task> _deleteTasks = [];
    private readonly Dictionary<SwarmId, HashSet<long>> _waitCursors = [];
    private readonly HashSet<SessionId> _loadedSessions = [];
    private readonly Dictionary<SwarmId, (SwarmRecord Record, int NodeCount, Dictionary<string, SwarmBeeRecord> ById)> _nodeIndex = [];
    private readonly string _baseDir;
    private int _serial;

    /// <summary>构造蜂群服务 — 执行层、文件系统与可选唤醒器/工作树服务由宿主注入。</summary>
    public SwarmService(
        IAgentService agentService,
        IFileSystem fileSystem,
        IAgentWaker? waker = null,
        IAgentWorktreeManager? worktreeManager = null,
        IWorktreeMergeService? mergeService = null,
        IProcessService? processService = null,
        SwarmFormationOptions? options = null,
        ILogger<SwarmService>? logger = null,
        IClockService? clock = null,
        ISubAgentStallMonitor? stallMonitor = null) {
        _agentService = agentService ?? throw new ArgumentNullException(nameof(agentService));
        _fs = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _waker = waker;
        _worktreeManager = worktreeManager;
        _mergeService = mergeService;
        _processService = processService;
        _options = options ?? SwarmFormationOptionsCatalog.Load();
        _stallMonitor = stallMonitor;
        _logger = logger;
        _clock = clock ?? SystemClockService.Instance;
        _baseDir = AppDataConstants.Paths.SwarmStateDirectory;
        _mailbox = Channel.CreateBounded<SwarmCommand>(new BoundedChannelOptions(Math.Max(8, _options.CommandChannelCapacity)) {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });
        _consumerTask = ConsumeAsync();
        _stallSubscription = _stallMonitor?.SubscribeStalled(OnBeeStalledSignal);
    }

    /// <inheritdoc />
    public Task<SwarmSubmitResult> SubmitAsync(AtomicTaskSpec spec, SessionId sessionId, CancellationToken cancellationToken = default) =>
        SendAsync<SwarmSubmitResult>(new SubmitCmd(spec, sessionId), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<SwarmSubmitResult>> SubmitBatchAsync(IReadOnlyList<AtomicTaskSpec> specs, SessionId sessionId, CancellationToken cancellationToken = default) =>
        SendAsync<IReadOnlyList<SwarmSubmitResult>>(new SubmitBatchCmd(specs, sessionId), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<SwarmRecord>> ListAsync(SessionId? sessionId = null, CancellationToken cancellationToken = default) =>
        SendAsync<IReadOnlyList<SwarmRecord>>(new ListCmd(sessionId), cancellationToken);

    /// <inheritdoc />
    public Task<SwarmRecord?> GetAsync(SwarmId swarmId, CancellationToken cancellationToken = default) =>
        SendNullableAsync<SwarmRecord>(new GetCmd(swarmId), cancellationToken);

    /// <inheritdoc />
    public async Task<SwarmWaitResult> WaitAsync(SessionId sessionId, IReadOnlyList<SwarmId>? swarmIds = null, int timeoutMs = 0, CancellationToken cancellationToken = default, BeeNodeId? beeNodeId = null) {
        var boundedMs = Math.Clamp(timeoutMs, 0, 30000);
        var deadline = _clock.GetUtcNow().AddMilliseconds(boundedMs);
        while (true) {
            var result = await SendAsync<SwarmWaitResult>(new WaitQueryCmd(sessionId, swarmIds, beeNodeId), cancellationToken).ConfigureAwait(false);
            if (result.Events.Count > 0 || !result.Pending || boundedMs == 0 || _clock.GetUtcNow() >= deadline)
                return result;
            await Task.Delay(WaitPollDelay, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public Task<bool> DeleteAsync(SwarmId swarmId, CancellationToken cancellationToken = default) =>
        SendAsync<bool>(new DeleteCmd(swarmId), cancellationToken);

    /// <inheritdoc />
    public Task<SwarmControlResult> ControlAsync(SwarmId swarmId, SwarmControlRequest request, CancellationToken cancellationToken = default) =>
        SendAsync<SwarmControlResult>(new ControlCmd(swarmId, request), cancellationToken);

    /// <inheritdoc />
    public Task<int> RehydrateAsync(SessionId sessionId, CancellationToken cancellationToken = default) =>
        SendAsync<int>(new RehydrateCmd(sessionId), cancellationToken);

    /// <summary>停止邮箱、取消等待任务并释放资源。</summary>
    public async ValueTask DisposeAsync() {
        if (_disposeCts.IsCancellationRequested) return;
        _stallSubscription?.Dispose();
        await _disposeCts.CancelAsync().ConfigureAwait(false);
        _mailbox.Writer.TryComplete();
        try {
            await _consumerTask.ConfigureAwait(false);
        } catch (OperationCanceledException) {
        }
        PruneCompletedBackgroundTasks();
        var pending = _trackTasks.Values.Concat(_spawnTasks).Concat(_deleteTasks).Where(t => !t.IsCompleted).ToArray();
        if (pending.Length > 0) {
            try {
                await Task.WhenAll(pending).ConfigureAwait(false);
            } catch (OperationCanceledException) {
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[SWARM:DISPOSE] 等待后台任务收尾失败");
            }
        }
        _disposeCts.Dispose();
    }

    private async Task<T> SendAsync<T>(SwarmCommand command, CancellationToken cancellationToken) {
        await _mailbox.Writer.WriteAsync(command, cancellationToken).ConfigureAwait(false);
        var reply = await command.Reply.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (reply is T typed) return typed;
        throw new InvalidOperationException($"蜂群邮箱返回了意外的结果类型: {reply?.GetType().Name ?? "null"}");
    }

    private async Task<T?> SendNullableAsync<T>(SwarmCommand command, CancellationToken cancellationToken) where T : class {
        await _mailbox.Writer.WriteAsync(command, cancellationToken).ConfigureAwait(false);
        var reply = await command.Reply.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (reply is null) return null;
        return reply as T ?? throw new InvalidOperationException($"蜂群邮箱返回了意外的结果类型: {reply.GetType().Name}");
    }

    /// <summary>经显式状态机校验后更新蜂群生命周期状态（仅邮箱单写者调用）。</summary>
    private void TransitionState(SwarmRecord record, SwarmLifecycleState target) {
        if (record.State == target) return;
        if (!_stateMachines.TryGetValue(record.SwarmId, out var machine)) {
            machine = new SwarmStateMachine(record.State, _clock);
            _stateMachines[record.SwarmId] = machine;
        }
        machine.TransitionTo(target);
        record.State = target;
    }

    /// <summary>按 NodeId 查节点（O(1)）；索引每蜂群缓存一次，节点集合增长（替换追加新节点）时惰性重建。</summary>
    private SwarmBeeRecord? FindNode(SwarmRecord record, string nodeId) {
        if (!_nodeIndex.TryGetValue(record.SwarmId, out var entry)
            || !ReferenceEquals(entry.Record, record)
            || entry.NodeCount != record.Nodes.Count) {
            var byId = new Dictionary<string, SwarmBeeRecord>(record.Nodes.Count, StringComparer.Ordinal);
            foreach (var n in record.Nodes) byId[n.NodeId.Value] = n;
            _nodeIndex[record.SwarmId] = (record, record.Nodes.Count, byId);
            return byId.GetValueOrDefault(nodeId);
        }
        return entry.ById.TryGetValue(nodeId, out var node) ? node : null;
    }

    /// <summary>邮箱单写者收敛已完成的后台 spawn/delete 任务，避免长跑会话列表只增不减。</summary>
    private void PruneCompletedBackgroundTasks() {
        _spawnTasks.RemoveAll(t => t.IsCompleted);
        _deleteTasks.RemoveAll(t => t.IsCompleted);
    }

    private async Task ConsumeAsync() {
        await foreach (var command in _mailbox.Reader.ReadAllAsync().ConfigureAwait(false)) {
            try {
                var reply = await HandleCommandAsync(command).ConfigureAwait(false);
                PruneCompletedBackgroundTasks();
                command.Reply.TrySetResult(reply);
            } catch (OperationCanceledException) when (_disposeCts.IsCancellationRequested) {
                command.Reply.TrySetCanceled();
            } catch (Exception ex) {
                _logger?.LogError(ex, "[SWARM:ERROR] 邮箱命令处理失败: {Command}", command.GetType().Name);
                await CascadeCancelOnFaultAsync(command, ex).ConfigureAwait(false);
                command.Reply.TrySetException(ex);
            }
        }
    }
}