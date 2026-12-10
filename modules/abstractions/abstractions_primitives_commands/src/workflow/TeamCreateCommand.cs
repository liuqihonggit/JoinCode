namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 创建团队命令
/// </summary>
public sealed record TeamCreateCommand(
    [Required(ErrorMessage = "team_name 不能为空")]
    [StringLength(100, ErrorMessage = "团队名称过长")]
    string TeamName,
    [StringLength(500, ErrorMessage = "团队描述过长")]
    string? Description,
    List<string>? InitialMembers);
