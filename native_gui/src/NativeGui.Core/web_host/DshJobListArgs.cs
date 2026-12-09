namespace JoinCode.Gui.WebHost;

/// <summary>job/list 流请求（args 直传，非 request 包装）</summary>
internal sealed class DshJobListArgs {
    /// <summary>会话 ID（可见集合 = 该会话的后台任务）</summary>
    public string SessionId { get; set; } = "";
}
