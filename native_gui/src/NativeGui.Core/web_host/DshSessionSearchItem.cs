namespace JoinCode.Gui.WebHost;

/// <summary>单条会话搜索命中</summary>
internal sealed class DshSessionSearchItem {
    /// <summary>会话 ID</summary>
    public string SessionId { get; set; } = "";
    /// <summary>最佳命中片段</summary>
    public string Snippet { get; set; } = "";
}
