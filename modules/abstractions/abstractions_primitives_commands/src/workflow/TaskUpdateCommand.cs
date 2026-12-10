namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 更新任务命令
/// </summary>
public sealed record TaskUpdateCommand(
    [Required(ErrorMessage = "task_id 不能为空")]
    [StringLength(50, ErrorMessage = "任务ID过长")]
    string TaskId,
    [StringLength(200, ErrorMessage = "标题过长")]
    string? Title,
    [StringLength(2000, ErrorMessage = "描述过长")]
    string? Description,
    [StringLength(20, ErrorMessage = "状态过长")]
    string? Status,
    [StringLength(100, ErrorMessage = "负责人名称过长")]
    string? Assignee,
    DateTime? DueDate,
    [StringLength(20, ErrorMessage = "优先级过长")]
    string? Priority,
    List<string>? Tags);
