namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 交互（transcript/帮助/搜索/光标/建议）（partial；行为已迁入 InteractionController）。</summary>
public sealed partial class ReplShell
{
    private InteractionController _interactionCtrl;
    internal TranscriptSnapshot BuildTranscriptSnapshot() => _interactionCtrl.BuildTranscriptSnapshot();
    internal static bool IsBashHistoryEntry(string text) => InteractionController.IsBashHistoryEntry(text);
    internal void HandleTranscriptKey(KeyPress key) => _interactionCtrl.HandleTranscriptKey(key);
    internal void ToggleTranscript() => _interactionCtrl.ToggleTranscript();
    internal bool IsHelpTrigger(KeyPress key) => _interactionCtrl.IsHelpTrigger(key);
    internal void OpenHelpPanel() => _interactionCtrl.OpenHelpPanel();
    internal bool IsStopTaskTrigger(KeyPress key) => _interactionCtrl.IsStopTaskTrigger(key);
    internal void StopRunningBackgroundTask() => _interactionCtrl.StopRunningBackgroundTask();
    internal void HandleBackgroundTaskSelectionKey(KeyPress key) => _interactionCtrl.HandleBackgroundTaskSelectionKey(key);
    internal void BeginBackgroundTaskSelection() => _interactionCtrl.BeginBackgroundTaskSelection();
    internal void ShowSelectedBackgroundTask() => _interactionCtrl.ShowSelectedBackgroundTask();
    internal void HandleBackgroundTaskDetailKey(KeyPress key) => _interactionCtrl.HandleBackgroundTaskDetailKey(key);
    internal void HandleHelpKey(KeyPress key) => _interactionCtrl.HandleHelpKey(key);
    internal void SyncTranscriptView() => _interactionCtrl.SyncTranscriptView();
    internal void BeginOrCycleSearch() => _interactionCtrl.BeginOrCycleSearch();
    internal void HandleSearchKey(KeyPress key) => _interactionCtrl.HandleSearchKey(key);
    internal void HandleCursorNavKey(KeyPress key) => _interactionCtrl.HandleCursorNavKey(key);
    internal void CopyToClipboard(string? text, string feedback) => _interactionCtrl.CopyToClipboard(text, feedback);
    internal void BeginCursorNavigation() => _interactionCtrl.BeginCursorNavigation();
    internal bool HandleSuggestionKey(KeyPress key) => _interactionCtrl.HandleSuggestionKey(key);
    internal void NavigateHistory(int direction) => _interactionCtrl.NavigateHistory(direction);
    internal void FillInput(string text, bool cursorToStart) => _interactionCtrl.FillInput(text, cursorToStart);
    internal void UpdateSuggestions() => _interactionCtrl.UpdateSuggestions();
    internal void UpdateAtSuggestions() => _interactionCtrl.UpdateAtSuggestions();
    internal void UpdateShellSuggestions() => _interactionCtrl.UpdateShellSuggestions();
    internal void ToggleFocusMode() => _interactionCtrl.ToggleFocusMode();
    }
