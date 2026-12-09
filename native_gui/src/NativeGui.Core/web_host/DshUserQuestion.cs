namespace JoinCode.Gui.WebHost;

/// <summary>单个问题（id 用于答案批次回填）</summary>
internal sealed class DshUserQuestion {
    /// <summary>问题 ID（宿主按 q0..qN 分配）</summary>
    public string Id { get; set; } = "";
    /// <summary>问题文本</summary>
    public string Question { get; set; } = "";
    /// <summary>卡片标题</summary>
    public string Header { get; set; } = "";
    /// <summary>可选项</summary>
    public List<DshUserQuestionOption> Options { get; set; } = [];
    /// <summary>是否多选</summary>
    public bool MultiSelect { get; set; }
}
