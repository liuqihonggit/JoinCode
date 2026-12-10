namespace Memdir.Sync;

/// <summary>解决冲突命令 — 对指定文件应用给定解决策略。</summary>
public sealed record ResolveConflictCmd(string FilePath, SyncConflictResolution Resolution, TaskCompletionSource<SyncConflictResolution> Tcs) : ITeamMemorySyncCommand;
