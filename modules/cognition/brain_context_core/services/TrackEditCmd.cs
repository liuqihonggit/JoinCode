namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>跟踪文件编辑 — 对应 TrackEditAsync</summary>
public sealed record TrackEditCmd(
    string FilePath,
    string Content,
    TaskCompletionSource<bool> Reply) : FileHistoryCommand;
