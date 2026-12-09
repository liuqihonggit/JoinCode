namespace JoinCode.Gui.WebHost;

/// <summary><c>userQuestions/answer</c> 参数（agent 作用域：{agentId, callId, answer}）</summary>
internal sealed class DshUserQuestionsAnswerArgs {
    /// <summary>会话 ID</summary>
    public string AgentId { get; set; } = "";
    /// <summary>工具调用 ID</summary>
    public string CallId { get; set; } = "";
    /// <summary>完整答案批次</summary>
    public DshUserQuestionAnswerBatch? Answer { get; set; }
}
