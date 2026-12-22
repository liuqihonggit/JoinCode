namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 后台现状投影 — 每轮注入的"后台有什么"摘要与轮次闸门 6 的句柄校验（ADR 0198 / DSG058）。
/// <para>
/// 数据面与 <c>shell_background_list</c> 同一口径：shell 后台注册表 + 前台进程生命周期表 +
/// 托管工具任务 + 后台子代理。摘要按"等待目标"分组而不是按句柄罗列 ——
/// 同一目标的多路等待只占一行，句柄退到行内（DSG058 §3）。
/// </para>
/// </summary>
public interface IBackgroundStatusDigest {
    /// <summary>
    /// 摘要消息的开头标记 — 持久化层据此识别并丢弃这份临时投影：
    /// 摘要只服务当轮，落库会在历史里累积过期快照（ADR 0198 不落库）。
    /// </summary>
    public const string MessageOpenTag = "<background-status>";

    /// <summary>构建后台现状摘要；没有任何运行中句柄时返回 null（不注入空摘要）。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>形如 <c>&lt;background-status&gt;…</c> 的注入文本；无句柄时为 null。</returns>
    Task<string?> BuildDigestAsync(CancellationToken cancellationToken = default);

    /// <summary>是否存在可等待的运行中后台句柄 — 闸门 6「等候后台」的运行时校验依据。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>存在任意运行中句柄返回 true。</returns>
    Task<bool> HasRunningHandleAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 校验闸门 6 点名的句柄（DSG058 §3.5）— 写了句柄就必须真实存在且在运行中；
    /// 未写句柄时只回报"是否还有任意句柄"，不扩大行为变更面。
    /// </summary>
    /// <param name="evidence">本轮证据文本（可含句柄）。</param>
    /// <param name="note">下一步说明（可含句柄）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>校验结果：运行中句柄、命中项与未命中项。</returns>
    Task<AwaitHandleCheck> CheckAwaitHandlesAsync(
        string? evidence, string? note, CancellationToken cancellationToken = default);

    /// <summary>
    /// 当前运行中的句柄令牌集合（任务 id / PID / 子代理 id）— 供通知压实判断"断言是否仍为真"。
    /// <para>查询失败返回 null（未知），调用方必须 fail-open：未知不等于"全死了"。</para>
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>运行中句柄令牌集合；null 表示探测失败。</returns>
    Task<IReadOnlySet<string>?> GetRunningHandlesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 结构化感知快照 — 运行中句柄 + 本轮发现的失联句柄（ADR 0217）。
    /// <para>
    /// 与 <see cref="BuildDigestAsync"/> 共用同一收集口径；失联判定先清理死进程再收集，
    /// 避免同一条目既报“运行中”又报“已退出”。
    /// </para>
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>结构化快照；探测异常向上抛出，由感知会话降级为 Unknown。</returns>
    Task<BackgroundPerceptionSnapshot> CollectPerceptionAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 后台感知结构化快照。
/// </summary>
/// <param name="Running">运行中句柄。</param>
/// <param name="Lost">本轮发现的失联句柄（进程已退出但登记未注销）。</param>
public sealed record BackgroundPerceptionSnapshot(
    IReadOnlyList<RunningHandle> Running,
    IReadOnlyList<BackgroundLostHandle> Lost);

/// <summary>
/// 失联的后台句柄 — “进程死了但登记还在”的必达事实。
/// </summary>
/// <param name="Handle">可读句柄（如 PID 4242）。</param>
/// <param name="Subject">等待对象主题。</param>
/// <param name="Detail">命令/工具补充信息。</param>
public sealed record BackgroundLostHandle(string Handle, string Subject, string Detail);

/// <summary>
/// 一条运行中的后台句柄 — 闸门回执与拒绝文案共用，避免两处各拼一套文本。
/// </summary>
/// <param name="Handle">可直接复制进工具的句柄（task_id / PID / agent id）。</param>
/// <param name="Subject">等待对象主题（如 <c>等 CI PR#738</c>）。</param>
/// <param name="ElapsedText">已等时长（已格式化）。</param>
/// <param name="SameTargetCount">同一目标的并行等待数（1 表示没有重复）。</param>
public sealed record RunningHandle(
    string Handle, string Subject, string ElapsedText, int SameTargetCount) {
    /// <summary>活跃时长 — 间隔提示判定口径（ADR 0217）。</summary>
    public TimeSpan ActiveElapsed { get; init; }

    /// <summary>起跑时刻（仅展示）。</summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>主动查看入口（该类型后台任务对应的查询工具提示；无稳定入口时为空）。</summary>
    public string InspectHint { get; init; } = string.Empty;
}

/// <summary>
/// 闸门 6 的句柄校验结果。
/// </summary>
/// <param name="AnyRunning">是否存在任意运行中句柄（未写句柄时的放行依据）。</param>
/// <param name="Matched">证据中点名且在运行的句柄。</param>
/// <param name="Unmatched">证据中点名但不在运行的句柄（非空即拒绝）。</param>
/// <param name="Running">当前全部运行中句柄（按目标分组顺序，供拒绝时列出改选对象）。</param>
public sealed record AwaitHandleCheck(
    bool AnyRunning,
    IReadOnlyList<RunningHandle> Matched,
    IReadOnlyList<string> Unmatched,
    IReadOnlyList<RunningHandle> Running);
