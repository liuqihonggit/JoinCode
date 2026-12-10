namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 列出任务命令
/// </summary>
public sealed record TaskListCommand(
    [StringLength(20, ErrorMessage = "状态过长")]
    string? Status,
    [StringLength(100, ErrorMessage = "负责人名称过长")]
    string? Assignee,
    [StringLength(20, ErrorMessage = "优先级过长")]
    string? Priority,
    [Range(1, 1000, ErrorMessage = "limit 必须在 1-1000 之间")]
    int? Limit,
    [Range(0, int.MaxValue, ErrorMessage = "offset 不能为负数")]
    int? Offset);
