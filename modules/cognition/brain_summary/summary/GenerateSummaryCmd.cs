namespace Core.Summary;

/// <summary>
/// 生成离开摘要命令
/// </summary>
/// <param name="Tcs">完成信号源，携带生成的离开摘要结果。</param>
public sealed record GenerateSummaryCmd(TaskCompletionSource<AwaySummaryResult> Tcs) : IAwaySummaryCommand;
