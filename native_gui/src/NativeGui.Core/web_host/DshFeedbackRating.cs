namespace JoinCode.Gui.WebHost;

/// <summary>消息反馈评价（DSH 契约词汇）</summary>
internal enum DshFeedbackRating {
    /// <summary>赞</summary>
    [EnumValue("positive")]
    Positive,
    /// <summary>踩</summary>
    [EnumValue("negative")]
    Negative,
}
