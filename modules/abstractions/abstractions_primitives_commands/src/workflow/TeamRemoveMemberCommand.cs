namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 移除团队成员命令
/// </summary>
public sealed record TeamRemoveMemberCommand(
    [Required(ErrorMessage = "team_id 不能为空")]
    [StringLength(50, ErrorMessage = "团队ID过长")]
    TeamId TeamId,
    [Required(ErrorMessage = "agent_id 不能为空")]
    [StringLength(50, ErrorMessage = "代理ID过长")]
    AgentId AgentId);
