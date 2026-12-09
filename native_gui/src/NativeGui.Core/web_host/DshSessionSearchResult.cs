namespace JoinCode.Gui.WebHost;

/// <summary>session/search 结果（最多 20 条）</summary>
internal sealed class DshSessionSearchResult {
    /// <summary>命中的会话与摘要片段</summary>
    public List<DshSessionSearchItem> Items { get; set; } = [];
    /// <summary>是否还有更多命中</summary>
    public bool HasMore { get; set; }
}
