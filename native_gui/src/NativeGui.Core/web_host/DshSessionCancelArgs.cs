namespace JoinCode.Gui.WebHost;

/// <summary>session/cancel 参数（停止该会话正在进行的生成）</summary>
internal sealed class DshSessionCancelArgs {
    /// <summary>目标会话</summary>
    public string SessionId { get; set; } = "";
}
