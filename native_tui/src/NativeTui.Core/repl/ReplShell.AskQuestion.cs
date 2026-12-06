namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 问答交互（partial；行为已迁入 AskQuestionController）。</summary>
public sealed partial class ReplShell
{
    private readonly AskQuestionController _askCtrl;
    public TuiAskResult AskUserQuestions(IReadOnlyList<TuiAskQuestion> questions, CancellationToken cancellationToken = default) => _askCtrl.AskUserQuestions(questions, cancellationToken);
    public void RequestAskQuestionCancel() => _askCtrl.RequestAskQuestionCancel();
    public void BeginAskQuestions(IReadOnlyList<TuiAskQuestion> questions) => _askCtrl.BeginAskQuestions(questions);
    private void CompleteAskQuestions(Action<AskQuestionCoordinator> complete) => _askCtrl.CompleteAskQuestions(complete);
    internal void CheckAskQuestionInterrupt() => _askCtrl.CheckAskQuestionInterrupt();

    private sealed class AskQuestionController(ReplShell host)
    {
    public TuiAskResult AskUserQuestions(IReadOnlyList<TuiAskQuestion> questions, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return TuiAskResult.CancelledResult;

        BeginAskQuestions(questions);
        using var registration = cancellationToken.Register(RequestAskQuestionCancel);
        return host._dialogs.AskQuestions.Wait().GetAwaiter().GetResult();  // style-allow: sync-block — REPL 输入同步契约: UI 线程同步等待对话框结果
    }

    public void RequestAskQuestionCancel() => host._uiState.AskQuestionCancelRequested = true;

    public void BeginAskQuestions(IReadOnlyList<TuiAskQuestion> questions)
    {
        host._uiState.AskQuestionCancelRequested = false;
        host._dialogs.AskQuestions.Begin(questions);
        host.AddMessage(new AskQuestionDialogItem(host._dialogs.AskQuestions));
    }

    public void CompleteAskQuestions(Action<AskQuestionCoordinator> complete)
    {
        complete(host._dialogs.AskQuestions);
        host.RemoveDialogItem<AskQuestionDialogItem>();
    }

    public void CheckAskQuestionInterrupt()
    {
        if (!host._dialogs.AskQuestions.IsPending)
            return;

        if (host._uiState.AskQuestionCancelRequested)
        {
            host._uiState.AskQuestionCancelRequested = false;
            CompleteAskQuestions(coordinator => coordinator.Cancel());
            return;
        }

        if (host.AskQuestionInterruptProbe?.Invoke() != true)
            return;

        CompleteAskQuestions(coordinator => coordinator.Defer());
    }
    }
}
