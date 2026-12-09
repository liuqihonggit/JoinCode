namespace JoinCode.Gui.WebHost;

/// <summary>目标激活状态摘要</summary>
internal sealed class DshGoalActivation {
    /// <summary>目标 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>版本</summary>
    public int Revision { get; set; }
    /// <summary>武装状态（armed/disarmed）</summary>
    public string Activation { get; set; } = "";
}
