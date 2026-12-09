namespace JoinCode.Gui.WebHost;

/// <summary>job/kill 一元请求</summary>
internal sealed class DshJobKillArgs {
    /// <summary>会话 ID</summary>
    public string SessionId { get; set; } = "";
    /// <summary>任务 ID</summary>
    public string JobId { get; set; } = "";
}
