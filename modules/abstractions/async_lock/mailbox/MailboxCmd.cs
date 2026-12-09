namespace Core.Utils;

/// <summary>
/// 邮箱命令基类 — 由 MailboxBase 的 Consumer 线程串行处理，路由表无需锁。
/// </summary>
/// <typeparam name="TMessage">消息类型</typeparam>
public abstract record MailboxCmd<TMessage>;
