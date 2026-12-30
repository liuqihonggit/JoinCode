namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 托管的工具调用终态（ADR 0173 P5b）。
/// <para><see cref="Running"/> 是唯一非终态；其余四种都表示不会再有新结果，区别只在"为什么停"：</para>
/// </summary>
public enum ToolTaskStatus {
    /// <summary>仍在执行。</summary>
    Running,

    /// <summary>正常返回。</summary>
    Completed,

    /// <summary>抛出异常（错误结果已收进 <see cref="ToolTaskSnapshot.Result"/>）。</summary>
    Failed,

    /// <summary>被主动取消（tool_task_cancel / 会话收尾）。</summary>
    Cancelled,

    /// <summary>宿主退出导致无人接收结果 — 与 0172「用户关闭回灌」同口径。</summary>
    Abandoned
}

/// <summary>
/// 启动一次托管调用所需的上下文。
/// </summary>
/// <param name="ToolName">工具名，用于回灌文本与列表展示。</param>
/// <param name="GroupId">工具所属组，用于按执行位统计。</param>
/// <param name="SessionId">目标会话；null 表示无会话归属（独立宿主/CLI 直调），完成后不回灌。</param>
/// <param name="Subject">等待对象的人读主题（如 <c>等 CI PR#738</c>）；null 表示未提取，展示回退工具名。</param>
/// <param name="WaitKey">等待对象的机读键；同一目标的多路等待共享同一键，null 表示不参与分组。</param>
/// <param name="Lifecycle">调用生命周期状态机；null 时由宿主新建并直接进入 <c>Offloaded</c>（ADR 0220）。</param>
/// <param name="ProgressSink">工具进度汇点；宿主把执行体进度写入任务快照，看门狗按最后进度判断是否停滞。</param>
/// <param name="Retry">本次调用的重试覆盖（DSG066 工具调用协议 v1：<c>_retry</c> / <c>_retry_max_attempts</c>）；null 表示沿用工具声明与参数默认。</param>
/// <param name="OwnerAgentId">派发该任务的 Agent 标识（DSG069）；null 表示未知/独立宿主，按会话收口。</param>
/// <param name="Bot">派发该任务的 bot 类型（DSG069，如 code/explore/plan/coordinator）；null 表示未知。</param>
public sealed record ToolTaskStartOptions(
    string ToolName, string GroupId, SessionId? SessionId, string? Subject = null, string? WaitKey = null,
    ToolCallLifecycle? Lifecycle = null, ToolTaskProgressSink? ProgressSink = null,
    ToolRetryOverride? Retry = null, AgentId? OwnerAgentId = null, string? Bot = null);

/// <summary>
/// 工具进度汇点 — 执行体通过网关回调写入，宿主把它投影到任务快照；
/// 用 Volatile 读写，避免进度上报与看门狗读取互相等待。
/// </summary>
public sealed class ToolTaskProgressSink {
    private Action<ToolProgressData>? _handler;

    /// <summary>绑定宿主条目；重复绑定以后写者为准。</summary>
    /// <param name="handler">进度处理函数。</param>
    public void Attach(Action<ToolProgressData> handler) => Volatile.Write(ref _handler, handler);

    /// <summary>上报一条进度；未绑定宿主时静默丢弃。</summary>
    /// <param name="progress">工具进度。</param>
    public void Report(ToolProgressData progress) => Volatile.Read(ref _handler)?.Invoke(progress);
}

/// <summary>
/// 托管调用的句柄：<see cref="TaskId"/> 给模型/用户看，<see cref="Completion"/> 给调用方决定"等不等"。
/// </summary>
/// <param name="TaskId">形如 <c>tooltask-xxxxxxxx</c> 的句柄。</param>
/// <param name="Completion">任务的完成信号；不等待也不会丢失结果（宿主已记录终态）。</param>
public sealed record ToolTaskHandle(TaskId TaskId, Task<ToolResult> Completion);

/// <summary>
/// 某个托管调用在某一刻的快照 — 列表与详情都用它，避免暴露内部可变状态。
/// </summary>
public sealed record ToolTaskSnapshot(
    TaskId TaskId,
    string ToolName,
    string GroupId,
    SessionId? SessionId,
    DateTimeOffset StartedAt,
    ToolTaskStatus Status,
    TimeSpan Elapsed,
    ToolResult? Result,
    string? Error) {
    /// <summary>
    /// 其中系统睡眠/挂起时长（ADR 0177 — 仅展示用，不计入 <see cref="Elapsed"/> 的活跃耗时）
    /// <para>空值（零）表示宿主未接入活跃时钟或本次没有检测到睡眠。</para>
    /// </summary>
    public TimeSpan Suspended { get; init; }

    /// <summary>
    /// 等待对象的人读主题（DSG058）— 摘要/列表/完成回执统一用它回答"在等什么"。
    /// <para>空值表示启动时未提取；展示层回退 <see cref="ToolName"/>。</para>
    /// </summary>
    public string? Subject { get; init; }

    /// <summary>
    /// 等待对象的机读键（DSG058）— 同一目标的多路等待共享同一键；空值表示不参与跨来源分组。
    /// </summary>
    public string? WaitKey { get; init; }

    /// <summary>最后一次工具进度上报时间；null 表示工具没有上报进度。</summary>
    public DateTimeOffset? LastProgressAt { get; init; }

    /// <summary>最后一次工具进度文本；用于看门狗展示“卡在哪一步”。</summary>
    public string? ProgressMessage { get; init; }

    /// <summary>最后一次完整进度；看门狗据此读取 shell taskId / MCP status 等证据。</summary>
    public ToolProgressData? LastProgress { get; init; }

    /// <summary>第几次尝试（首次=1，看门狗只读任务自动重启后递增；ADR 0225）。</summary>
    public int Attempt { get; init; } = 1;

    /// <summary>最近一次瞬态失败的摘要（DSG066）；从未重试时为 null，终态后仍保留供排查。</summary>
    public string? LastRetryError { get; init; }

    /// <summary>下一次托管重试的预计时刻（DSG066）；不在退避等待中或已终态时为 null。</summary>
    public DateTimeOffset? NextRetryAt { get; init; }

    /// <summary>
    /// 本次调用生效的最大尝试次数（含首次；DSG066 协议出参）— 1 表示本次不自动重试（未声明 / 开关关闭 / <c>_retry="none"</c>），
    /// N 表示最多尝试 N 次（<c>attempt=N/max</c> 的 max）。
    /// </summary>
    public int RetryMaxAttempts { get; init; } = 1;

    /// <summary>派发该任务的 Agent 标识（DSG069）；null 表示未知/独立宿主。</summary>
    public AgentId? OwnerAgentId { get; init; }

    /// <summary>派发该任务的 bot 类型（DSG069，如 code/explore/plan/coordinator）；null 表示未知。</summary>
    public string? Bot { get; init; }
}

/// <summary>
/// 工具任务宿主 — "执行权在后台，前台只做展示"在工具域的唯一落点（ADR 0173 P5b）。
/// <para>为什么不是每个工具自己开后台：句柄语义、取消面、会话收尾、回灌时机这四件事必须只有一套实现，
/// 否则每加一个长跑工具就多一处"忘记回灌/忘记收尾"的缺口。</para>
/// </summary>
public interface IToolTaskHost {
    /// <summary>
    /// 启动一次托管调用 —— 立即返回句柄，调用方自行决定是否同步等待。
    /// </summary>
    /// <param name="options">启动上下文。</param>
    /// <param name="execute">实际执行体；收到的令牌在取消时会触发。</param>
    ToolTaskHandle Start(ToolTaskStartOptions options, Func<CancellationToken, Task<ToolResult>> execute);

    /// <summary>按句柄查询快照；未知句柄返回 null。</summary>
    ToolTaskSnapshot? TryGet(TaskId taskId);

    /// <summary>
    /// 取任务完成信号；未知句柄返回 null。
    /// <para>调用方自行决定等多久 —— 句柄语义要求"查询"与"等待"是两件事。</para>
    /// </summary>
    /// <param name="taskId">句柄。</param>
    Task<ToolResult>? TryGetCompletion(TaskId taskId);

    /// <summary>列出任务；<paramref name="sessionId"/> 非空时只列该会话，<paramref name="agentId"/> 非空时只列该 Agent 派发的任务。</summary>
    IReadOnlyList<ToolTaskSnapshot> List(SessionId? sessionId = null, AgentId? agentId = null);

    /// <summary>按 WaitKey 查仍在执行的任务（<paramref name="sessionId"/> 非空时限定该会话；不分配全量快照列表）。</summary>
    /// <param name="sessionId">会话过滤；null 表示不限会话。</param>
    /// <param name="matchKey">等待对象键。</param>
    /// <param name="task">命中的运行中任务；无命中为 null。</param>
    /// <returns>命中返回 true。</returns>
    bool TryFindRunningByWaitKey(SessionId? sessionId, string matchKey, [NotNullWhen(true)] out ToolTaskSnapshot? task);

    /// <summary>取消一个仍在执行的任务；已终态返回 false。</summary>
    bool TryCancel(TaskId taskId);

    /// <summary>
    /// 重启一个仍在执行的任务：先按取消终态收尾旧任务，再用同一启动上下文与执行体启动新条目（ADR 0225）。
    /// <para>只供看门狗对只读类卡住任务做受限自动恢复；未知句柄、已终态或宿主未保留执行体时返回 null。</para>
    /// </summary>
    /// <param name="taskId">要重启的任务句柄。</param>
    /// <returns>新任务句柄；不可重启时返回 null。</returns>
    ToolTaskHandle? TryRestart(TaskId taskId);

    /// <summary>会话收尾：取消该会话全部在跑任务并清表，返回取消数量。</summary>
    int CancelSession(SessionId sessionId);

    /// <summary>
    /// Bot 收尾（DSG069）：取消该 <paramref name="agentId"/> 派发的全部在跑任务并移除其条目，返回取消数量。
    /// <para>用于子代理/bot 被停止或释放时连带终止其派发的托管长任务，避免任务继续偷跑。</para>
    /// </summary>
    int CancelByAgent(AgentId agentId);
}
