namespace Core.Summary;

/// <summary>
/// 跟踪事件命令
/// </summary>
/// <param name="Event">要跟踪的离开事件。</param>
public sealed record TrackEventCmd(AwayEvent Event) : IAwaySummaryCommand;
