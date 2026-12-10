namespace Memdir.Sync;

/// <summary>停止同步命令。</summary>
public sealed record StopSyncCmd(TaskCompletionSource Tcs) : ITeamMemorySyncCommand;
