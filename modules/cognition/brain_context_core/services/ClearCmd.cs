namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>清除所有历史快照 — 对应 ClearAsync</summary>
public sealed record ClearCmd(
    TaskCompletionSource Reply) : FileHistoryCommand;
