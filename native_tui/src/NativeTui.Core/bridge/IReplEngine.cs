namespace NativeTui.Core.Bridge;

/// <summary>
/// REPL 引擎抽象 — ReplShell 的回合交互面（ADR 0143 阶段二 ReplShell 提取）：
/// 提交/打断/权限模式请求 + 事件排空（拉模型，每拍一次）。
/// 实现者：进程内引擎适配（EngineTurnClient）、子进程 bridge（BridgeClient）、模拟引擎（SimulatedEngine）。
/// 回合生命周期全事件驱动 — shell 不乐观预挂 busy，以 TurnStarted/TurnCompleted/TurnInterrupted 事件为准。
/// </summary>
public interface IReplEngine
{
    /// <summary>
    /// 提交查询（ADR 0165）— 返回本次查询身份；调用方可忽略返回值（旧源码调用零破坏）。
    /// 查询从提交那一刻起就是 task，实现不得因已有在途查询而拒绝新提交。
    /// </summary>
    /// <param name="text">提交文本（空文本由 shell 过滤）。</param>
    /// <param name="images">图片附件快照（null/空 = 无附件）。</param>
    /// <param name="queryId">显式查询身份；null/空由实现生成。</param>
    /// <returns>生效 queryId（与本次查询产生的全部事件一致）。</returns>
    QueryId Submit(string text, IReadOnlyList<BridgeImageAttachment>? images = null, QueryId? queryId = null);

    /// <summary>
    /// 打断指定查询（ADR 0165）— 实现负责回 turn_interrupted；闲时 no-op。
    /// null 兼容旧语义：无聚焦概念的阶段 0 取消全部在途查询，阶段 1 由 ReplShell 传显式 queryId。
    /// </summary>
    void Interrupt(QueryId? queryId = null);

    /// <summary>请求权限模式切换（footer 以 permission_mode_changed 回执为准 — 本地实现立即回执）。</summary>
    void SetPermissionMode(string mode);

    /// <summary>排空待应用事件（shell 每拍调用 — 实现可在此推进内部状态机产出到期事件）。</summary>
    IReadOnlyList<BridgeEvent> DrainEvents();

    /// <summary>排空诊断旁路（shell 写 stderr；无诊断实现返回空 — 默认空）。</summary>
    IReadOnlyList<string> DrainDiagnostics() => Array.Empty<string>();

    /// <summary>停止后台任务（M8-8 — kind: fork|teammate；默认空实现 — 无后台任务能力的实现
    /// （模拟引擎/测试桩）零成本，对齐 DrainDiagnostics 默认成员先例；进程内 EngineTurnClient
    /// 泵分派 / 子进程 BridgeEngine 写 stop_task 请求为显式实现）。</summary>
    /// <param name="kind">任务类别（fork|teammate）</param>
    /// <param name="taskId">任务标识</param>
    void StopBackgroundTask(string kind, string taskId) { }

    /// <summary>开始新会话（TASK066 板块 G G3 — D8 Clear 语义：清引擎对话上下文后重发，
    /// 基准 IdleReturnDialog "Send message as a new conversation" → clearConversation）。
    /// 默认空实现 — 无会话概念的实现（测试桩）零成本，对齐 StopBackgroundTask 默认成员先例；
    /// 进程内 EngineTurnClient 委托分派 IChatService.ClearHistoryAsync /
    /// SimulatedEngine 重置演示回合状态为显式实现。</summary>
    void StartNewConversation() { }

    /// <summary>轮内注入（TASK415 — 对齐 Kimi Code 2.7/2.11 Follow-up Steer）：把忙碌期间的用户输入
    /// 送进当前运行回合（引擎在下一 step 开头写入查询历史并作为 SteerInput 事件上屏）。
    /// 是否受理以返回值为准 — false 表示无此能力/未装配注入邮箱，调用方回退既有排队路径。
    /// 默认 false — 测试桩/无邮箱实现零成本，对齐 StopBackgroundTask 默认成员先例。</summary>
    /// <param name="text">注入文本（已展开的提交原文）。</param>
    /// <returns>是否已投递到运行回合并被受理。</returns>
    bool Steer(string text) => false;

    /// <summary>引擎存活（进程内恒 true；子进程退出后 false — shell 空闲时追加退出消息并结束）。</summary>
    bool IsAlive { get; }
}
