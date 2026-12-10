namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 设置任务依赖命令
/// </summary>
public sealed record TaskSetDependencyCommand(
    [Required(ErrorMessage = "task_id 不能为空")]
    [StringLength(50, ErrorMessage = "任务ID过长")]
    string TaskId,
    [Required(ErrorMessage = "depends_on_task_id 不能为空")]
    [StringLength(50, ErrorMessage = "依赖任务ID过长")]
    string DependsOnTaskId,
    [StringLength(20, ErrorMessage = "依赖类型过长")]
    string? DependencyType);
