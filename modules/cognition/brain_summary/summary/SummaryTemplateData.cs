namespace Core.Summary;

/// <summary>
/// 离开摘要模板替换所需的数据
/// </summary>
internal sealed record SummaryTemplateData(
    DateTime AwayTime,
    DateTime ReturnTime,
    TimeSpan Duration,
    int ToolCallCount,
    int MessageCount,
    int ErrorCount,
    string KeyEventsText,
    string ErrorDetailsText,
    string PendingText);
