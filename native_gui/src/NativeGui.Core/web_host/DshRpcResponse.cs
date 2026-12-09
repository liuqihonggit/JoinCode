namespace JoinCode.Gui.WebHost;

/// <summary>一元调用响应信封</summary>
internal sealed class DshRpcResponse {
    /// <summary>固定为 server-response</summary>
    public string Type { get; set; } = "server-response";
    /// <summary>与请求一致的 rpcId</summary>
    public string RpcId { get; set; } = "";
    /// <summary>结果分支</summary>
    public DshRpcResult Result { get; set; } = new();
}
