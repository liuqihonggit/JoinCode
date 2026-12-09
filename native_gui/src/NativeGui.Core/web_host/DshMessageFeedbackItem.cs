namespace JoinCode.Gui.WebHost;

/// <summary>单条消息反馈（version 为不透明字符串，前端原样回传做乐观并发）</summary>
internal sealed class DshMessageFeedbackItem {
    /// <summary>消息 ID</summary>
    public string MessageId { get; set; } = "";
    /// <summary>评价（positive / negative）</summary>
    public string Rating { get; set; } = DshFeedbackRating.Positive.ToValue();
    /// <summary>补充说明</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Note { get; set; }
    /// <summary>问题分类</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; set; }
    /// <summary>版本号（不透明字符串）</summary>
    public string Version { get; set; } = "";
    /// <summary>创建时间（Unix 毫秒）</summary>
    public long CreatedAt { get; set; }
    /// <summary>更新时间（Unix 毫秒）</summary>
    public long UpdatedAt { get; set; }
}
