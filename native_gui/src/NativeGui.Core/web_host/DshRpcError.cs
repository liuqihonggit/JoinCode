namespace JoinCode.Gui.WebHost;

/// <summary>失败详情（code 为稳定错误码，details 必须为对象）</summary>
internal sealed class DshRpcError {
    /// <summary>稳定错误码</summary>
    public string Code { get; set; } = "";
    /// <summary>人类可读信息</summary>
    public string Message { get; set; } = "";
    /// <summary>附加细节</summary>
    public JsonElement Details { get; set; }
}
