namespace JoinCode.Gui.WebHost;

/// <summary>流式端点失败体</summary>
internal sealed class DshStreamErrorBody {
    /// <summary>稳定错误码</summary>
    public string Code { get; set; } = "";
    /// <summary>面向人（和 AI）的说明</summary>
    public string Message { get; set; } = "";
    /// <summary>附加细节</summary>
    public JsonElement Details { get; set; }
}
