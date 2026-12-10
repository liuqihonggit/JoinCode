namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>回滚文件到指定快照 — 对应 RestoreAsync</summary>
public sealed record RestoreCmd(
    string FilePath,
    int SnapshotIndex,
    TaskCompletionSource<bool> Reply) : FileHistoryCommand;
