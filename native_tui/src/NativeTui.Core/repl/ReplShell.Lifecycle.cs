namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 生命周期/引擎服务（partial；行为已迁入 LifecycleController）。</summary>
public sealed partial class ReplShell
{
    private readonly LifecycleController _lifecycle;
    internal void AttachEngineServices(
        IReadOnlyList<CommandSuggestion>? commands,
        string? themeName,
        CommandUsageMemory? commandUsage,
        string? statusLineTemplate,
        string? defaultShell = null,
        bool vimMode = false) => _lifecycle.AttachEngineServices(commands, themeName, commandUsage, statusLineTemplate, defaultShell, vimMode);
    public void SeedHistory(IEnumerable<string> entries) => _lifecycle.SeedHistory(entries);
    internal void SeedContent() => _lifecycle.SeedContent();
    private void RestoreInterruptedInput() => _lifecycle.RestoreInterruptedInput();
    internal void HandleEscape() => _lifecycle.HandleEscape();

    private sealed class LifecycleController(ReplShell host)
    {
    public void AttachEngineServices(
        IReadOnlyList<CommandSuggestion>? commands,
        string? themeName,
        CommandUsageMemory? commandUsage,
        string? statusLineTemplate,
        string? defaultShell = null,
        bool vimMode = false)
    {
        if (commandUsage is not null) host._collab.CommandUsage = commandUsage;
        if (commands is { Count: > 0 }) host._inputState.Suggester = new SlashSuggester(commands, new CommandGrouping(host._collab.CommandUsage));
        if (themeName is not null) host._collab.Theme = ThemeSelection.Resolve(themeName);
        if (statusLineTemplate is not null) host._hostState.StatusLineTemplate = statusLineTemplate;
        // TASK078 — defaultShell 后注入（首帧用平台默认，引擎就绪后切换用户配置）
        if (defaultShell is not null)
        {
            var (shellFileName, commandFlag) = DefaultShellResolver.Resolve(defaultShell, OperatingSystem.IsWindows());
            host._bash = new BashDirectExecutor(shellFileName, commandFlag);
        }
        // TASK078 — vimMode 后注入（首帧关闭，引擎就绪后按用户配置启用）
        if (vimMode && host._inputState.VimEngine is null) host._inputState.VimEngine = new VimEngine();
    }

    public void SeedHistory(IEnumerable<string> entries) => host._inputState.History.Seed(entries);

    public void SeedContent()
    {
        host._collab.View.Footer = new FooterState
        {
            Mode = PermissionMode.Auto,
            AgentsHint = "← agents",
            LoginError = "未登录 · 运行 /login",
            Notifications = host._hostState.Notifications,
            Tokens = host._collab.TokenUsage,
            // TASK066 E3 — vim 开启时 INSERT 初始态投影（基准初始 INSERT — createInitialVimState
            // types.ts:188-190；vim 关闭 null 不渲染零变化）
            VimMode = host._inputState.VimEngine is { Mode: VimMode.Insert } vimEngine ? vimEngine.StatusLine : null,
        };
        // TASK079 用户反馈 — 种子 effort 通知移除：8s 到期清除触发 footer 重绘，把上滚的
        // 终端视口拽回底部（偶发刷新源）；effort 状态由 footer 段持久展示，瞬态通知纯冗余
        // TASK077 — 启动诊断行纫入 TUI 渲染（应用内选区覆盖，无需 Shift 选择）
        foreach (var (line, kind) in host._hostState.StartupLines)
        {
            host._collab.View.Messages.Add(new StartupLineItem(line, kind));
        }
        host._collab.View.Messages.Add(host._banner);
        // TASK078 — PromptContextItem 改为每次注入时动态创建（SubmitCore 中用户消息前插入），不再 SeedContent 静态创建

        foreach (var message in host._seedMessages)
        {
            host._collab.View.Messages.Add(message);
        }

        host._collab.View.Messages.Add(host._collab.Spinner);
    }

    public void RestoreInterruptedInput()
    {
        if (host._uiState.LastSubmittedIndex < 0 || host._uiState.LastSubmittedText.Length == 0)
        {
            return;
        }

        for (var i = host._uiState.LastSubmittedIndex + 1; i < host._collab.View.Messages.Count - 1; i++)
        {
            if (host._collab.View.Messages.Items[i] is AssistantMessageItem or MarkdownMessageItem or ToolCallItem
                or ToolResultItem or DiffResultItem or ErrorMessageItem or StreamingTextItem
                or SubagentGroupItem or PermissionRequestItem)
            {
                return;
            }
        }

        // E4 接线 — 附件占位项随用户消息一并移除（恢复到提交前面貌；附件数据已冻结不复活 —
        // 占位文本随 host._uiState.LastSubmittedText 回输入框成死引用，用户可编辑删除或直接再提交）
        var removeEnd = host._uiState.LastSubmittedIndex + 1;
        while (removeEnd < host._collab.View.Messages.Count - 1 && host._collab.View.Messages.Items[removeEnd] is ImageAttachmentItem)
        {
            removeEnd++;
        }

        for (var i = removeEnd - 1; i >= host._uiState.LastSubmittedIndex; i--)
        {
            host._collab.View.Messages.RemoveAt(i);
        }

        host.FillInput(host._uiState.LastSubmittedText, cursorToStart: false);
        host._inputState.History.RemoveLast(host._uiState.LastSubmittedText);
        host._uiState.LastSubmittedIndex = -1;
        host._uiState.LastSubmittedText = string.Empty;
    }

    public void HandleEscape()
    {
        // TASK066 C6 — Esc 清选区（基准 ScrollKeybindingHandler.tsx:595-598 escape →
        // clearSelection；无选区时 Clear 幂等 no-op；最小侵入不吞 Esc — 既有打断/清输入
        // 语义链保持）
        host._inputState.Selection.Clear();

        var now = host.EscClock();
        var isDoubleTap = host._uiState.LastEscapeMs != 0 && now - host._uiState.LastEscapeMs <= EscapeDoubleClickWindowMs;
        host._uiState.LastEscapeMs = now;

        if (host.IsBusy)
        {
            if (host._hostState.QueuedInputs.Count > 0)
            {
                // 基准重载链⑤ — 可编辑排队命令全部弹回输入框（按行拼接）+ 清空队列 + 重置双击窗口
                var merged = string.Join("\n", host._hostState.QueuedInputs.Select(static entry => entry.Display));
                host._hostState.QueuedInputs.Clear();
                host._collab.View.QueuedInputs = [];
                host.FillInput(merged, cursorToStart: false);
                host._uiState.LastEscapeMs = 0;
                return;
            }

            host._uiState.LastEscapeMs = 0;
            host._engine.Interrupt();
            return;
        }

        // TASK074 D5 — 空输入+Bash mode+Esc → 切回 Prompt（对齐基准 useCancelRequest.ts:131-135
        // isInSpecialModeWithEmptyInput 让 PromptInput 处理 mode exit）
        if (host._hostState.InputMode == InputMode.Bash && host._inputState.Input.Text.Length == 0)
        {
            host.SetInputMode(InputMode.Prompt);
            return;
        }

        if (host._inputState.Input.Text.Length > 0)
        {
            if (isDoubleTap)
            {
                // 双击清空 + 草稿入史可翻回（基准 addToHistory — 误触不丢文本）
                host._inputState.History.Add(host._inputState.Input.Text);
                host._inputState.History.Reset();
                host._inputState.Input.Clear();
                // TASK106 — 双击 Esc 清空同样要撤销补全（否则面板残留，Enter 又会重发刚清掉的命令）
                host.UpdateSuggestions();
                host._uiState.LastEscapeMs = 0;
            }
            else
            {
                host._hostState.Notifications.Enqueue("再按一次 esc 清空输入", timeout: TimeSpan.FromMilliseconds(EscapeDoubleClickWindowMs));
            }
        }
    }
    }
}
