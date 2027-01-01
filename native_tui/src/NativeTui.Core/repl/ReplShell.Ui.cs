namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 状态/UI 编排（partial；行为已迁入 UiStateController）。</summary>
public sealed partial class ReplShell
{
    private UiStateController _uiStateCtrl;
    internal void SetInputMode(InputMode mode) => _uiStateCtrl.SetInputMode(mode);
    internal void HandleExitCtrlD() => _uiStateCtrl.HandleExitCtrlD();
    internal void HandleExitCtrlC() => _uiStateCtrl.HandleExitCtrlC();
    public void PostInfo(string text) => _uiStateCtrl.PostInfo(text);
    internal void AddMessage(IScrollItem item) => _uiStateCtrl.AddMessage(item);
    internal void InsertAtCursor(string insertion) => _uiStateCtrl.InsertAtCursor(insertion);
    internal void ScrollMain(int rows) => _uiStateCtrl.ScrollMain(rows);
    internal void ScrollMainToBottom() => _uiStateCtrl.ScrollMainToBottom();
    internal void EnterInlineBrowse() => _uiStateCtrl.EnterInlineBrowse();
    internal void ExitInlineBrowse() => _uiStateCtrl.ExitInlineBrowse();
    internal void CopyLastAssistantMessage() => _uiStateCtrl.CopyLastAssistantMessage();
    internal void ToggleLastThinking() => _uiStateCtrl.ToggleLastThinking();
    private static int IndexOfItem(IReadOnlyList<IScrollItem> items, IScrollItem? target) => UiStateController.IndexOfItem(items, target);
    internal void CyclePermissionMode() => _uiStateCtrl.CyclePermissionMode();
    internal bool ShouldPromptIdleReturn(string text) => _uiStateCtrl.ShouldPromptIdleReturn(text);
    internal void BeginIdleReturn(string text, string expanded) => _uiStateCtrl.BeginIdleReturn(text, expanded);
    internal void HandleIdleReturnKey(KeyPress key) => _uiStateCtrl.HandleIdleReturnKey(key);
    public void AddStartupLine(string line, StartupLineKind kind = StartupLineKind.Status) => _uiStateCtrl.AddStartupLine(line, kind);
    internal bool TryRetireStartupLine(string text) => _uiStateCtrl.TryRetireStartupLine(text);
    internal void SyncStatusLine() => _uiStateCtrl.SyncStatusLine();
    public void TogglePromptContext(PromptContextItem? target = null) => _uiStateCtrl.TogglePromptContext(target);
}
