namespace JoinCode.Gui.WebHost;

/// <summary>
/// DSH 前端宿主协议（ADR 0143）：从 dsh-client-connection 抓包确认的 JSON 信封。
/// 一元调用: POST /api/{method} 请求 <c>{type:"client-request", rpcId, method, payload:{args}}</c>
/// 响应: <c>{type:"server-response", rpcId, result:{ok:true, value}}</c> 或
/// <c>{..., result:{ok:false, error:{code, message, details}}}</c>。
/// </summary>
internal sealed class DshRpcRequest {
    /// <summary>固定为 client-request</summary>
    public string Type { get; set; } = "";
    /// <summary>请求关联 ID（响应原样回填）</summary>
    public string RpcId { get; set; } = "";
    /// <summary>方法名，形如 session/list</summary>
    public string Method { get; set; } = "";
    /// <summary>载荷（args 为方法参数）</summary>
    public DshRpcRequestPayload? Payload { get; set; }
}
