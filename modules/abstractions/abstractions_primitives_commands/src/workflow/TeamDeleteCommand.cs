namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 删除团队命令
/// </summary>
public sealed record TeamDeleteCommand(
    [Required(ErrorMessage = "team_id 不能为空")]
    [StringLength(50, ErrorMessage = "团队ID过长")]
    string TeamId);
