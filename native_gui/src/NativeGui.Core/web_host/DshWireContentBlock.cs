namespace JoinCode.Gui.WebHost;

/// <summary>消息内容块（当前仅文本）</summary>
internal sealed class DshWireContentBlock {
    /// <summary>块类型</summary>
    public string Type { get; set; } = "text";
    /// <summary>文本内容</summary>
    public string Text { get; set; } = "";
}
