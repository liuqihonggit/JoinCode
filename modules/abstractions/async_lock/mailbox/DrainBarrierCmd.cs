namespace Core.Utils;

/// <summary>
/// 排空屏障命令 — 入队后等 Consumer 处理到此命令，FIFO 保证之前所有命令已处理完。
/// <para>用于确定性等待（替代 Task.Delay 固定等待 fire-and-forget 入队后的异步副作用）。</para>
/// <para>生产用途：优雅关闭前确保命令处理完、批量操作后确认生效。测试用途：替代 Task.Delay。</para>
/// </summary>
public sealed record DrainBarrierCmd<TMessage>(TaskCompletionSource Tcs) : MailboxCmd<TMessage>;
