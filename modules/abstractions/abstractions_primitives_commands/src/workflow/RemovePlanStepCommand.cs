namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 删除计划步骤命令
/// </summary>
public sealed record RemovePlanStepCommand(
    [Required(ErrorMessage = "step_index 不能为空")]
    [Range(0, int.MaxValue, ErrorMessage = "步骤索引必须是非负数")]
    int StepIndex);
