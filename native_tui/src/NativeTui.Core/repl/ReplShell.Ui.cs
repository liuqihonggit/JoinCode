namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 状态/UI 编排（partial；行为已迁入 UiStateController）。</summary>
public sealed partial class ReplShell
{
    private readonly UiStateController _uiStateCtrl;
    internal void SetInputMode(InputMode mode) => _uiStateCtrl.SetInputMode(mode);
    private void HandleExitCtrlD() => _uiStateCtrl.HandleExitCtrlD();
    private void HandleExitCtrlC() => _uiStateCtrl.HandleExitCtrlC();
    public void PostInfo(string text) => _uiStateCtrl.PostInfo(text);
    internal void AddMessage(IScrollItem item) => _uiStateCtrl.AddMessage(item);
    private void InsertAtCursor(string insertion) => _uiStateCtrl.InsertAtCursor(insertion);
    internal void ScrollMain(int rows) => _uiStateCtrl.ScrollMain(rows);
    private void EnterInlineBrowse() => _uiStateCtrl.EnterInlineBrowse();
    private void ExitInlineBrowse() => _uiStateCtrl.ExitInlineBrowse();
    internal void CopyLastAssistantMessage() => _uiStateCtrl.CopyLastAssistantMessage();
    internal void ToggleLastThinking() => _uiStateCtrl.ToggleLastThinking();
    private static int IndexOfItem(IReadOnlyList<IScrollItem> items, IScrollItem? target) => UiStateController.IndexOfItem(items, target);
    internal void CyclePermissionMode() => _uiStateCtrl.CyclePermissionMode();
    private bool ShouldPromptIdleReturn(string text) => _uiStateCtrl.ShouldPromptIdleReturn(text);
    private void BeginIdleReturn(string text, string expanded) => _uiStateCtrl.BeginIdleReturn(text, expanded);
    private void HandleIdleReturnKey(KeyPress key) => _uiStateCtrl.HandleIdleReturnKey(key);
    public void AddStartupLine(string line, StartupLineKind kind = StartupLineKind.Status) => _uiStateCtrl.AddStartupLine(line, kind);
    internal bool TryRetireStartupLine(string text) => _uiStateCtrl.TryRetireStartupLine(text);
    private void SyncStatusLine() => _uiStateCtrl.SyncStatusLine();
    public void TogglePromptContext(PromptContextItem? target = null) => _uiStateCtrl.TogglePromptContext(target);

    private sealed class UiStateController(ReplShell host)
    {
    public void SetInputMode(InputMode mode)
    {
        host._hostState.InputMode = mode;
        host._collab.View.InputMode = mode;
        host._shellState.Items = null;
        host._shellState.Index = 0;
    }

    public void HandleExitCtrlD()
    {
        var now = host.EscClock();
        if (host._uiState.LastCtrlDExitMs != 0 && now - host._uiState.LastCtrlDExitMs <= ExitConfirmWindowMs)
        {
            host._uiState.LastCtrlDExitMs = 0;
            host._renderState.Running = false;
            return;
        }

        host._uiState.LastCtrlDExitMs = now;
        host._hostState.Notifications.Enqueue("再按一次 ctrl+d 退出", timeout: TimeSpan.FromMilliseconds(ExitConfirmWindowMs));
    }

    public void HandleExitCtrlC()
    {
        var now = host.EscClock();
        if (host._uiState.LastCtrlCExitMs != 0 && now - host._uiState.LastCtrlCExitMs <= ExitConfirmWindowMs)
        {
            host._uiState.LastCtrlCExitMs = 0;
            host._renderState.Running = false;
            return;
        }

        host._uiState.LastCtrlCExitMs = now;
        host._hostState.Notifications.Enqueue("再按一次 ctrl+c 退出", timeout: TimeSpan.FromMilliseconds(ExitConfirmWindowMs));
    }

    public void PostInfo(string text) => AddMessage(new AssistantMessageItem(text));

    public void AddMessage(IScrollItem item) =>
        host._collab.View.Messages.Insert(host._collab.View.Messages.Count - 1, item);

    public void InsertAtCursor(string insertion)
    {
        var cursor = Math.Clamp(host._inputState.Input.CursorCol, 0, host._inputState.Input.Text.Length);
        var replaced = $"{host._inputState.Input.Text[..cursor]}{insertion}{host._inputState.Input.Text[cursor..]}";
        host._uiState.ProgrammaticFill = true;
        host._inputState.Input.ReplaceAt(replaced, cursor + insertion.Length);
    }

    public void ScrollMain(int rows)
    {
        if (!host._renderState.Inline)
        {
            host._collab.View.Messages.ScrollBy(rows);
            return;
        }

        if (!host._renderState.InlineBrowse)
        {
            if (rows >= 0)
            {
                return;
            }

            EnterInlineBrowse();
            host._renderState.InlineBrowsePendingWheel += rows;
            return;
        }

        host._collab.View.Messages.ScrollBy(rows);
        if (host._collab.View.Messages.ScrollTop >= host._collab.View.Messages.MaxScroll)
        {
            ExitInlineBrowse();
        }
    }

    public void EnterInlineBrowse()
    {
        if (host._renderState.InlineBrowse)
        {
            return;
        }

        host._renderState.InlineBrowse = true;
        host._collab.View.Messages.ScrollToBottom();
    }

    public void ExitInlineBrowse()
    {
        if (!host._renderState.InlineBrowse)
        {
            return;
        }

        host._renderState.InlineBrowse = false;
        host._renderState.InlineBrowsePendingWheel = 0;
        host._collab.View.Messages.ScrollToBottom();
        host._renderState.ForceFullReset = true;
    }

    public void CopyLastAssistantMessage()
    {
        if (host._callbacks.CopyToClipboard is null)
        {
            return;
        }

        var last = host._collab.View.Messages.Items.OfType<AssistantMessageItem>().LastOrDefault();
        if (last is null)
        {
            return;
        }

        host._callbacks.CopyToClipboard(last.Text);
        PostInfo("已复制到剪贴板");
    }

    public void ToggleLastThinking()
    {
        var items = host._collab.View.Messages.Items;
        var markdownIndex = IndexOfItem(items, items.OfType<MarkdownMessageItem>().LastOrDefault(m => m.ThinkingContent is { Length: > 0 }));
        var plainIndex = IndexOfItem(items, items.OfType<AssistantMessageItem>().LastOrDefault(m => m.ThinkingContent is { Length: > 0 }));
        if (markdownIndex < 0 && plainIndex < 0)
        {
            return;
        }

        if (markdownIndex > plainIndex)
        {
            ((MarkdownMessageItem)items[markdownIndex]).ToggleThinking();
        }
        else
        {
            ((AssistantMessageItem)items[plainIndex]).ToggleThinking();
        }
    }

    public static int IndexOfItem(IReadOnlyList<IScrollItem> items, IScrollItem? target) {
        if (target is null)
            return -1;
        for (var i = items.Count - 1; i >= 0; i--) {
            if (ReferenceEquals(items[i], target))
                return i;
        }
        return -1;
    }

    public void CyclePermissionMode()
    {
        var next = PermissionModeCycler.Next(host._collab.View.Footer.Mode, host._driver.BypassAvailable);
        host._engine.SetPermissionMode(PermissionModeInfo.ToValue(next));
    }

    public bool ShouldPromptIdleReturn(string text) =>
        !host._uiState.IdleReturnNever
        && host._uiState.LastTurnCompletionMs >= 0
        && !text.StartsWith('/')
        && host._collab.TokenUsage.InputTokens >= host._uiState.IdleReturnTokenThreshold
        && host.IdleClock() - host._uiState.LastTurnCompletionMs >= host._uiState.IdleReturnThresholdMinutes * 60_000L;

    public void BeginIdleReturn(string text, string expanded)
    {
        host.DismissSuggestionsForDialog();
        host._dialogs.IdleReturnPendingInput = (text, expanded);
        var idleMinutes = (host.IdleClock() - host._uiState.LastTurnCompletionMs) / 60_000.0;
        host._dialogs.IdleReturnDialog = new IdleReturnDialog(idleMinutes, host._collab.TokenUsage.InputTokens);
        AddMessage(host._dialogs.IdleReturnDialog);
    }

    public void HandleIdleReturnKey(KeyPress key)
    {
        if (host._dialogs.IdleReturnDialog is not { } dialog)
        {
            return;
        }

        dialog.TryHandleKey(key);
        if (!dialog.IsClosed)
        {
            return;
        }

        var action = dialog.SelectedAction ?? IdleReturnAction.Dismiss;
        var pending = host._dialogs.IdleReturnPendingInput ?? (string.Empty, string.Empty);
        host._dialogs.IdleReturnPendingInput = null;
        host._dialogs.IdleReturnDialog = null;
        host.RemoveDialogItem<IdleReturnDialog>();
        if (action == IdleReturnAction.Dismiss)
        {
            // 基准 REPL.tsx:4822-4825 — dismiss = setInputValue(pending.input)：恢复输入框文本，
            // 提交动作丢弃（用户可编辑后重新提交）
            host.FillInput(pending.Display, cursorToStart: false);
            return;
        }

        if (action == IdleReturnAction.Never)
        {
            host._uiState.IdleReturnNever = true;
        }

        // D8 接线（G3 引擎新会话）— Clear 动作：引擎清对话上下文（EngineTurnClient →
        /// IChatService.ClearHistoryAsync，下回合前串行生效）+ 滚动区清空（保留 banner/spinner
        /// 不变式）+ token 记账归零（footer 引用共享原地重置），再重发暂存提交
        if (action == IdleReturnAction.Clear)
        {
            host._engine.StartNewConversation();
            host.ClearMessagesExceptBannerAndSpinner();
            host._collab.TokenUsage.Reset();
        }

        host.SubmitCore(pending.Display, pending.Expanded, skipIdleCheck: true);
    }

    public void AddStartupLine(string line, StartupLineKind kind = StartupLineKind.Status) =>
        host._hostState.StartupLines.Add((line, kind));

    public bool TryRetireStartupLine(string text)
    {
        var index = -1;
        for (var i = 0; i < host._collab.View.Messages.Count; i++)
        {
            if (host._collab.View.Messages.Items[i] is StartupLineItem item && item.Text == text)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return false;
        }

        var (cols, terminalRows) = host._sizeSource.Current;
        // 帧实际占 内容高 + 1 物理行：inline 每行收尾的 CRLF 会多产出一行空行（光标落点），
        // 故"整帧仍在视口内"要求 内容高 + 1 <= 终端行数。恰好填满时顶行已被这条尾随换行顶进
        // scrollback（真机同此），此时撤除会试图改写不可达行 → 行号错位残影。
        if (host._collab.View.MeasureContentHeight(cols) + 1 > terminalRows)
        {
            return false;
        }

        host._collab.View.Messages.RemoveAt(index);
        return true;
    }

    public void SyncStatusLine()
    {
        if (host._hostState.StatusLineTemplate is null)
        {
            return;
        }

        var tokens = host._collab.View.Footer.Tokens is { } tracker
            ? $"{tracker.InputTokens / 1000}k/{tracker.ContextLimitTokens / 1000 ?? 200}k"
            : null;
        var statusLine = StatusLineTemplateRenderer.Render(
            host._hostState.StatusLineTemplate,
            model: host._callbacks.StatusLineModelProvider?.Invoke(),
            tokens: tokens,
            mode: host._collab.View.Footer.Mode.ToString().ToLowerInvariant(),
            time: DateTime.Now.ToString("HH:mm"));
        host._collab.View.Footer = host._collab.View.Footer with { StatusLine = statusLine };
    }

    public void TogglePromptContext(PromptContextItem? target = null)
    {
        // transcript 激活时再触发 = 关闭（切换语义；展开态保持 — 再进仍见全文）
        if (host._transcript.IsActive)
        {
            host.ToggleTranscript();
            return;
        }

        var item = target ?? host._collab.View.Messages.Items.OfType<PromptContextItem>().LastOrDefault();
        if (item is null)
        {
            host._hostState.Notifications.Enqueue("本轮尚未注入提示词 — 发送一条消息后可查看", timeout: TimeSpan.FromSeconds(3));
            return;
        }

        foreach (var promptItem in host._collab.View.Messages.Items.OfType<PromptContextItem>())
        {
            promptItem.Expanded = ReferenceEquals(promptItem, item);
        }

        host.ToggleTranscript();
        if (host._transcript.IsActive)
        {
            host._transcript.ScrollTo(0);
        }
    }
    }
}
