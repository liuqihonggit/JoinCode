namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 问答交互（partial；行为已迁入 AskQuestionController）。</summary>
public sealed partial class ReplShell
{
    private readonly AskQuestionController _askCtrl;
    public TuiAskResult AskUserQuestions(IReadOnlyList<TuiAskQuestion> questions, CancellationToken cancellationToken = default) => _askCtrl.AskUserQuestions(questions, cancellationToken);
    public void RequestAskQuestionCancel() => _askCtrl.RequestAskQuestionCancel();
    public void BeginAskQuestions(IReadOnlyList<TuiAskQuestion> questions) => _askCtrl.BeginAskQuestions(questions);
    internal void CompleteAskQuestions(Action<AskQuestionCoordinator> complete) => _askCtrl.CompleteAskQuestions(complete);
    internal void CheckAskQuestionInterrupt() => _askCtrl.CheckAskQuestionInterrupt();
}
