namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// 文件历史 Actor 命令类型 — 每个命令对应一个 FileHistoryService 操作，由 FileHistoryActor Consumer 串行处理。
/// <para>TASK001: AsyncLock 迁移到 Actor 邮箱管道，消除显式锁。</para>
/// </summary>
public abstract record FileHistoryCommand;
