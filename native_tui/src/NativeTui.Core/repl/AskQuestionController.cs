namespace NativeTui.Core.Repl;

/// <summary>问答交互控制器 — 从 ReplShell 提取的独立顶层类（提取类）。</summary>
internal sealed class AskQuestionController(ReplShell host) {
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
