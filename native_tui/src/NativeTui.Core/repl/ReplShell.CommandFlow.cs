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
    private void CompletePermission(PermissionChoice choice) => _commandFlow.CompletePermission(choice);
    public bool ConfirmCommand(string message) => _commandFlow.ConfirmCommand(message);
    public string? PromptCommand(string message) => _commandFlow.PromptCommand(message);
    public string? ReadPasswordCommand(string message) => _commandFlow.ReadPasswordCommand(message);
    public void BeginCommandConfirm(string message) => _commandFlow.BeginCommandConfirm(message);
    public void BeginCommandPrompt(string message, InputRequestKind kind = InputRequestKind.Text) => _commandFlow.BeginCommandPrompt(message, kind);
    private void CompleteCommandDialog(bool accepted, string? promptInput) => _commandFlow.CompleteCommandDialog(accepted, promptInput);
    public void BeginModelPicker(IReadOnlyList<ModelPickerItem> items, Action<string?>? onCompleted = null, string title = "Select model", string subtitle = "Switch between models. Applies to this session and future sessions.", PickerEffortConfig? effortConfig = null, Action<PickerEffortLevel?>? onEffortApplied = null) => _commandFlow.BeginModelPicker(items, onCompleted, title, subtitle, effortConfig, onEffortApplied);
    private void CompleteModelPicker(string? id) => _commandFlow.CompleteModelPicker(id);

    private sealed class CommandFlowController(ReplShell host)
    {
    public void BeginPermissionRequest(string toolName, string description) =>
        BeginPermissionRequest(toolName, description, ruleContent: null);

    public void BeginPermissionRequest(string toolName, string description, string? ruleContent)
    {
        CancelExplanationRequest();
        host._hostState.Permission.Begin(new PermissionRequest(toolName, description, ruleContent ?? string.Empty));
        host.AddMessage(new PermissionRequestItem(host._hostState.Permission));
    }

    public void BindPermissionExplainer(bool enabled, Func<string, string, CancellationToken, Task<PermissionExplanationView?>>? loader)
    {
        host._hostState.Permission.ExplanationEnabled = enabled;
        host.PermissionExplanationLoader = loader;
    }

    public void ToggleExplanationRequest()
    {
        if (!host._hostState.Permission.ExplanationEnabled || host._hostState.Permission.Request is null)
        {
            return;
        }

        if (host._hostState.Permission.ExplanationVisible)
        {
            CancelExplanationRequest();
            host._hostState.Permission.HideExplanation();
            return;
        }

        if (host._hostState.Permission.Explanation is not null)
        {
            host._hostState.Permission.ShowExplanation();
            return;
        }

        if (host._hostState.Permission.ExplanationAttempted)
        {
            host._hostState.Permission.ShowExplanationUnavailable();
            return;
        }

        var loader = host.PermissionExplanationLoader;
        if (loader is null)
        {
            // 宿主没有解释能力（未接模型）→ 直接落不可用，不假装转圈
            host._hostState.Permission.BeginExplanationLoading();
            host._hostState.Permission.CompleteExplanation(null);
            return;
        }

        var request = host._hostState.Permission.Request;
        host._hostState.Permission.BeginExplanationLoading();
        CancelExplanationRequest();
        var cts = new CancellationTokenSource();
        host._background.ExplanationCts = cts;
        _ = Task.Run(async () =>
        {
            PermissionExplanationView? view;
            try
            {
                view = await loader(request.ToolName, request.Description, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                view = null;
            }

            host._background.ExplanationResults.Enqueue(view);
        }, CancellationToken.None);
    }

    public void CancelExplanationRequest()
    {
        var cts = host._background.ExplanationCts;
        host._background.ExplanationCts = null;
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已释放 — 取消语义已达成
        }
        finally
        {
            cts.Dispose();
        }
    }

    public void DrainExplanationResults()
    {
        while (host._background.ExplanationResults.TryDequeue(out var view))
        {
            if (host._hostState.Permission.Request is null)
            {
                continue;
            }

            host._hostState.Permission.CompleteExplanation(view);
        }
    }

    public void CompletePermission(PermissionChoice choice)
    {
        CancelExplanationRequest();
        host._hostState.Permission.Complete(choice);
        host.RemoveDialogItem<PermissionRequestItem>();
    }

    public bool ConfirmCommand(string message)
    {
        BeginCommandConfirm(message);
        return host._dialogs.CommandDialog.WaitConfirm().GetAwaiter().GetResult();  // style-allow: sync-block — REPL 输入同步契约: UI 线程同步等待对话框结果
    }

    public string? PromptCommand(string message)
    {
        BeginCommandPrompt(message);
        return host._dialogs.CommandDialog.WaitPrompt().GetAwaiter().GetResult();  // style-allow: sync-block — REPL 输入同步契约: UI 线程同步等待对话框结果
    }

    public string? ReadPasswordCommand(string message)
    {
        BeginCommandPrompt(message, InputRequestKind.Password);
        return host._dialogs.CommandDialog.WaitPrompt().GetAwaiter().GetResult();  // style-allow: sync-block — REPL 输入同步契约: UI 线程同步等待对话框结果
    }

    public void BeginCommandConfirm(string message)
    {
        host._dialogs.CommandDialog.BeginConfirm(message);
        host.AddMessage(new CommandDialogItem(host._dialogs.CommandDialog));
    }

    public void BeginCommandPrompt(string message, InputRequestKind kind = InputRequestKind.Text)
    {
        host._dialogs.CommandDialog.BeginPrompt(message, kind);
        host.AddMessage(new CommandDialogItem(host._dialogs.CommandDialog));
    }

    public void CompleteCommandDialog(bool accepted, string? promptInput)
    {
        if (host._dialogs.CommandDialog.IsPrompt)
        {
            host._dialogs.CommandDialog.CompletePrompt(promptInput);
        }
        else
        {
            host._dialogs.CommandDialog.CompleteConfirm(accepted);
        }

        host.RemoveDialogItem<CommandDialogItem>();
    }

    public void BeginModelPicker(IReadOnlyList<ModelPickerItem> items, Action<string?>? onCompleted = null, string title = "Select model", string subtitle = "Switch between models. Applies to this session and future sessions.", PickerEffortConfig? effortConfig = null, Action<PickerEffortLevel?>? onEffortApplied = null)
    {
        host._dialogs.ModelPicker.Begin(items, effortConfig);
        host._dialogs.ModelPickerCallback = onCompleted;
        host._dialogs.ModelPickerEffortCallback = onEffortApplied;
        host.AddMessage(new ModelPickerDialog(host._dialogs.ModelPicker, title, subtitle));
    }

    public void CompleteModelPicker(string? id)
    {
        var effort = host._dialogs.ModelPicker.SelectedEffort;
        host._dialogs.ModelPicker.Complete();
        host.RemoveDialogItem<ModelPickerDialog>();
        var callback = host._dialogs.ModelPickerCallback;
        host._dialogs.ModelPickerCallback = null;
        var effortCallback = host._dialogs.ModelPickerEffortCallback;
        host._dialogs.ModelPickerEffortCallback = null;
        callback?.Invoke(id);
        if (id is null)
        {
            return;
        }

        effortCallback?.Invoke(effort);
        if (effort is { } applied)
        {
            host._hostState.Notifications.Enqueue(applied.ToFooterNotificationText());
        }
    }
    }
}
