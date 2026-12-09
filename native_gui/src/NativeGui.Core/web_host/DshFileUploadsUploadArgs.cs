namespace JoinCode.Gui.WebHost;

/// <summary>fileUploads/upload 参数（前端 lookup 字段 agentId 即会话/代理 ID；request 包裹 data+name）</summary>
internal sealed class DshFileUploadsUploadArgs {
    /// <summary>目标会话/代理</summary>
    public string AgentId { get; set; } = "";
    /// <summary>上传请求体</summary>
    public DshFileUploadRequest? Request { get; set; }
}
