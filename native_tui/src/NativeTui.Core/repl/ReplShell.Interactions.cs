namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 交互（transcript/帮助/搜索/光标/建议）（partial；行为已迁入 InteractionController）。</summary>
public sealed partial class ReplShell
{
    private readonly InteractionController _interactionCtrl;
    internal TranscriptSnapshot BuildTranscriptSnapshot() => _interactionCtrl.BuildTranscriptSnapshot();
    private static bool IsBashHistoryEntry(string text) => InteractionController.IsBashHistoryEntry(text);
    private void HandleTranscriptKey(KeyPress key) => _interactionCtrl.HandleTranscriptKey(key);
    internal void ToggleTranscript() => _interactionCtrl.ToggleTranscript();
    private bool IsHelpTrigger(KeyPress key) => _interactionCtrl.IsHelpTrigger(key);
    private void OpenHelpPanel() => _interactionCtrl.OpenHelpPanel();
    private bool IsStopTaskTrigger(KeyPress key) => _interactionCtrl.IsStopTaskTrigger(key);
    private void StopRunningBackgroundTask() => _interactionCtrl.StopRunningBackgroundTask();
    private void HandleBackgroundTaskSelectionKey(KeyPress key) => _interactionCtrl.HandleBackgroundTaskSelectionKey(key);
    private void BeginBackgroundTaskSelection() => _interactionCtrl.BeginBackgroundTaskSelection();
    internal void ShowSelectedBackgroundTask() => _interactionCtrl.ShowSelectedBackgroundTask();
    private void HandleBackgroundTaskDetailKey(KeyPress key) => _interactionCtrl.HandleBackgroundTaskDetailKey(key);
    private void HandleHelpKey(KeyPress key) => _interactionCtrl.HandleHelpKey(key);
    internal void SyncTranscriptView() => _interactionCtrl.SyncTranscriptView();
    private void BeginOrCycleSearch() => _interactionCtrl.BeginOrCycleSearch();
    private void HandleSearchKey(KeyPress key) => _interactionCtrl.HandleSearchKey(key);
    private void HandleCursorNavKey(KeyPress key) => _interactionCtrl.HandleCursorNavKey(key);
    private void CopyToClipboard(string? text, string feedback) => _interactionCtrl.CopyToClipboard(text, feedback);
    private void BeginCursorNavigation() => _interactionCtrl.BeginCursorNavigation();
    private bool HandleSuggestionKey(KeyPress key) => _interactionCtrl.HandleSuggestionKey(key);
    private void NavigateHistory(int direction) => _interactionCtrl.NavigateHistory(direction);
    internal void FillInput(string text, bool cursorToStart) => _interactionCtrl.FillInput(text, cursorToStart);
    internal void UpdateSuggestions() => _interactionCtrl.UpdateSuggestions();
    private void UpdateAtSuggestions() => _interactionCtrl.UpdateAtSuggestions();
    private void UpdateShellSuggestions() => _interactionCtrl.UpdateShellSuggestions();
    }
