namespace JoinCode.Gui.WebHost;

/// <summary>会话日志的审批审计事件 <c>approval/decided</c>（词汇表 allowed-once/rejected/cancelled/unavailable）</summary>
internal sealed class DshApprovalDecidedData {
    /// <summary>与 approval/asked 相同的审批请求 ID</summary>
    public string Id { get; set; } = "";
    /// <summary>判定结果（allowed-once 是唯一放行值）</summary>
    public string Outcome { get; set; } = "";
}
