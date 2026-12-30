namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 发送消息命令
/// </summary>
public sealed record TeamSendMessageCommand(
    [Required(ErrorMessage = "team_id 不能为空")]
    [StringLength(50, ErrorMessage = "团队ID过长")]
    TeamId TeamId,
    [Required(ErrorMessage = "sender_id 不能为空")]
    [StringLength(50, ErrorMessage = "发送者ID过长")]
    AgentId SenderId,
    [Required(ErrorMessage = "content 不能为空")]
    [StringLength(2000, ErrorMessage = "消息内容过长")]
    string Content,
    [StringLength(50, ErrorMessage = "消息类型过长")]
    string? MessageType);
