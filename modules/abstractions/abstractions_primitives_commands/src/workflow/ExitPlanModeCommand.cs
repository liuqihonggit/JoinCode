namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 退出计划模式命令
/// </summary>
public sealed record ExitPlanModeCommand(
    bool? ExecuteRemainingSteps);
