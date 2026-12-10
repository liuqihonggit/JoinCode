namespace Memdir.Sync;

/// <summary>同步指定文件或全部文件的命令。</summary>
public sealed record SyncCmd(string? FilePath, TaskCompletionSource? Tcs) : ITeamMemorySyncCommand;
