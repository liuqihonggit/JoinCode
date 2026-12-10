namespace Core.Summary;

/// <summary>
/// 标记用户离开命令
/// </summary>
/// <param name="Tcs">完成信号源，用于异步等待命令处理完成。</param>
public sealed record MarkAwayCmd(TaskCompletionSource Tcs) : IAwaySummaryCommand;
