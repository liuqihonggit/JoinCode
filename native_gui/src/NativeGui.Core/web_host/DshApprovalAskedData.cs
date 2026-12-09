namespace JoinCode.Gui.WebHost;

/// <summary>
/// 会话日志的审批审计事件 <c>approval/asked</c>（对齐 DSH dsh-user-approval：审批请求必须先落审计，
/// 且与 <see cref="DshApprovalDecidedData"/> 成对、被 turn/start…turn/end 包住，否则回放时是崩溃残尾）。
/// </summary>
internal sealed class DshApprovalAskedData {
    /// <summary>审批请求 ID（与 waterfall 帧的 eventId 无关，审计对内部自洽）</summary>
    public string Id { get; set; } = "";
    /// <summary>请求审批的工具名（不可为空）</summary>
    public string ToolName { get; set; } = "";
    /// <summary>关联的工具调用 ID（可选）</summary>
    public string? CallId { get; set; }
    /// <summary>人类可读原因（可选）</summary>
    public string? Reason { get; set; }
}
