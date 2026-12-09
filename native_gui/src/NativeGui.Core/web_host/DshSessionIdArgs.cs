namespace JoinCode.Gui.WebHost;

/// <summary>按 sessionId 定位的参数（archive / unarchive / pin / unpin 共用）</summary>
internal sealed class DshSessionIdArgs {
    /// <summary>目标会话</summary>
    public string SessionId { get; set; } = "";
    /// <summary>归档时是否中断该会话正在运行的工作（archive 专用）</summary>
    public bool? StopActivity { get; set; }
}
