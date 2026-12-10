namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 获取计划历史命令
/// </summary>
public sealed record GetPlanHistoryCommand(
    [Range(1, 100, ErrorMessage = "限制数量必须在1-100之间")]
    int? Limit);
