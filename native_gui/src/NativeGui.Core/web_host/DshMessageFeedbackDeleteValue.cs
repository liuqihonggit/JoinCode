namespace JoinCode.Gui.WebHost;

/// <summary>删除成功值（幂等语义：目标已不存在）</summary>
internal sealed class DshMessageFeedbackDeleteValue {
    /// <summary>已确认为不存在</summary>
    public bool Absent { get; set; } = true;
}
