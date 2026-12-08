namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 对话框按键与导出/搜索（partial；行为已迁入 DialogController）。</summary>
public sealed partial class ReplShell
{

    internal const int GlobalSearchDebounceMs = 300;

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

    private sealed class DialogController(ReplShell host)
    {
    /// <summary>
    /// 权限对话框模态按键（M7-3，对齐基准 CustomSelect useSelectInput + S8 键位表扩展 defaultBindings.ts
    /// Confirmation 上下文）：数字 1/2/3 直接选档（yes/dont-ask-again/no）+ Esc 取消（Deny）+ Enter 选焦点档
    /// + 上/下环绕移动焦点 + Tab 遍历（confirm:nextField）+ Space 切换选中（confirm:toggle）
    /// + Ctrl+E 解释展开（confirm:toggleExplanation）+ BackTab 权限模式循环请求（confirm:cycleMode —
    /// ModeCycleRequested 转发引擎回执通道）；其余按键全部吞掉（模态 — 不进输入缓冲、不打断回合、不退出）。
    /// </summary>
    public void HandlePermissionKey(KeyPress key)
    {
        if (key.Kind == KeyKind.Escape)
        {
            host.CompletePermission(PermissionChoice.Deny);
            return;
        }

        if (key.Kind == KeyKind.Return)
        {
            host.CompletePermission((PermissionChoice)host._hostState.Permission.FocusIndex);
            return;
        }

        if (key.Kind == KeyKind.UpArrow)
        {
            host._hostState.Permission.MoveFocus(-1);
            return;
        }

        if (key.Kind == KeyKind.DownArrow)
        {
            host._hostState.Permission.MoveFocus(1);
            return;
        }

        // S8 + P3 — Tab 双重语义（对齐基准 CustomSelect onInputModeToggle）：焦点档带输入框时
        // 进/出反馈输入态；don't-ask-again 档无输入框 → 退回遍历语义
        if (key is { Kind: KeyKind.Tab, Shift: false })
        {
            host._hostState.Permission.OnTab();
            return;
        }

        // P3 — 反馈输入态下 Backspace 退格（空串静默，不关闭对话框）
        if (key.Kind == KeyKind.Backspace)
        {
            host._hostState.Permission.TrimFeedbackTail();
            return;
        }

        // P3 — 反馈输入态吞掉所有可打印输入（数字 1/2/3 与 y/n 快捷选档此时属于正文，不能误触）
        if (host._hostState.Permission.FeedbackInputActive && !key.Ctrl && key.Kind is KeyKind.Char or KeyKind.Paste)
        {
            host._hostState.Permission.AppendFeedback(key.Input);
            return;
        }

        // S8 接线 — Space 切换选中态
        if (key is { Kind: KeyKind.Char, Input: " ", Ctrl: false, Meta: false })
        {
            host._hostState.Permission.ToggleSelection();
            return;
        }

        // P4 接线 — Ctrl+E 请求/收起模型解释（懒加载，对齐基准 confirm:toggleExplanation）
        if (key is { Kind: KeyKind.Char, Input: "e", Ctrl: true, Meta: false })
        {
            host.ToggleExplanationRequest();
            return;
        }

        // S8 接线 — BackTab 权限模式循环请求（事件转发 CyclePermissionMode 引擎回执通道）
        if (key.Kind == KeyKind.BackTab)
        {
            host._hostState.Permission.RequestModeCycle();
            return;
        }

        if (key is { Kind: KeyKind.Char, Ctrl: false, Meta: false, Shift: false } && key.Input is "1" or "2" or "3")
        {
            host.CompletePermission((PermissionChoice)(key.Input[0] - '1'));
            return;
        }

        // y/n 单键直选（对齐基准 Confirmation defaultBindings.ts:133-134）— y=Allow（第一档）、n=Deny（第三档）
        if (key is { Kind: KeyKind.Char, Ctrl: false, Meta: false, Shift: false } && key.Input is "y" or "n")
        {
            host.CompletePermission(key.Input == "y" ? PermissionChoice.Allow : PermissionChoice.Deny);
        }
    }

    /// <summary>
    /// 命令交互对话框模态按键（TASK065 F2，对齐权限对话框交互形态）：
    /// confirm — 数字 1/2 直选（Yes/No）+ Enter 选焦点档 + 上下环绕移动焦点 + Esc 取消（No）；
    /// prompt — 字符尾追加 + Backspace 尾退格 + Enter 提交 + Esc 取消（null）；
    /// 其余按键全部吞掉（模态 — 不进输入缓冲、不打断回合、不退出）。
    /// </summary>
    public void HandleCommandDialogKey(KeyPress key)
    {
        if (key.Kind == KeyKind.Escape)
        {
            host.CompleteCommandDialog(accepted: false, promptInput: null);
            return;
        }

        if (host._dialogs.CommandDialog.IsPrompt)
        {
            HandlePromptDialogKey(key);
            return;
        }

        HandleConfirmDialogKey(key);
    }

    /// <summary>问答形态按键 — Enter 提交 / 上下环绕 / 数字直选 / Space 多选切换 / Esc 取消。</summary>
    public void HandleAskQuestionKey(KeyPress key)
    {
        if (key.Kind == KeyKind.Escape)
        {
            host.CompleteAskQuestions(coordinator => coordinator.Cancel());
            return;
        }

        if (key.Kind == KeyKind.Return)
        {
            if (host._dialogs.AskQuestions.Submit())
                OnAskQuestionAdvanced();
            return;
        }

        if (key.Kind == KeyKind.UpArrow)
        {
            host._dialogs.AskQuestions.MoveFocus(-1);
            return;
        }

        if (key.Kind == KeyKind.DownArrow)
        {
            host._dialogs.AskQuestions.MoveFocus(1);
            return;
        }

        if (key is { Kind: KeyKind.Char, Ctrl: false, Meta: false } && key.Input == " " && host._dialogs.AskQuestions.Current?.MultiSelect == true)
        {
            host._dialogs.AskQuestions.ToggleFocus();
            return;
        }

        if (key is { Kind: KeyKind.Char, Ctrl: false, Meta: false } && key.Input.Length == 1 && char.IsAsciiDigit(key.Input[0]))
        {
            if (host._dialogs.AskQuestions.SelectNumber(key.Input[0] - '0'))
                OnAskQuestionAdvanced();
        }
    }

    /// <summary>问答推进后收尾 — 最后一题完成时移除对话框项。</summary>
    public void OnAskQuestionAdvanced()
    {
        if (!host._dialogs.AskQuestions.IsPending)
            host.RemoveDialogItem<AskQuestionDialogItem>();
    }

    /// <summary>confirm 形态按键 — Enter 选焦点档 + 数字直选 + 上下环绕。</summary>
    public void HandleConfirmDialogKey(KeyPress key)
    {
        if (key.Kind == KeyKind.Return)
        {
            host.CompleteCommandDialog(accepted: host._dialogs.CommandDialog.ConfirmFocusIndex == 0, promptInput: null);
            return;
        }

        if (key.Kind == KeyKind.UpArrow)
        {
            host._dialogs.CommandDialog.MoveConfirmFocus(-1);
            return;
        }

        if (key.Kind == KeyKind.DownArrow)
        {
            host._dialogs.CommandDialog.MoveConfirmFocus(1);
            return;
        }

        if (key is { Kind: KeyKind.Char, Ctrl: false, Meta: false, Shift: false } && key.Input is "1" or "2")
        {
            host.CompleteCommandDialog(accepted: key.Input[0] == '1', promptInput: null);
        }
    }

    /// <summary>prompt 形态按键 — 字符尾追加 + 退格 + Enter 提交（空输入视为提交空串，对齐 CLI 语义）。</summary>
    public void HandlePromptDialogKey(KeyPress key)
    {
        if (key.Kind == KeyKind.Return)
        {
            host.CompleteCommandDialog(accepted: false, promptInput: host._dialogs.CommandDialog.PromptInput);
            return;
        }

        if (key.Kind == KeyKind.Backspace && !key.Ctrl && !key.Meta)
        {
            host._dialogs.CommandDialog.BackspacePromptInput();
            return;
        }

        if (key is { Kind: KeyKind.Char, Ctrl: false, Meta: false } && key.Input.Length == 1)
        {
            host._dialogs.CommandDialog.AppendPromptInput(key.Input[0]);
        }
    }

    /// <summary>
    /// 模型选择器模态按键（M7-6，对齐基准 ModelPicker Select 交互）：
    /// Esc 取消（回调 null）+ Enter 选焦点项（回调携带 id + effort 档位）+ 上/下 clamp 移动焦点 +
    /// 左/右 effort 环绕循环（TASK066 D5 — 基准 modelPicker:decreaseEffort/increaseEffort 默认键
    /// left/right，ModelPicker.tsx:206-207；KeybindingProfile 已注册同款键位名 — 模态链 KeyPress
    /// 直判对齐 ↑↓ 先例）；其余按键全部吞掉（模态 — 不进输入缓冲、不提交、不打断）。
    /// </summary>
    public void HandleModelPickerKey(KeyPress key)
    {
        if (key.Kind == KeyKind.Escape)
        {
            host.CompleteModelPicker(null);
            return;
        }

        if (key.Kind == KeyKind.Return)
        {
            host.CompleteModelPicker(host._dialogs.ModelPicker.Focused?.Id);
            return;
        }

        if (key.Kind == KeyKind.UpArrow)
        {
            host._dialogs.ModelPicker.MoveFocus(-1);
            return;
        }

        if (key.Kind == KeyKind.DownArrow)
        {
            host._dialogs.ModelPicker.MoveFocus(1);
            return;
        }

        if (key.Kind == KeyKind.LeftArrow)
        {
            host._dialogs.ModelPicker.CycleEffort(forward: false);
            return;
        }

        if (key.Kind == KeyKind.RightArrow)
        {
            host._dialogs.ModelPicker.CycleEffort(forward: true);
        }
    }

    /// <summary>
    /// 导出对话框模态按键（S12 四域接线 — /export 拦截挂载态）：ExportDialog.TryHandleKey
    /// 消费键位（↑↓ 环绕/1-2 直选/enter 确认/esc 取消）；Closed 终态收尾 — Confirmed 分派
    /// 目标 IO（剪贴板委托即时/文件写委托 fire-and-forget）+ RemoveDialogItem 移除对话框项；
    /// 其余按键吞掉（模态 — 不进输入缓冲、不提交、不打断）。
    /// </summary>
    public void HandleExportDialogKey(KeyPress key)
    {
        if (host._dialogs.ExportDialog is not { } dialog)
        {
            return;
        }

        dialog.TryHandleKey(key);
        if (!dialog.Closed)
        {
            return;
        }

        var confirmed = dialog.Confirmed;
        var target = dialog.SelectedTarget;
        host._dialogs.ExportDialog = null;
        host.RemoveDialogItem<ExportDialog>();
        if (confirmed)
        {
            DispatchExport(target);
        }
    }

    /// <summary>分派导出目标（S12）— Clipboard：剪贴板委托 + 通知反馈"对话已复制到剪贴板"
    ///（未注入委托降级错误反馈 — 诱导式提示）；File：文件写委托 fire-and-forget
    ///（完成结果入并发队列，DrainExportResults 主循环消费反馈文件名）。</summary>
    public void DispatchExport(ExportTarget target)
    {
        if (target == ExportTarget.Clipboard)
        {
            if (host._callbacks.CopyToClipboard is null)
            {
                host.AddMessage(new ToolResultItem("导出到剪贴板失败 — 剪贴板服务不可用（宿主未注入剪贴板通道）"));
                return;
            }

            host._callbacks.CopyToClipboard(host._uiState.PendingExportText);
            host._hostState.Notifications.Enqueue("对话已复制到剪贴板");
            return;
        }

        if (host._background.SaveExportAsync is null)
        {
            host.AddMessage(new ToolResultItem("导出到文件失败 — 文件写入服务不可用（宿主未注入导出写盘通道）"));
            return;
        }

        _ = RunExportToFileAsync(host._uiState.PendingExportText);
    }

    /// <summary>导出文件写异步体 — 宿主委托（返回写入文件名/null 失败）投递并发队列；
    /// 委托异常按失败入队（写盘错误不打扰渲染循环 — 主循环消费时统一反馈）。</summary>
    public async Task RunExportToFileAsync(string exportText)
    {
        if (host._background.SaveExportAsync is not { } saveExport)
        {
            host._background.ExportFileResults.Enqueue(null);
            return;
        }

        string? fileName;
        try
        {
            fileName = await saveExport(exportText).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            fileName = null;
        }

        host._background.ExportFileResults.Enqueue(fileName);
    }

    /// <summary>导出文件写结果消费（DrainEngine 每拍 — 主循环线程）：
    /// 文件名 → 通知反馈含文件名；null → 错误消息（写盘失败 + 重试诱导）。</summary>
    public void DrainExportResults()
    {
        while (host._background.ExportFileResults.TryDequeue(out var fileName))
        {
            if (fileName is null)
            {
                host.AddMessage(new ErrorMessageItem("导出失败 — 写入文件时出错（检查当前目录写权限后重试 /export）"));
            }
            else
            {
                host._hostState.Notifications.Enqueue($"已导出到 {fileName}");
            }
        }
    }

    /// <summary>ctrl+shift+p 触发判定（S12 — 基准 QuickOpenDialog 键位；ReadKey 路径
    /// ConsoleKeyAdapter 保留 Shift 位 + kitty 路径 CSI ;6 归一双通道可达）。</summary>
    public static bool IsQuickOpenTrigger(KeyPress key) =>
        key is { Kind: KeyKind.Char, Input: "p", Ctrl: true, Shift: true, Meta: false };

    /// <summary>ctrl+shift+f 触发判定（S12 — 基准 GlobalSearchDialog 键位；同上双通道归一）。</summary>
    public static bool IsGlobalSearchTrigger(KeyPress key) =>
        key is { Kind: KeyKind.Char, Input: "f", Ctrl: true, Shift: true, Meta: false };

    /// <summary>
    /// 打开快速打开对话框（S12 四域接线 — ctrl+shift+p 触发 / 宿主直调公共入口）：
    /// AtFileSuggester 全清单注入（AllFiles — MaxIndexedFiles 截断守卫在索引层）+ 挂载滚动区；
    /// 无工作区根（建议器未构造）降级诱导提示；空索引清单同（空目录/全忽略形态）；
    /// 挂载不可重入（模态期触发键被对话框吞掉 — 防御性守卫保留）。
    /// </summary>
    public void BeginQuickOpen()
    {
        if (host._dialogs.QuickOpenDialog is not null)
        {
            return;
        }

        if (host._inputState.AtFileSuggester is null)
        {
            host.AddMessage(new ToolResultItem("快速打开不可用 — 未配置工作区根（宿主启动注入 workspaceRoot 后可用）"));
            return;
        }

        var files = host._inputState.AtFileSuggester.AllFiles();
        if (files.Count == 0)
        {
            host.AddMessage(new ToolResultItem("快速打开不可用 — 工作区无索引文件（空目录或已全部被忽略规则跳过）"));
            return;
        }

        DismissSuggestionsForDialog();
        var dialog = new QuickOpenDialog(files);
        host._dialogs.QuickOpenDialog = dialog;
        host.AddMessage(dialog);
    }

    /// <summary>
    /// 快速打开对话框模态按键（S12 — QuickOpenDialog.TryHandleKey 消费键位：
    /// 字符进查询/↑↓Ctrl+P/N 导航/enter 接受/esc 关闭）；IsClosed 终态收尾 —
    /// AcceptedFile 非空插入 "@{文件} " 到输入框光标处 + 通知反馈；其余按键吞掉（模态）。
    /// </summary>
    public void HandleQuickOpenKey(KeyPress key)
    {
        if (host._dialogs.QuickOpenDialog is not { } dialog)
        {
            return;
        }

        dialog.TryHandleKey(key);
        if (!dialog.IsClosed)
        {
            return;
        }

        var file = dialog.AcceptedFile;
        host._dialogs.QuickOpenDialog = null;
        host.RemoveDialogItem<QuickOpenDialog>();
        if (file is { Length: > 0 } path)
        {
            host.InsertAtCursor($"@{path} ");
            host._hostState.Notifications.Enqueue($"已引用 {path}");
        }
    }

    /// <summary>
    /// 会话选择器对话框挂载（/session /resume 命令选择历史会话 — 替代 CLI Selector）：
    /// 构造 SessionPickerDialog + AddMessage 到滚动区 + 返回 SelectionTask（TCS 桥 — 命令侧 await 等待用户选择）。
    /// 挂载不可重入（已挂载时返回 null 防死等）。
    /// </summary>
    public Task<string?> BeginSessionPickerCoreAsync(IReadOnlyList<SessionPickerItem> items, string title)
    {
        if (host._dialogs.SessionPickerDialog is not null)
        {
            return Task.FromResult<string?>(null);
        }

        var dialog = new SessionPickerDialog(items, title, host._sizeSource.Current.Rows);
        host._dialogs.SessionPickerDialog = dialog;
        host.AddMessage(dialog);
        return dialog.SelectionTask;
    }

    /// <summary>
    /// 会话选择器对话框模态按键 — TryHandleKey 消费键位（↑↓ 导航/enter 接受/esc 取消）；
    /// IsClosed 终态收尾 — 清字段 + RemoveDialogItem 卸载（SelectionTask 已由 dialog 内部 TCS 完成）。
    /// </summary>
    public void HandleSessionPickerKey(KeyPress key)
    {
        if (host._dialogs.SessionPickerDialog is not { } dialog)
        {
            return;
        }

        dialog.TryHandleKey(key);
        if (!dialog.IsClosed)
        {
            return;
        }

        host._dialogs.SessionPickerDialog = null;
        host.RemoveDialogItem<SessionPickerDialog>();
    }

    /// <summary>
    /// 打开全局搜索对话框（S12 四域接线 — ctrl+shift+f 触发 / 宿主直调公共入口）：
    /// 搜索根 = 工作区根（构造注入留存）+ 搜索源（宿主 rg 执行器/测试假源）；
    /// rg 不可用（无源/探测失败）打开即通知提示（降级空结果不打扰 — 组件契约）；
    /// 挂载即静默等待首查（空查询 = 组件清场态，无需派发）；挂载不可重入（模态吞键防御）。
    /// </summary>
    public void BeginGlobalSearch()
    {
        if (host._dialogs.GlobalSearchDialog is not null)
        {
            return;
        }

        if (host._background.WorkspaceRoot is not { Length: > 0 } root)
        {
            host.AddMessage(new ToolResultItem("全局搜索不可用 — 未配置工作区根（宿主启动注入 workspaceRoot 后可用）"));
            return;
        }

        if (host._hostState.SearchSource is not { IsAvailable: true })
        {
            host._hostState.Notifications.Enqueue("rg 不可用 — 全局搜索已禁用（安装 ripgrep 并确保在 PATH 后可用）");
        }

        DismissSuggestionsForDialog();
        host._uiState.GlobalSearchDispatchedQuery = string.Empty;
        host._uiState.GlobalSearchPendingSinceMs = 0;
        var dialog = new GlobalSearchDialog(root, host._hostState.SearchSource);
        host._dialogs.GlobalSearchDialog = dialog;
        host.AddMessage(dialog);
    }

    /// <summary>对话框打开即清建议态（S12 — @ 补全/斜杠下拉保持旧 token 陈旧：
    /// 对话框接受插入后输入文本变化，旧建议投影与实际 token 脱节 — 统一Dismiss 归零）。</summary>
    public void DismissSuggestionsForDialog()
    {
        host._atState.Items = null;
        host._atState.Index = 0;
        host._inputState.Suggester?.Dismiss();
    }

    /// <summary>
    /// 全局搜索对话框模态按键（S12 — GlobalSearchDialog.TryHandleKey 消费键位：
    /// 字符/退格进查询/↑↓ 导航/enter 置 SelectedMatch/esc 置 Closed）：
    /// 查询变化记防抖时间戳（帧拍 Tick 到期派发）；SelectedMatch 非空 = enter 确认 —
    /// 关闭对话框 + 插入 "@{文件}#L{行} " 到输入框光标处 + 通知反馈；Closed = esc — 摘除收尾；
    /// 其余按键吞掉（模态 — TryHandleKey 未消费键同样不透传编辑链）。
    /// </summary>
    public void HandleGlobalSearchKey(KeyPress key)
    {
        if (host._dialogs.GlobalSearchDialog is not { } dialog)
        {
            return;
        }

        if (dialog.Closed)
        {
            RemoveGlobalSearchDialog();
            return;
        }

        var queryBefore = dialog.Query;
        var confirmKey = key.Kind == KeyKind.Return;
        dialog.TryHandleKey(key);
        if (confirmKey)
        {
            // enter 确认（flaky 根治：无论 SelectedMatch 有无都关闭 — 异步搜索未完成时 Results 空
            // → Confirm 置 null，用户确认动作即结束对话框，不应残留空态模态）
            if (dialog.SelectedMatch is { } match)
            {
                RemoveGlobalSearchDialog();
                host.InsertAtCursor($"@{match.File}#L{match.Line} ");
                host._hostState.Notifications.Enqueue($"已引用 {match.File}#L{match.Line}");
            }
            else
            {
                RemoveGlobalSearchDialog();
            }

            return;
        }

        if (dialog.SelectedMatch is { } lateMatch)
        {
            // 防御：非 enter 路径的选中残留（组件契约外形态）— 同形态收尾
            RemoveGlobalSearchDialog();
            host.InsertAtCursor($"@{lateMatch.File}#L{lateMatch.Line} ");
            host._hostState.Notifications.Enqueue($"已引用 {lateMatch.File}#L{lateMatch.Line}");
            return;
        }

        if (dialog.Closed)
        {
            RemoveGlobalSearchDialog();
            return;
        }

        if (dialog.Query != queryBefore)
        {
            host._uiState.GlobalSearchPendingSinceMs = host.EscClock();
        }
    }

    /// <summary>移除全局搜索对话框（esc/enter 收尾）：摘除滚动区项 + 终结进行中搜索令牌
    ///（Cancel 杀孤儿 rg 进程树 — 组件 finally 收尾 + 宿主令牌 Dispose）+ 防抖态清零。</summary>
    public void RemoveGlobalSearchDialog()
    {
        host._dialogs.GlobalSearchDialog = null;
        host.RemoveDialogItem<GlobalSearchDialog>();
        host._background.GlobalSearchCts?.Cancel();
        host._background.GlobalSearchCts?.Dispose();
        host._background.GlobalSearchCts = null;
        host._uiState.GlobalSearchPendingSinceMs = 0;
        host._uiState.GlobalSearchDispatchedQuery = string.Empty;
    }

    /// <summary>
    /// 全局搜索防抖帧拍结算（DrainEngine 每拍 — 禁 Task.Delay，对齐 ToolGroupAggregator.OnFrame
    /// 帧拍时间戳先例）：对话框挂载 && 查询有待派发（时间戳非零）&& 静默满 300ms → 派发
    /// BeginSearchAsync（查询与已派发一致时幂等跳过）。
    /// </summary>
    public void TickGlobalSearchDebounce()
    {
        if (host._dialogs.GlobalSearchDialog is not { } dialog
            || host._uiState.GlobalSearchPendingSinceMs == 0
            || host.EscClock() - host._uiState.GlobalSearchPendingSinceMs < GlobalSearchDebounceMs)
        {
            return;
        }

        host._uiState.GlobalSearchPendingSinceMs = 0;
        if (dialog.Query == host._uiState.GlobalSearchDispatchedQuery)
        {
            return;
        }

        DispatchGlobalSearch(dialog, dialog.Query);
    }

    /// <summary>全局搜索防抖窗口（ms — 查询静默时长；基准 DEBOUNCE_MS 的任务书取值 300）。</summary>

    /// <summary>派发全局搜索（S12 — 组件不持运行中任务契约）：旧令牌先 Cancel 再 Dispose
    ///（防抖重触发杀旧 rg 进程树 — 取消为常态语义），新令牌 fire-and-forget 驱动
    /// BeginSearchAsync（异常容错 — 组件契约不抛，此处防御兜底搜索源实现缺陷）。</summary>
    public void DispatchGlobalSearch(GlobalSearchDialog dialog, string query)
    {
        host._background.GlobalSearchCts?.Cancel();
        host._background.GlobalSearchCts?.Dispose();
        host._background.GlobalSearchCts = new CancellationTokenSource();
        host._uiState.GlobalSearchDispatchedQuery = query;
        _ = RunGlobalSearchAsync(dialog, query, host._background.GlobalSearchCts.Token);
    }

    /// <summary>全局搜索异步执行体 — 搜索源异常静默降级（组件状态机不因源实现缺陷卡死，
    /// 对齐 bash 直通容错先例）。</summary>
    public static async Task RunGlobalSearchAsync(GlobalSearchDialog dialog, string query, CancellationToken token)
    {
        try
        {
            await dialog.BeginSearchAsync(query, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
        {
            // 搜索源缺陷防御兜底 — Searching 标记可能残留（组件契约不抛的前置下不可达）
        }
    }
    }
}
