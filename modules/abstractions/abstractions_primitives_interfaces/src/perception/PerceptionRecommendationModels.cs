namespace JoinCode.Abstractions.Interfaces;

/// <summary>感知推荐选项风险级别（DSG078）— 只用于标注与呈现，不替代主机安全守卫。</summary>
public enum PerceptionOptionRisk {
    /// <summary>只读检查，无副作用。</summary>
    ReadOnly,

    /// <summary>会修改工作区/文件，需谨慎。</summary>
    Mutating,

    /// <summary>高风险操作，不能由推荐自动执行。</summary>
    HighRisk,
}

/// <summary>一条感知推荐的可选动作（DSG078）。</summary>
/// <param name="OptionId">稳定选项标记（目录 key，例如 <c>inspect_diff</c>）。</param>
/// <param name="Label">面向模型的短标签。</param>
/// <param name="Description">补充说明。</param>
/// <param name="Risk">风险级别。</param>
public sealed record PerceptionOption(
    OptionId OptionId,
    string Label,
    string Description = "",
    PerceptionOptionRisk Risk = PerceptionOptionRisk.ReadOnly);

/// <summary>结构化感知推荐（DSG078）— 带稳定标记、证据摘要与若干选项；AI 可选择、拒绝或忽略。</summary>
public sealed record PerceptionRecommendation {
    /// <summary>推荐稳定标记（注入与决策回填关联键）。</summary>
    public required RecommendationId RecommendationId { get; init; }

    /// <summary>规则唯一标记（来源目录 key）。</summary>
    public required string RuleId { get; init; }

    /// <summary>规则版本。</summary>
    public string RuleVersion { get; init; } = "1";

    /// <summary>展示标题。</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>推荐说明（不含协议行）。</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>可选动作列表。</summary>
    public IReadOnlyList<PerceptionOption> Options { get; init; } = [];

    /// <summary>默认选项标记（仅建议，不自动执行）。</summary>
    public OptionId? DefaultOptionId { get; init; }

    /// <summary>是否允许忽略该推荐。</summary>
    public bool AllowIgnore { get; init; } = true;

    /// <summary>是否要求模型给出决策（缺失时收尾记 <c>NoDecision</c>，不阻断任务）。</summary>
    public bool RequireDecision { get; init; }

    /// <summary>关联实验 ID（未接入实验时为空）。</summary>
    public ExperimentId? ExperimentId { get; init; }

    /// <summary>实验分组变体（未接入实验时为空）。</summary>
    public string? ExperimentVariant { get; init; }
}

/// <summary>感知决策归类（DSG078）— 系统必须得到可归类结果，AI 不必服从推荐。</summary>
public enum PerceptionDecisionKind {
    /// <summary>选择了推荐中的某个选项。</summary>
    Chosen,

    /// <summary>明确拒绝推荐。</summary>
    Declined,

    /// <summary>明确忽略推荐。</summary>
    Ignored,

    /// <summary>收尾仍未给出决策。</summary>
    NoDecision,

    /// <summary>决策过期。</summary>
    Expired,

    /// <summary>非法决策（未知推荐/未知选项/格式错误）。</summary>
    Invalid,
}

/// <summary>台账事件类型（DSG078）— 所有感知记录的唯一事件标记。</summary>
public enum PerceptionLedgerEventType {
    /// <summary>条件评估（是否达标、是否具备推荐资格）。</summary>
    Evaluation,

    /// <summary>推荐投递（是否送达、是否被抑制及原因）。</summary>
    Delivered,

    /// <summary>决策记录（选择/拒绝/忽略/未决策/非法）。</summary>
    Decision,

    /// <summary>执行观察（是否观察到动作与结果）。</summary>
    Execution,

    /// <summary>A/B 实验分组。</summary>
    Assignment,

    /// <summary>实验曝光。</summary>
    Exposure,
}

/// <summary>感知台账统一记录（append-only JSONL，AOT 友好扁平结构；DSG078）。</summary>
public sealed record PerceptionLedgerEntry {
    /// <summary>schema 版本。</summary>
    [JsonPropertyName("schema")] public string Schema { get; init; } = "1";

    /// <summary>事件类型 wire 值（由 <see cref="PerceptionLedgerEventType"/> 映射，见 <see cref="PerceptionLedgerWire"/>）。</summary>
    [JsonPropertyName("type")] public string Type { get; init; } = string.Empty;

    /// <summary>UTC ISO-8601 时间。</summary>
    [JsonPropertyName("ts")] public string Timestamp { get; init; } = string.Empty;

    /// <summary>会话 ID（跨查询/跨电脑关联键）。</summary>
    [JsonPropertyName("sessionId")] public SessionId SessionId { get; init; } = SessionId.Empty;

    /// <summary>查询 ID。</summary>
    [JsonPropertyName("queryId")] public QueryId QueryId { get; init; } = QueryId.Empty;

    /// <summary>条件评估 ID。</summary>
    [JsonPropertyName("evaluationId")] public EvaluationId EvaluationId { get; init; } = EvaluationId.Empty;

    /// <summary>推荐 ID。</summary>
    [JsonPropertyName("recommendationId")] public RecommendationId RecommendationId { get; init; }

    /// <summary>规则 ID。</summary>
    [JsonPropertyName("ruleId")] public string RuleId { get; init; } = string.Empty;

    /// <summary>规则版本。</summary>
    [JsonPropertyName("ruleVersion")] public string RuleVersion { get; init; } = "1";

    /// <summary>对象键（分支/路径/设备等）。</summary>
    [JsonPropertyName("subjectKey")] public string SubjectKey { get; init; } = string.Empty;

    /// <summary>状态/结果 wire 值（如 met、chosen、succeeded、not-executed）。</summary>
    [JsonPropertyName("status")] public string Status { get; init; } = string.Empty;

    /// <summary>原因码（简短机器码，不存敏感原文）。</summary>
    [JsonPropertyName("reasonCode")] public string ReasonCode { get; init; } = string.Empty;

    /// <summary>条件是否具备推荐资格。</summary>
    [JsonPropertyName("eligible")] public bool Eligible { get; init; }

    /// <summary>推荐是否已投递。</summary>
    [JsonPropertyName("delivered")] public bool Delivered { get; init; }

    /// <summary>AI 选择的选项 ID。</summary>
    [JsonPropertyName("optionId")] public OptionId OptionId { get; init; } = OptionId.Empty;

    /// <summary>原始选择文本（截断脱敏，用于非法决策取证）。</summary>
    [JsonPropertyName("rawChoice")] public string RawChoice { get; init; } = string.Empty;

    /// <summary>实验 ID。</summary>
    [JsonPropertyName("experimentId")] public ExperimentId ExperimentId { get; init; } = ExperimentId.Empty;

    /// <summary>实验分组。</summary>
    [JsonPropertyName("variant")] public string Variant { get; init; } = string.Empty;

    /// <summary>补充细节（工具计数/备注，截断）。</summary>
    [JsonPropertyName("detail")] public string Detail { get; init; } = string.Empty;
}

/// <summary>枚举到台账 wire 值的唯一映射（禁止业务代码散写字符串）。</summary>
public static class PerceptionLedgerWire {
    /// <summary>事件类型 wire 值。</summary>
    public static string EventType(PerceptionLedgerEventType type) => type switch {
        PerceptionLedgerEventType.Evaluation => "evaluation",
        PerceptionLedgerEventType.Delivered => "delivered",
        PerceptionLedgerEventType.Decision => "decision",
        PerceptionLedgerEventType.Execution => "execution",
        PerceptionLedgerEventType.Assignment => "assignment",
        PerceptionLedgerEventType.Exposure => "exposure",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>决策归类 wire 值。</summary>
    public static string DecisionStatus(PerceptionDecisionKind kind) => kind switch {
        PerceptionDecisionKind.Chosen => "chosen",
        PerceptionDecisionKind.Declined => "declined",
        PerceptionDecisionKind.Ignored => "ignored",
        PerceptionDecisionKind.NoDecision => "no-decision",
        PerceptionDecisionKind.Expired => "expired",
        PerceptionDecisionKind.Invalid => "invalid",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}

/// <summary>感知台账写入契约（DSG078）— 写入失败不得阻断主任务，由实现降级并告警。</summary>
public interface IPerceptionLedger {
    /// <summary>追加一条台账记录。</summary>
    /// <param name="entry">记录内容。</param>
    void Append(PerceptionLedgerEntry entry);
}