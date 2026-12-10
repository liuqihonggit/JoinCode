namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 获取任务依赖命令
/// </summary>
public sealed record TaskGetDependenciesCommand(
    [Required(ErrorMessage = "task_id 不能为空")]
    [StringLength(50, ErrorMessage = "任务ID过长")]
    string TaskId);
