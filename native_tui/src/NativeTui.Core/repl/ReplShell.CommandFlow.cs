namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 权限/命令交互（partial；行为已迁入 CommandFlowController）。</summary>
public sealed partial class ReplShell
{
    private readonly CommandFlowController _commandFlow;
    public void BeginPermissionRequest(string toolName, string description) => _commandFlow.BeginPermissionRequest(toolName, description);
    public void BeginPermissionRequest(string toolName, string description, string? ruleContent) => _commandFlow.BeginPermissionRequest(toolName, description, ruleContent);
    public void BindPermissionExplainer(bool enabled, Func<string, string, CancellationToken, Task<PermissionExplanationView?>>? loader) => _commandFlow.BindPermissionExplainer(enabled, loader);
    internal void ToggleExplanationRequest() => _commandFlow.ToggleExplanationRequest();
    private void CancelExplanationRequest() => _commandFlow.CancelExplanationRequest();
    private void DrainExplanationResults() => _commandFlow.DrainExplanationResults();
    internal void CompletePermission(PermissionChoice choice) => _commandFlow.CompletePermission(choice);
    public bool ConfirmCommand(string message) => _commandFlow.ConfirmCommand(message);
    public string? PromptCommand(string message) => _commandFlow.PromptCommand(message);
    public string? ReadPasswordCommand(string message) => _commandFlow.ReadPasswordCommand(message);
    public void BeginCommandConfirm(string message) => _commandFlow.BeginCommandConfirm(message);
    public void BeginCommandPrompt(string message, InputRequestKind kind = InputRequestKind.Text) => _commandFlow.BeginCommandPrompt(message, kind);
    internal void CompleteCommandDialog(bool accepted, string? promptInput) => _commandFlow.CompleteCommandDialog(accepted, promptInput);
    public void BeginModelPicker(IReadOnlyList<ModelPickerItem> items, Action<string?>? onCompleted = null, string title = "Select model", string subtitle = "Switch between models. Applies to this session and future sessions.", PickerEffortConfig? effortConfig = null, Action<PickerEffortLevel?>? onEffortApplied = null) => _commandFlow.BeginModelPicker(items, onCompleted, title, subtitle, effortConfig, onEffortApplied);
    internal void CompleteModelPicker(string? id) => _commandFlow.CompleteModelPicker(id);
}
