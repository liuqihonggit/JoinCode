namespace JoinCode.Gui.WebHost;

/// <summary>subagents/prompt 内容块（目前只消费 text）</summary>
internal sealed class DshSubagentContentPart {
    /// <summary>块类型（text / image）</summary>
    public string Type { get; set; } = "";
    /// <summary>文本正文</summary>
    public string? Text { get; set; }
}
