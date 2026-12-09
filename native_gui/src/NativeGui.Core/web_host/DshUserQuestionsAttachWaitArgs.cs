namespace JoinCode.Gui.WebHost;

/// <summary><c>userQuestions/attachWait</c> 流参数（agent 作用域：{agentId, callId}）</summary>
internal sealed class DshUserQuestionsAttachWaitArgs {
    /// <summary>会话 ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>工具调用 ID</summary>
    public string CallId { get; set; } = "";
}
