namespace JoinCode.Gui.WebHost;

/// <summary>rejected 错误体（前端 projectRemoteEventRejection 投影）</summary>
internal sealed class DshEventErrorBody {
    /// <summary>错误名</summary>
    public string Name { get; set; } = "Error";
    /// <summary>错误消息</summary>
    public string Message { get; set; } = "";
    /// <summary>稳定错误码（可选）</summary>
    public string? Code { get; set; }
}
