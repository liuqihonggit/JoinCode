namespace Memdir.Sync;

/// <summary>启动同步命令。</summary>
public sealed record StartSyncCmd(TaskCompletionSource Tcs) : ITeamMemorySyncCommand;
