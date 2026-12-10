namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>获取文件快照列表 — 对应 GetSnapshotsAsync</summary>
public sealed record GetSnapshotsCmd(
    string FilePath,
    TaskCompletionSource<IReadOnlyList<FileSnapshot>> Reply) : FileHistoryCommand;
