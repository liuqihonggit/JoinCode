namespace JoinCode.Gui.WebHost;

/// <summary>session/list 返回值</summary>
internal sealed class DshSessionList {
    /// <summary>会话条目</summary>
    public List<DshSessionListItem> Items { get; set; } = [];
}
