namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 创建任务命令
/// </summary>
public sealed record TaskCreateCommand(
    [Required(ErrorMessage = "title 不能为空")]
    [StringLength(200, ErrorMessage = "标题过长")]
    string Title,
    [StringLength(2000, ErrorMessage = "描述过长")]
    string? Description,
    [StringLength(100, ErrorMessage = "负责人名称过长")]
    string? Assignee,
    DateTime? DueDate,
    [StringLength(20, ErrorMessage = "优先级过长")]
    string Priority,
    List<string>? Tags);
