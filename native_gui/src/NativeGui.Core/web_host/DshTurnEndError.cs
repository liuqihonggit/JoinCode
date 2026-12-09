namespace JoinCode.Gui.WebHost;

/// <summary>轮次失败原因</summary>
internal sealed class DshTurnEndError {
    /// <summary>错误码</summary>
    public string Code { get; set; } = "UNKNOWN";
    /// <summary>错误信息</summary>
    public string Message { get; set; } = "";
}
