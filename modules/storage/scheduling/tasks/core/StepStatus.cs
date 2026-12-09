namespace Core.Scheduling.Tasks;

/// <summary>
/// 工作流步骤状态记录 — 描述单个步骤的执行结果与错误信息。
/// </summary>
public sealed partial class StepStatus {
    /// <summary>步骤唯一标识。</summary>
    public required string StepId { get; init; }
    /// <summary>步骤当前状态。</summary>
    public required StepState State { get; init; }
    /// <summary>步骤执行结果,以 JSON 元素表示。</summary>
    public JsonElement Result { get; init; }
    /// <summary>错误消息,失败时填充。</summary>
    public string? Error { get; init; }
    /// <summary>错误代码,失败时填充。</summary>
    public string? ErrorCode { get; init; }
    /// <summary>错误详情(含堆栈),失败时填充。</summary>
    public string? ErrorDetail { get; init; }
    /// <summary>步骤执行耗时,可选。</summary>
    public TimeSpan? Duration { get; init; }
}
