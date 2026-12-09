namespace JoinCode.Gui.WebHost;

/// <summary>workspaceFiles/changes 变更帧（kind=change；ready 帧由宿主直接发）</summary>
internal sealed class DshFileChangeFrame {
    /// <summary>帧类型（change）</summary>
    public string Kind => "change";
    /// <summary>变更详情</summary>
    public DshFileChange Change { get; set; } = new();
}
