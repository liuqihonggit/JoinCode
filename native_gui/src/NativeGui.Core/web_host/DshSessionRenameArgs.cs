namespace JoinCode.Gui.WebHost;

/// <summary>session/rename 参数</summary>
internal sealed class DshSessionRenameArgs {
    /// <summary>目标会话</summary>
    public string SessionId { get; set; } = "";
    /// <summary>新标题</summary>
    public string Title { get; set; } = "";
}
