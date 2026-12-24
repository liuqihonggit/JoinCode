namespace Core.Utils;

/// <summary>水位线告警事件 — Agent 邮箱达到高/危险水位，生产方应限速。</summary>
public sealed record WatermarkReachedEvt<TMessage>(
    AgentId AgentId,
    WatermarkLevel Level,
    int CurrentCount,
    int Capacity) : MailboxEvt<TMessage>;
