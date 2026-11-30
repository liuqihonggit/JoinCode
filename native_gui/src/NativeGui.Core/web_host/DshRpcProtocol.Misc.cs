namespace JoinCode.Gui.WebHost;

/// <summary>归档集合结果</summary>
internal sealed class DshArchivedResult {
    /// <summary>完整归档集合</summary>
    public List<string> ArchivedSessionIds { get; set; } = [];
}
/// <summary>置顶集合结果</summary>
internal sealed class DshPinnedResult {
    /// <summary>完整置顶集合</summary>
    public List<string> PinnedSessionIds { get; set; } = [];
}
/// <summary>session/prompt 内容块（当前只消费 text）</summary>
internal sealed class DshPromptContent {
    /// <summary>块类型（text / image / file）</summary>
    public string Type { get; set; } = "text";
    /// <summary>文本内容</summary>
    public string? Text { get; set; }
    /// <summary>图片媒体类型</summary>
    public string? MediaType { get; set; }
    /// <summary>图片数据（base64）</summary>
    public string? Data { get; set; }
    /// <summary>文件/图片名</summary>
    public string? Name { get; set; }
    /// <summary>已上传文件的回执标识</summary>
    public string? ReceiptId { get; set; }
}
