namespace JoinCode.Gui.WebHost;

/// <summary>
/// <c>user-questions/request</c> 的前端载荷（dsh-client-ui-user-questions 问题卡片消费
/// <c>questions[{id,question,detail?,header?,options?,multiSelect?}]</c>）。Gateway 转发前会剥掉
/// agent/signal，宿主只发纯 JSON 字段。
/// </summary>
internal sealed class DshUserQuestionRequest {
    /// <summary>问题列表（1-4 个，id 在本次请求内唯一）</summary>
    public List<DshUserQuestion> Questions { get; set; } = [];
}
