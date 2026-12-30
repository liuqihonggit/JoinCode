
namespace Core.Planning;

/// <summary>
/// 计划历史 Actor 命令类型 — 串行化 _planHistory 访问，消除显式锁 — TASK001
/// </summary>
public abstract record PlanModeCommand;

/// <summary>退出计划模式 — 锁内部分（_planHistory.Add）走 Actor 串行化</summary>
public sealed record ExitPlanModeCmd(
    PlanState Plan,
    TaskCompletionSource Reply) : PlanModeCommand;

/// <summary>获取计划历史 — 对应 GetPlanHistoryAsync</summary>
public sealed record GetPlanHistoryCmd(
    int Limit,
    TaskCompletionSource<List<PlanState>> Reply) : PlanModeCommand;

/// <summary>
/// 计划模式管理器实现
/// </summary>
public sealed partial class PlanModeManager : IPlanModeManager, IAsyncDisposable {
    private ImmutableHamT<string, PlanState> _plans = ImmutableHamT<string, PlanState>.Empty;
    private readonly List<PlanState> _planHistory = new();
    private readonly PlanHistoryActor _actor;
    private readonly ITelemetryService? _telemetryService;
    private readonly IToolPermissionManager? _permissionManager;
    private readonly ITeammateMailboxService? _mailboxService;
    private readonly IFileSystem _fs;
    private readonly IClockService _clock;
    private readonly ILogger<PlanModeManager>? _logger;
    private readonly ISubAgentContextAccessor _subAgentContextAccessor;
    private readonly PlanFileStore _fileStore;
    private int _planCounter;
    private int _disposed;
    private static int _sessionSlugSequence;

    private readonly SessionPlanState _fallbackState = new();
    private const string PlanStateKey = "plan_state";

    private SessionPlanState CurrentSessionState() {
        var sessionId = SessionContext.Current;
        if (sessionId is null) return _fallbackState;
        var scope = SessionRouter.GetOrCreateScope(sessionId.Value);
        var state = scope.Cache.Get<SessionPlanState>(PlanStateKey);
        if (state is null) {
            state = new SessionPlanState();
            _ = scope.Cache.SetAsync(PlanStateKey, state);
        }
        return state;
    }

    private sealed class SessionPlanState {
        /// <summary>获取或设置当前会话 slug</summary>
        public string? CurrentSessionSlug { get; set; }
        /// <summary>获取或设置进入计划模式前的权限模式</summary>
        public PermissionMode? PrePlanMode { get; set; }
        /// <summary>获取或设置已剥离的危险权限规则数</summary>
        public int StrippedRuleCount { get; set; }
        /// <summary>获取或设置本次会话是否已退出过计划模式</summary>
        public bool HasExitedPlanMode { get; set; }
        /// <summary>获取或设置退出计划模式后是否需要发送一次性通知</summary>
        public bool NeedsPlanModeExitAttachment { get; set; }
        /// <summary>获取或设置当前计划标识</summary>
        public PlanId? CurrentPlanId { get; set; }
    }

    /// <summary>
    /// 待审批请求的等待字典 — 对齐 TS awaitingLeaderApproval
    /// key: requestId, value: TaskCompletionSource（审批响应到达时 SetResult）
    /// </summary>
    private ImmutableHamT<RequestId, TaskCompletionSource<PlanApprovalResponseMessage>> _pendingApprovals = ImmutableHamT<RequestId, TaskCompletionSource<PlanApprovalResponseMessage>>.Empty;

    /// <summary>
    /// 初始化计划模式管理器
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="clock">时钟服务</param>
    /// <param name="telemetryService">遥测服务（可选）</param>
    /// <param name="permissionManager">权限管理器（可选，用于进入/退出 Plan 模式时切换权限）</param>
    /// <param name="mailboxService">队友邮箱服务（可选，用于 teammate 审批流程）</param>
    /// <param name="subAgentContextAccessor">子 Agent 上下文访问器（可选）</param>
    /// <param name="logger">日志记录器（可选）</param>
    public PlanModeManager(IFileSystem fs, IClockService clock, ITelemetryService? telemetryService = null, IToolPermissionManager? permissionManager = null, ITeammateMailboxService? mailboxService = null, ISubAgentContextAccessor? subAgentContextAccessor = null, ILogger<PlanModeManager>? logger = null) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));

        _telemetryService = telemetryService;
        _permissionManager = permissionManager;
        _mailboxService = mailboxService;
        _subAgentContextAccessor = subAgentContextAccessor ?? new SubAgentContextAccessor();
        _logger = logger;
        _fileStore = new PlanFileStore(fs, clock, logger);
        _actor = new PlanHistoryActor(this, logger);
    }

    /// <summary>
    /// 当前是否处于计划模式
    /// </summary>
    public bool IsInPlanMode => CurrentPlanId != null && _plans.TryGetValue(CurrentPlanId.GetValueOrDefault().Value, out var plan) && plan.IsInPlanMode;

    /// <summary>
    /// 当前计划ID
    /// </summary>
    public PlanId? CurrentPlanId {
        get => CurrentSessionState().CurrentPlanId;
        private set => CurrentSessionState().CurrentPlanId = value;
    }

    /// <summary>
    /// 对齐 TS hasExitedPlanModeInSession: 本次会话是否退出过plan模式
    /// 用于检测重入plan模式时提供引导
    /// </summary>
    public bool HasExitedPlanMode => CurrentSessionState().HasExitedPlanMode;

    /// <summary>
    /// 对齐 TS needsPlanModeExitAttachment: 退出plan后是否需要发送一次性通知
    /// 消费方读取后应调用 ClearPlanModeExitAttachment() 清除标志
    /// </summary>
    public bool NeedsPlanModeExitAttachment => CurrentSessionState().NeedsPlanModeExitAttachment;

    /// <summary>
    /// 对齐 TS setNeedsPlanModeExitAttachment(false): 清除退出通知标志
    /// 消费方发送完plan_mode_exit通知后调用
    /// </summary>
    public void ClearPlanModeExitAttachment() => CurrentSessionState().NeedsPlanModeExitAttachment = false;

    /// <summary>
    /// 对齐 TS setHasExitedPlanMode(false): 清除已退出plan标志
    /// 消费方发送完plan_mode_reentry引导后调用
    /// </summary>
    public void ClearHasExitedPlanMode() => CurrentSessionState().HasExitedPlanMode = false;


    /// <summary>
    /// 计划历史 Actor — 串行化 _planHistory 访问，消除显式锁 — TASK001
    /// <para>命令通过 Channel 投递，Consumer 单线程串行处理，天然无竞态。</para>
    /// </summary>
    private sealed class PlanHistoryActor : ActorBase<PlanModeCommand, Unit> {
        private readonly PlanModeManager _owner;
        private readonly ILogger<PlanModeManager>? _logger;

        /// <summary>
        /// 初始化计划历史 Actor
        /// </summary>
        /// <param name="owner">所属计划模式管理器</param>
        /// <param name="logger">日志记录器（可选）</param>
        public PlanHistoryActor(PlanModeManager owner, ILogger<PlanModeManager>? logger) : base() {
            _owner = owner;
            _logger = logger;
        }

        /// <summary>Ask 模式等待回复 — 暴露 protected AskAwait 供 PlanModeManager 调用</summary>
        public async Task<T> AskReplyAsync<T>(TaskCompletionSource<T> tcs, CancellationToken ct = default)
            => await base.AskAwait(tcs, ct).ConfigureAwait(false);

        /// <summary>Ask 模式等待回复（无返回值） — 暴露 protected AskAwait 供 PlanModeManager 调用</summary>
        public async Task AskReplyAsync(TaskCompletionSource tcs, CancellationToken ct = default)
            => await base.AskAwait(tcs, ct).ConfigureAwait(false);

        protected override void Handle(PlanModeCommand cmd, CancellationToken ct) {
            try {
                switch (cmd) {
                    case ExitPlanModeCmd(var plan, var reply):
                    _owner._planHistory.Add(plan);
                    reply.SetResult();
                    break;
                    case GetPlanHistoryCmd(var limit, var reply):
                    reply.SetResult(_owner._planHistory.AsEnumerable().Reverse().Take(limit).ToList());
                    break;
                }
            } catch (OperationCanceledException) { throw; } catch (Exception ex) {
                _logger?.LogWarning(ex, "PlanHistoryActor 命令处理异常");
                switch (cmd) {
                    case ExitPlanModeCmd(_, var reply): reply.SetException(ex); break;
                    case GetPlanHistoryCmd(_, var reply): reply.SetException(ex); break;
                }
            }
        }
    }
}