namespace JoinCode.Gui.WebHost;

/// <summary>单个问题的答案（跳过 = selected 空且无 custom）</summary>
internal sealed class DshUserQuestionAnswerItem {
    /// <summary>问题 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>选中的选项标签</summary>
    public List<string> Selected { get; set; } = [];
    /// <summary>自填答案（可选）</summary>
    public string? Custom { get; set; }
}
