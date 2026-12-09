namespace JoinCode.Gui.WebHost;

/// <summary>
/// 答案批次（<c>$events/result</c> 的 <c>outcome.value</c>，也是 <c>userQuestions/answer</c> 的 answer 参数）：
/// 每个问题一项，selected 为标签数组，custom 为用户自填文本（可省）。
/// </summary>
internal sealed class DshUserQuestionAnswerBatch {
    /// <summary>答案项</summary>
    public List<DshUserQuestionAnswerItem> Answers { get; set; } = [];
}
