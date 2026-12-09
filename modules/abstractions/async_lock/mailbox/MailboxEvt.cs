namespace Core.Utils;

/// <summary>
/// 邮箱事件基类 — 通过 OutputAsync 输出，外部可订阅监控。
/// </summary>
/// <typeparam name="TMessage">消息类型</typeparam>
public abstract record MailboxEvt<TMessage>;
