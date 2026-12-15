namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 对话框按键与导出/搜索（partial；行为已迁入 DialogController）。</summary>
public sealed partial class ReplShell
{

    internal static readonly int GlobalSearchDebounceMs = TuiParams.GetInt("ReplShell.GlobalSearchDebounceMs"); // yaml默认 300

    private readonly DialogController _dialogCtrl;
    internal void HandlePermissionKey(KeyPress key) => _dialogCtrl.HandlePermissionKey(key);
    internal void HandleCommandDialogKey(KeyPress key) => _dialogCtrl.HandleCommandDialogKey(key);
    internal void HandleAskQuestionKey(KeyPress key) => _dialogCtrl.HandleAskQuestionKey(key);
    internal void OnAskQuestionAdvanced() => _dialogCtrl.OnAskQuestionAdvanced();
    internal void HandleConfirmDialogKey(KeyPress key) => _dialogCtrl.HandleConfirmDialogKey(key);
    internal void HandlePromptDialogKey(KeyPress key) => _dialogCtrl.HandlePromptDialogKey(key);
    internal void HandleModelPickerKey(KeyPress key) => _dialogCtrl.HandleModelPickerKey(key);
    internal void HandleExportDialogKey(KeyPress key) => _dialogCtrl.HandleExportDialogKey(key);
    internal void DispatchExport(ExportTarget target) => _dialogCtrl.DispatchExport(target);
    internal Task RunExportToFileAsync(string exportText) => _dialogCtrl.RunExportToFileAsync(exportText);
    internal void DrainExportResults() => _dialogCtrl.DrainExportResults();
    internal static bool IsQuickOpenTrigger(KeyPress key) => DialogController.IsQuickOpenTrigger(key);
    internal static bool IsGlobalSearchTrigger(KeyPress key) => DialogController.IsGlobalSearchTrigger(key);
    public void BeginQuickOpen() => _dialogCtrl.BeginQuickOpen();
    internal void HandleQuickOpenKey(KeyPress key) => _dialogCtrl.HandleQuickOpenKey(key);
    public Task<string?> BeginSessionPickerCoreAsync(IReadOnlyList<SessionPickerItem> items, string title) => _dialogCtrl.BeginSessionPickerCoreAsync(items, title);
    internal void HandleSessionPickerKey(KeyPress key) => _dialogCtrl.HandleSessionPickerKey(key);
    public void BeginGlobalSearch() => _dialogCtrl.BeginGlobalSearch();
    internal void DismissSuggestionsForDialog() => _dialogCtrl.DismissSuggestionsForDialog();
    internal void HandleGlobalSearchKey(KeyPress key) => _dialogCtrl.HandleGlobalSearchKey(key);
    internal void RemoveGlobalSearchDialog() => _dialogCtrl.RemoveGlobalSearchDialog();
    internal void TickGlobalSearchDebounce() => _dialogCtrl.TickGlobalSearchDebounce();
    internal void DispatchGlobalSearch(GlobalSearchDialog dialog, string query) => _dialogCtrl.DispatchGlobalSearch(dialog, query);
    private static Task RunGlobalSearchAsync(GlobalSearchDialog dialog, string query, CancellationToken token) => DialogController.RunGlobalSearchAsync(dialog, query, token);
}
