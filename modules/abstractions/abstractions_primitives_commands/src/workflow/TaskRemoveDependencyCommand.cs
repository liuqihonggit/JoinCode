namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 移除任务依赖命令
/// </summary>
public sealed record TaskRemoveDependencyCommand(
    [Required(ErrorMessage = "task_id 不能为空")]
    [StringLength(50, ErrorMessage = "任务ID过长")]
    string TaskId,
    [Required(ErrorMessage = "depends_on_task_id 不能为空")]
    [StringLength(50, ErrorMessage = "依赖任务ID过长")]
    string DependsOnTaskId);
