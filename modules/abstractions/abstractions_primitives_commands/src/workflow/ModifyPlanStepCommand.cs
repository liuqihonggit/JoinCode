namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 修改计划步骤命令
/// </summary>
public sealed record ModifyPlanStepCommand(
    [Required(ErrorMessage = "step_index 不能为空")]
    [Range(0, int.MaxValue, ErrorMessage = "步骤索引必须是非负数")]
    int StepIndex,
    [StringLength(500, ErrorMessage = "步骤描述过长")]
    string? NewDescription,
    [StringLength(100, ErrorMessage = "工具名称过长")]
    string? NewToolName,
    Dictionary<string, JsonElement>? NewParameters);
