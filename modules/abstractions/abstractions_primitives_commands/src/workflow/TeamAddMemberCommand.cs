namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 添加团队成员命令
/// </summary>
public sealed record TeamAddMemberCommand(
    [Required(ErrorMessage = "team_id 不能为空")]
    [StringLength(50, ErrorMessage = "团队ID过长")]
    TeamId TeamId,
    [Required(ErrorMessage = "agent_id 不能为空")]
    [StringLength(50, ErrorMessage = "代理ID过长")]
    AgentId AgentId);
