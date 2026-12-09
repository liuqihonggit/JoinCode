namespace Core.Utils;

/// <summary>Agent 注册成功事件。</summary>
public sealed record AgentRegisteredEvt<TMessage>(string AgentId) : MailboxEvt<TMessage>;
