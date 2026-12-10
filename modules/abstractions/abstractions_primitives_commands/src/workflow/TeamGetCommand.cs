namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 获取团队信息命令
/// </summary>
public sealed record TeamGetCommand(
    [Required(ErrorMessage = "team_id 不能为空")]
    [StringLength(50, ErrorMessage = "团队ID过长")]
    string TeamId);
