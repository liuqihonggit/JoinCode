namespace JoinCode.Abstractions.Commands;

/// <summary>
/// 发送私信命令
/// </summary>
public sealed record TeamSendDirectMessageCommand(
    [Required(ErrorMessage = "target_agent_id 不能为空")]
    [StringLength(50, ErrorMessage = "目标代理ID过长")]
    AgentId TargetAgentId,
    [Required(ErrorMessage = "sender_id 不能为空")]
    [StringLength(50, ErrorMessage = "发送者ID过长")]
    AgentId SenderId,
    [Required(ErrorMessage = "content 不能为空")]
    [StringLength(2000, ErrorMessage = "消息内容过长")]
    string Content,
    [StringLength(50, ErrorMessage = "消息类型过长")]
    string? MessageType);
