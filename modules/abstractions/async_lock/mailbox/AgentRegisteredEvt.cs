namespace Core.Utils;

/// <summary>Agent 注册成功事件。</summary>
public sealed record AgentRegisteredEvt<TMessage>(AgentId AgentId) : MailboxEvt<TMessage>;
