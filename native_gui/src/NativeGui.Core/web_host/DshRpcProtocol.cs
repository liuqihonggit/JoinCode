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
/// <summary>请求载荷</summary>
internal sealed class DshRpcRequestPayload {
    /// <summary>方法参数（各方法自定义形状）</summary>
    public JsonElement Args { get; set; }
}
/// <summary>一元调用响应信封</summary>
internal sealed class DshRpcResponse {
    /// <summary>固定为 server-response</summary>
    public string Type { get; set; } = "server-response";
    /// <summary>与请求一致的 rpcId</summary>
    public string RpcId { get; set; } = "";
    /// <summary>结果分支</summary>
    public DshRpcResult Result { get; set; } = new();
}
/// <summary>响应结果（成功带 value，失败带 error）</summary>
internal sealed class DshRpcResult {
    /// <summary>是否成功</summary>
    public bool Ok { get; set; }
    /// <summary>成功值（null 表示 DSH wire 的 undefined：省略 value 键，前端按 undefined 解码）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Value { get; set; }
    /// <summary>失败详情</summary>
    public DshRpcError? Error { get; set; }
    /// <summary>
    /// 二进制附件（不参与 JSON 序列化）：宿主转 multipart/form-data 时作为 Blob 部件，
    /// value 对应路径写 null 占位，前端 parseBinaryResponse 回填 Uint8Array。
    /// </summary>
    [JsonIgnore]
    public DshRpcBinaryAttachment? Binary { get; set; }
}
/// <summary>一元响应中的二进制附件（path 指向 value 内 null 占位字段）</summary>
internal sealed class DshRpcBinaryAttachment(string[] path, byte[] bytes) {
    /// <summary>在 value 中的字段路径（如 ["data"]）</summary>
    public string[] Path { get; } = path;
    /// <summary>原始字节</summary>
    public byte[] Bytes { get; } = bytes;
}
/// <summary>multipart 响应元数据（JSON 信封 + 附件清单；字段名与 DSH gateway 一致）</summary>
internal sealed class DshRpcMultipartMetadata {
    /// <summary>固定为 server-response</summary>
    public string Type { get; set; } = "server-response";
    /// <summary>与请求一致的 rpcId</summary>
    public string RpcId { get; set; } = "";
    /// <summary>结果分支（Value 内保留 null 占位）</summary>
    public DshRpcResult Result { get; set; } = new();
    /// <summary>附件清单</summary>
    public List<DshRpcAttachmentRef> Attachments { get; set; } = [];
}
/// <summary>multipart 附件引用（part 为 Blob 字段名）</summary>
internal sealed class DshRpcAttachmentRef {
    /// <summary>value 内字段路径</summary>
    public string[] Path { get; set; } = [];
    /// <summary>编码方式，恒为 bytes</summary>
    public string Codec { get; set; } = "bytes";
    /// <summary>Blob 部件名（如 bytes-0）</summary>
    public string Part { get; set; } = "";
}
/// <summary>失败详情（code 为稳定错误码，details 必须为对象）</summary>
internal sealed class DshRpcError {
    /// <summary>稳定错误码</summary>
    public string Code { get; set; } = "";
    /// <summary>人类可读信息</summary>
    public string Message { get; set; } = "";
    /// <summary>附加细节</summary>
    public JsonElement Details { get; set; }
}
/// <summary>WebSocket 流打开请求（/api/remote.mux）</summary>
internal sealed class DshStreamOpen {
    /// <summary>固定为 open</summary>
    public string Type { get; set; } = "";
    /// <summary>流 ID（服务端在 item 中回填）</summary>
    public string StreamId { get; set; } = "";
    /// <summary>端点名，如 $events / workspace/follow / session/follow</summary>
    public string Endpoint { get; set; } = "";
    /// <summary>载荷</summary>
    public DshRpcRequestPayload? Payload { get; set; }
}
/// <summary>WebSocket 流数据项</summary>
internal sealed class DshStreamItem {
    /// <summary>固定为 item</summary>
    public string Type { get; set; } = "item";
    /// <summary>流 ID</summary>
    public string StreamId { get; set; } = "";
    /// <summary>项值（ready / baseline / snapshot / emit / error 等）</summary>
    public JsonElement Value { get; set; }
}
/// <summary>§events 就绪项</summary>
internal sealed class DshEventsReady {
    /// <summary>固定为 ready</summary>
    public string Type { get; set; } = "ready";
    /// <summary>客户端标识</summary>
    public string ClientId { get; set; } = "";
    /// <summary>宿主信息</summary>
    public DshHostInfo Host { get; set; } = new();
}
/// <summary>宿主信息</summary>
internal sealed class DshHostInfo {
    /// <summary>用户主目录</summary>
    public string Home { get; set; } = "";
}
/// <summary>
/// $events 流上的 waterfall 帧（宿主→前端）。前端 dsh-api-gateway parseRemoteEventFrame 硬校验：
/// 必须且只能含 type/event/eventId/agentId/request 五键；request 禁含 agent/signal（前端 dispatchWaterfall 自行注入）。
/// </summary>
internal sealed class DshWaterfallFrame {
    /// <summary>固定为 waterfall</summary>
    public string Type { get; set; } = "waterfall";
    /// <summary>事件名（如 approval/request）</summary>
    public string Event { get; set; } = "";
    /// <summary>本次请求的关联 ID（回帖 $events/result 用）</summary>
    public string EventId { get; set; } = "";
    /// <summary>目标 Agent/会话身份（前端按此路由到对应会话 scope 的监听器）</summary>
    public string AgentId { get; set; } = "";
    /// <summary>请求载荷（事件专属结构；approval 为 toolName/reason/callId?）</summary>
    public JsonElement Request { get; set; }
}
/// <summary>$events/result 回帖参数（前端→宿主，POST /api/$events/result）</summary>
internal sealed class DshEventsResultArgs {
    /// <summary>$events 就绪帧下发的 clientId</summary>
    public string ClientId { get; set; } = "";
    /// <summary>waterfall 帧的 eventId</summary>
    public string EventId { get; set; } = "";
    /// <summary>监听器处理结果</summary>
    public DshEventOutcome? Outcome { get; set; }
}
/// <summary>waterfall 监听器处理结果（kind=next 表示无人处理；result 携带决策值；rejected 表示监听器抛错）</summary>
internal sealed class DshEventOutcome {
    /// <summary>next / result / rejected</summary>
    public string Kind { get; set; } = "";
    /// <summary>决策值（approval 域为 allowed-once / rejected）</summary>
    public JsonElement? Value { get; set; }
    /// <summary>rejected 时的错误信息</summary>
    public DshEventErrorBody? Error { get; set; }
}
/// <summary>rejected 错误体（前端 projectRemoteEventRejection 投影）</summary>
internal sealed class DshEventErrorBody {
    /// <summary>错误名</summary>
    public string Name { get; set; } = "Error";
    /// <summary>错误消息</summary>
    public string Message { get; set; } = "";
    /// <summary>稳定错误码（可选）</summary>
    public string? Code { get; set; }
}
/// <summary>$events/result 回帖响应（前端只看 ok，无业务载荷）</summary>
internal sealed class DshEventsResultValue;
/// <summary>
/// $events 流上的取消帧（宿主→前端）：告知该 waterfall 已结算/取消，前端停止等待并关闭卡片。
/// 对齐 DSH gateway finishRemoteEvent 在每次结算后下发 <c>{type:"cancel", eventId}</c>。
/// </summary>
internal sealed class DshWaterfallCancelFrame {
    /// <summary>固定为 cancel</summary>
    public string Type { get; set; } = "cancel";
    /// <summary>已结算的 waterfall 关联 ID</summary>
    public string EventId { get; set; } = "";
}
/// <summary>一元调用结果工厂（成功/失败信封的唯一构造点）</summary>
internal static class DshRpcResults {
    /// <summary>构造成功信封</summary>
    internal static DshRpcResult Ok(JsonElement value) => new() { Ok = true, Value = value };

    /// <summary>构造带二进制附件的成功信封（宿主以 multipart 返回）</summary>
    internal static DshRpcResult Ok(JsonElement value, DshRpcBinaryAttachment binary) =>
        new() { Ok = true, Value = value, Binary = binary };

    /// <summary>构造失败信封（details 恒为对象，前端按对象解析）</summary>
    internal static DshRpcResult Fail(string code, string message) => new() {
        Ok = false,
        Error = new DshRpcError {
            Code = code,
            Message = message,
            Details = JsonSerializer.SerializeToElement(new DshRpcErrorDetails(), DshJsonContext.Default.DshRpcErrorDetails),
        },
    };
}
/// <summary>DSH 生成的远程契约：具名参数统一收在 request 下（生成器里 wire="request"）</summary>
internal sealed class DshRequestEnvelope<TRequest> where TRequest : new() {
    /// <summary>参数体</summary>
    public TRequest Request { get; set; } = new();
}
/// <summary>失败详情占位对象（协议要求 details 为对象）</summary>
internal sealed class DshRpcErrorDetails;
/// <summary>流式端点失败项（如会话不存在）</summary>
internal sealed class DshStreamError {
    /// <summary>固定为 error</summary>
    public string Type { get; set; } = "error";
    /// <summary>失败体</summary>
    public DshStreamErrorBody Error { get; set; } = new();
}
/// <summary>流式端点失败体</summary>
internal sealed class DshStreamErrorBody {
    /// <summary>稳定错误码</summary>
    public string Code { get; set; } = "";
    /// <summary>面向人（和 AI）的说明</summary>
    public string Message { get; set; } = "";
    /// <summary>附加细节</summary>
    public JsonElement Details { get; set; }
}
