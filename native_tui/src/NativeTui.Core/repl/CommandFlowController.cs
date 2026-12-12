namespace NativeTui.Core.Repl;

/// <summary>权限/命令交互控制器 — 从 ReplShell 提取的独立顶层类（提取类）。</summary>
internal sealed class CommandFlowController(ReplShell host) {
    public void BeginPermissionRequest(string toolName, string description) =>
        BeginPermissionRequest(toolName, description, ruleContent: null);

    public void BeginPermissionRequest(string toolName, string description, string? ruleContent)
    {
        CancelExplanationRequest();
        // 记录发起时是否在回合中：回合外请求（诊断探针/后台收件箱）不得被主循环的
        // 「回合结束自动 Deny」误收尾（TASK220 真机复现：三次 Confirm 瞬间 Deny、对话框不渲染）。
        host._hostState.Permission.Begin(new PermissionRequest(toolName, description, ruleContent ?? string.Empty), host.IsBusy);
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
