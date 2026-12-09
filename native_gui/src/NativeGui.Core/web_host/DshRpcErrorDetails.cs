namespace JoinCode.Gui.WebHost;

/// <summary>失败详情占位对象（协议要求 details 为对象）</summary>
internal sealed class DshRpcErrorDetails;
/// <summary>流式端点失败项（如会话不存在）</summary>
internal sealed class DshStreamError {
    /// <summary>固定为 error</summary>
    public string Type { get; set; } = "error";
    /// <summary>失败体</summary>
    public DshStreamErrorBody Error { get; set; } = new();
}
