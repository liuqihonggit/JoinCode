namespace JoinCode.Gui.WebHost;

/// <summary>feedback/record 会话事件载荷（log-only，不启动模型工作）</summary>
internal sealed class DshFeedbackRecordData {
    /// <summary>用户备注（空白时省略字段）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }
    /// <summary>反馈分类（未提供时省略字段）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; set; }
}
