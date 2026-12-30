namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 感知临时投影的消息标记 — 持久化层据此识别并丢弃，避免过期快照落库（ADR 0198 / ADR 0217）。
/// </summary>
public static class PerceptionMessageTags {
    /// <summary>感知投影开头标记。</summary>
    public const string OpenTag = "<perception>";
}

/// <summary>
/// 感知源类别 — 决定投影分组与提示优先级（ADR 0217）。
/// </summary>
public enum PerceptionSourceKind {
    /// <summary>后台任务/工具进程/子代理/编译队列。</summary>
    Background,

    /// <summary>远程任务与远程端点。</summary>
    Remote,

    /// <summary>钩子执行结果。</summary>
    Hook,

    /// <summary>系统事件（睡眠/挂起/时钟跳变）。</summary>
    System,

    /// <summary>通知队列与用户交互等待。</summary>
    Notification,
}

/// <summary>
/// 感知事件优先级（ADR 0217）。
/// <para>MustDeliver 必须在收尾前送达；MustNotify 至少提示一次；Advisory 可按间隔省略。</para>
/// </summary>
public enum PerceptionEventSeverity {
    /// <summary>可省略的常规提示。</summary>
    Advisory,

    /// <summary>至少提示一次的提醒。</summary>
    MustNotify,

    /// <summary>必须送达的事件 — 收尾前未消费则拦截。</summary>
    MustDeliver,
}

/// <summary>
/// 一条运行中句柄的稳定投影 — 生命周期来自各注册表，感知层只做统一视图，不另建真相源。
/// </summary>
public sealed record PerceptionHandle {
    /// <summary>可直接复制进工具的句柄（task id / PID / agent id）。</summary>
    public required HandleId HandleId { get; init; }

    /// <summary>来源类别。</summary>
    public required PerceptionSourceKind Kind { get; init; }

    /// <summary>人读主题（如“等 CI PR#738”）。</summary>
    public required string Subject { get; init; }

    /// <summary>已格式化的时长文本（活跃口径优先）。</summary>
    public required string ElapsedText { get; init; }

    /// <summary>活跃时长 — 间隔提示的判定口径（睡眠不计入）。</summary>
    public TimeSpan ActiveElapsed { get; init; }

    /// <summary>起跑时刻（仅展示）。</summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>同一目标的并行等待数；1 表示没有重复。</summary>
    public int SameTargetCount { get; init; } = 1;

    /// <summary>主动查看入口（该类型后台任务对应的查询工具提示；无稳定入口时为空）。</summary>
    public string InspectHint { get; init; } = string.Empty;
}

/// <summary>
/// 一条感知事件 — <see cref="EventId"/> 用于跨轮去重与必达跟踪。
/// </summary>
public sealed record PerceptionEvent {
    /// <summary>稳定事件 ID（同一事实重复采集必须相同）。</summary>
    public required string EventId { get; init; }

    /// <summary>来源类别。</summary>
    public required PerceptionSourceKind Kind { get; init; }

    /// <summary>提示优先级。</summary>
    public required PerceptionEventSeverity Severity { get; init; }

    /// <summary>注入文本（已压缩为单条事实）。</summary>
    public required string Text { get; init; }

    /// <summary>
    /// 可选的稳定记忆标记 — 压缩摘要若保留它，下一轮不再重复泵送；
    /// 标记被压缩掉则按间隔重新泵入（闹钟模型）。
    /// </summary>
    public string? Marker { get; init; }

    /// <summary>可选的结构化推荐（DSG078）— 非空时渲染为带选项的推荐卡并接受决策回填。</summary>
    public PerceptionRecommendation? Recommendation { get; init; }

    /// <summary>采集时刻（展示与排障用）。</summary>
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// 一次感知收集的合并快照。
/// </summary>
/// <param name="Handles">运行中句柄。</param>
/// <param name="Events">感知事件。</param>
/// <param name="UnavailableSources">本轮不可用的感知源名称（失败降级，不代表“没有任务”）。</param>
public sealed record PerceptionSnapshot(
    IReadOnlyList<PerceptionHandle> Handles,
    IReadOnlyList<PerceptionEvent> Events,
    IReadOnlyList<string> UnavailableSources) {
    /// <summary>是否存在待送达的必达事件。</summary>
    public bool HasMustDeliver => Events.Any(e => e.Severity == PerceptionEventSeverity.MustDeliver);
}

/// <summary>感知条件评估状态（DSG078）— Unknown 表示探测失败/超时，不得与 NotMet 混用。</summary>
public enum PerceptionConditionStatus {
    /// <summary>条件达标。</summary>
    Met,

    /// <summary>条件不达标。</summary>
    NotMet,

    /// <summary>无法判断（探测失败/超时/权限不足）。</summary>
    Unknown,
}

/// <summary>一条感知条件评估结果（DSG078）— 规则是否达标、是否具备推荐资格、被抑制原因。</summary>
public sealed record PerceptionEvaluation {
    /// <summary>规则唯一标记（来自规则目录）。</summary>
    public required string RuleId { get; init; }

    /// <summary>规则版本。</summary>
    public string RuleVersion { get; init; } = "1";

    /// <summary>评估对象键（路径/分支/机器等）。</summary>
    public string SubjectKey { get; init; } = string.Empty;

    /// <summary>条件是否达标。</summary>
    public required PerceptionConditionStatus Status { get; init; }

    /// <summary>原因码（简短机器码）。</summary>
    public string ReasonCode { get; init; } = string.Empty;

    /// <summary>是否具备生成推荐的资格。</summary>
    public bool Eligible { get; init; }

    /// <summary>具备资格但未投递时的抑制原因（可选）。</summary>
    public string SuppressedReason { get; init; } = string.Empty;
}

/// <summary>
/// 单个感知源的收集结果 — 源失败必须显式标记 <see cref="Unavailable"/>，不得伪装为空。
/// </summary>
public sealed record PerceptionSourceResult {
    /// <summary>运行中句柄。</summary>
    public IReadOnlyList<PerceptionHandle> Handles { get; init; } = [];

    /// <summary>感知事件。</summary>
    public IReadOnlyList<PerceptionEvent> Events { get; init; } = [];

    /// <summary>条件评估结果（DSG078；可选，旧源不填时为空）。</summary>
    public IReadOnlyList<PerceptionEvaluation> Evaluations { get; init; } = [];

    /// <summary>源不可用（超时/异常）— 消费方必须按“未知”处理，不能当作零句柄。</summary>
    public bool Unavailable { get; init; }

    /// <summary>空结果。</summary>
    public static PerceptionSourceResult Empty { get; } = new();

    /// <summary>不可用结果。</summary>
    public static PerceptionSourceResult UnavailableResult { get; } = new() { Unavailable = true };
}