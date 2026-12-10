namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 进入计划模式命令
/// </summary>
public sealed record EnterPlanModeCommand(
    [StringLength(500, ErrorMessage = "计划描述过长")]
    string? Description);
