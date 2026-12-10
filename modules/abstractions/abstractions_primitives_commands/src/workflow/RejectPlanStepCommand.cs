namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 拒绝计划步骤命令
/// </summary>
public sealed record RejectPlanStepCommand(
    [Required(ErrorMessage = "step_index 不能为空")]
    [Range(0, int.MaxValue, ErrorMessage = "步骤索引必须是非负数")]
    int StepIndex,
    [StringLength(500, ErrorMessage = "拒绝原因过长")]
    string? Reason);
