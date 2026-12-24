namespace JoinCode.Cli.Output;

/// <summary>
/// SDK 流式输入的 control_request（TASK142-B）— 形状取自基准侧
/// <c>entrypoints/sdk/controlSchemas.ts::SDKControlRequestSchema</c>。
/// <para>TASK148：<c>request</c> 不再展开成强类型 DTO，而是原样保留为 <c>JsonElement</c> ——
/// subtype 的字段（<c>mode</c> / <c>model</c> / <c>mcpServers</c>）归各自的
/// <see cref="ISdkControlHandler"/> 读，新增 subtype 不必回到共享 DTO 上加字段。</para>
/// </summary>
public sealed record SdkStreamControlRequest {
    /// <summary>消息类型（control_request）</summary>
    [System.Text.Json.Serialization.JsonPropertyName("type")]
    public string Type { get; init; } = string.Empty;

    /// <summary>请求 ID — 应答必须原样带回</summary>
    [System.Text.Json.Serialization.JsonPropertyName("request_id")]
    public RequestId? RequestId { get; init; }

    /// <summary>
    /// 请求体原名（含 <c>subtype</c> 及各子类型自己的字段）。解析器只读 <c>subtype</c> 用于
    /// 填 <see cref="SdkControlCommand.Subtype"/>，其余字段原样交给 handler。
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("request")]
    public System.Text.Json.JsonElement? Request { get; init; }
}

/// <summary>
/// 发给 SDK 客户端的控制应答 — 基准侧 <c>sendControlResponseSuccess</c>：
/// <c>{"type":"control_response","response":{"subtype":"success","request_id":"…","response":{}}}</c>；
/// 失败走 error 分支（<c>{subtype:"error", request_id, error}</c>，无 response 对象）。
/// </summary>
public sealed record SdkStreamControlResponse {
    /// <summary>消息类型</summary>
    [System.Text.Json.Serialization.JsonPropertyName("type")]
    public string Type => "control_response";

    /// <summary>应答体</summary>
    [System.Text.Json.Serialization.JsonPropertyName("response")]
    public required SdkStreamControlResponseBody Response { get; init; }

    /// <summary>
    /// 成功应答（空载荷，对齐基准 <c>response:{}</c>）— 用于 interrupt 这类没有返回值的指令。
    /// </summary>
    /// <param name="requestId">原请求 ID</param>
    /// <returns>应答消息</returns>
    public static SdkStreamControlResponse Success(RequestId requestId) => new() {
        Response = new SdkStreamControlResponseBody {
            Subtype = "success",
            RequestId = requestId,
            Response = new Dictionary<string, string>(),
        },
    };

    /// <summary>
    /// 成功应答 — 带回**实际生效**的权限模式。
    /// <para>为什么不返回空对象：bypass 受 settings.json 的 <c>disableBypassPermissionsMode</c> 安全闸管控，
    /// 被拦下时实际模式与请求值不同（bridge_serve 的 <c>permission_mode_changed</c> 同此语义）。
    /// 基准侧 <c>response</c> 是开放 record（<c>z.record</c>），带 <c>mode</c> 键合法。</para>
    /// </summary>
    /// <param name="requestId">原请求 ID</param>
    /// <param name="effectiveMode">实际生效模式</param>
    /// <returns>应答消息</returns>
    public static SdkStreamControlResponse Success(RequestId requestId, string effectiveMode) =>
        Success(requestId, "mode", effectiveMode);

    /// <summary>
    /// 成功应答 — 带回**实际生效**的某一个字段（键名由协议子类型决定：
    /// <c>set_permission_mode</c> 用 <c>mode</c>、<c>set_model</c> 用 <c>model</c>）。
    /// <para>基准侧 <c>response</c> 是开放 record（<c>z.record</c>），带任意键都合法；
    /// 之所以要带：客户端传的是别名或 <c>default</c>，不回解析后的真实值它就不知道自己换到了什么。</para>
    /// </summary>
    /// <param name="requestId">原请求 ID</param>
    /// <param name="key">字段名</param>
    /// <param name="value">实际生效值</param>
    /// <returns>应答消息</returns>
    public static SdkStreamControlResponse Success(RequestId requestId, string key, string value) => new() {
        Response = new SdkStreamControlResponseBody {
            Subtype = "success",
            RequestId = requestId,
            Response = new Dictionary<string, string> { [key] = value },
        },
    };

    /// <summary>失败应答 — 基准侧 error 分支（带可读原因，客户端据此修正请求）。</summary>
    /// <param name="requestId">原请求 ID</param>
    /// <param name="error">失败原因</param>
    /// <returns>应答消息</returns>
    public static SdkStreamControlResponse Failure(RequestId requestId, string error) => new() {
        Response = new SdkStreamControlResponseBody {
            Subtype = "error",
            RequestId = requestId,
            Error = error,
        },
    };
}

/// <summary>控制应答体。</summary>
public sealed record SdkStreamControlResponseBody {
    /// <summary>应答子类型（success/error）</summary>
    [System.Text.Json.Serialization.JsonPropertyName("subtype")]
    public string Subtype { get; init; } = "success";

    /// <summary>原请求 ID</summary>
    [System.Text.Json.Serialization.JsonPropertyName("request_id")]
    public required RequestId RequestId { get; init; }

    /// <summary>成功时的响应载荷（基准侧为 <c>{}</c>；本仓成功时带实际生效模式）</summary>
    [System.Text.Json.Serialization.JsonPropertyName("response")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Response { get; init; }

    /// <summary>失败原因（仅 error 分支写；基准侧 <c>ControlErrorResponseSchema.error</c>）</summary>
    [System.Text.Json.Serialization.JsonPropertyName("error")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; init; }
}
