namespace JoinCode.Gui.WebHost;

/// <summary>session/rename 结果</summary>
internal sealed class DshSessionRenameResult {
    /// <summary>生效标题</summary>
    public string Title { get; set; } = "";
    /// <summary>对应的会话事件序号</summary>
    public long Seq { get; set; }
}
