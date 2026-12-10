namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 检查任务是否可以执行命令
/// </summary>
public sealed record TaskCanExecuteCommand(
    [Required(ErrorMessage = "task_id 不能为空")]
    [StringLength(50, ErrorMessage = "任务ID过长")]
    string TaskId);
