namespace JoinCode.Gui.WebHost;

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
