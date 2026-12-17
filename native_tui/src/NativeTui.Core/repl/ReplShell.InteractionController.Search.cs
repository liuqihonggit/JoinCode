namespace NativeTui.Core.Repl;

internal sealed partial class InteractionController {
    /// <summary>进入或循环搜索（Ctrl+R）— 未激活：以当前输入为查询进入（暂存草稿）；
    /// 已激活由 HandleSearchKey 拦截（本分支不会命中，防御保留）。</summary>
    public void BeginOrCycleSearch()
    {
        if (host._hostState.Search is not null)
        {
            host._hostState.Search.Next();
            return;
        }

        host._uiState.PreSearchDraft = host._inputState.Input.Text;
        host._hostState.Search = HistorySearch.Begin(host._inputState.Input.Text, host._inputState.History.EntryTexts);
    }

    /// <summary>搜索态按键模态（基准 ctrl+r 反向搜索交互）：
    /// Ctrl+R 循环下一个匹配；Enter 接受当前匹配（填入输入并提交，无匹配 no-op）；
    /// Esc 退出恢复草稿；Up/Down 匹配间导航；字符/退格编辑查询（刷新匹配、重置最新）；
    /// 其余键吞掉（模态 — 查询编辑设程序化标记防触发斜杠补全）。</summary>
    public void HandleSearchKey(KeyPress key)
    {
        var search = host._hostState.Search;
        if (search is null)
        {
            return;
        }

        if (key.Ctrl && key is { Kind: KeyKind.Char, Input: "r" })
        {
            search.Next();
            return;
        }

        switch (key.Kind)
        {
            case KeyKind.Return:
                if (search.Current.Length > 0)
                {
                    var accepted = search.Current;
                    host._hostState.Search = null;
                    FillInput(accepted, cursorToStart: false);
                    host.Submit();
                }

                return;
            case KeyKind.Escape:
                // 对齐基准 historySearch:accept（defaultBindings.ts:175）— Esc 接受当前匹配填入
                // 输入框不提交（取消语义改走 ctrl+c）；无匹配回草稿
                var restored = search.Current.Length > 0 ? search.Current : host._uiState.PreSearchDraft;
                host._hostState.Search = null;
                FillInput(restored, cursorToStart: false);
                return;
            case KeyKind.UpArrow:
                search.Previous();
                return;
            case KeyKind.DownArrow:
                search.Next();
                return;
            case KeyKind.Backspace:
                HandleSearchBackspace(search);
                return;
            case KeyKind.Tab:
                // 8.6 — Tab=接受当前匹配填入不提交（基准 defaultBindings.ts:176 tab → historySearch:accept）
                var tabAccepted = search.Current.Length > 0 ? search.Current : host._uiState.PreSearchDraft;
                host._hostState.Search = null;
                FillInput(tabAccepted, cursorToStart: false);
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input.Length == 1:
                host._inputState.Input.Insert(key.Input[0]);
                search.UpdateQuery(host._inputState.Input.Text);
                host._uiState.ProgrammaticFill = true;
                return;
            default:
                // 模态：其余键吞掉（Home/End/Delete 等编辑能力后续按需开放）
                return;
        }
    }

    private void HandleSearchBackspace(HistorySearch search)
    {
        // 8.10 — 空查询退格=取消搜索（基准 useHistorySearch.ts:262-268）
        if (host._inputState.Input.Text.Length == 0)
        {
            host._hostState.Search = null;
            return;
        }

        host._inputState.Input.Backspace();
        search.UpdateQuery(host._inputState.Input.Text);
        host._uiState.ProgrammaticFill = true;
    }

    /// <summary>底部操作条渲染项（M8-6 消息操作复制 — 导航态激活挂载于 spinner 之前 / 退出卸载）。</summary>

    /// <summary>
    /// 消息光标导航模态按键（交互层 Step1，对齐基准 MESSAGE_ACTIONS 上下文键绑定）：
    /// ↑/↓/k/j 相邻可导航消息逐条移动、Shift+↑/↓ 跳相邻用户消息、Ctrl+↑/↓ 首末可导航消息、
    /// Enter 切换选中分组展开态（基准展开 grouped_tool_use → verbose 逐代理详细渲染）、
    /// c 复制选中消息全文 / p 复制工具主参数（M8-6 — 复制后不退出导航，基准 copy 键位）、
    /// Esc 两级退出（任一分组展开先全部收起、再退出导航）；
    /// 其余按键全部吞掉（模态 — 基准全屏模式 PromptInput 卸载语义，不进输入缓冲）。
    /// </summary>
    public void HandleCursorNavKey(KeyPress key)
    {
        if (key.Kind == KeyKind.Return)
        {
            ToggleSelectedGroupExpansion();
            return;
        }

        if (key.Kind == KeyKind.Escape)
        {
            EscapeCursorNavigation();
            return;
        }

        if (TryHandleCursorNavModifiedArrow(key))
        {
            return;
        }

        var items = host._collab.View.Messages.Items;
        switch (key.Kind)
        {
            case KeyKind.UpArrow:
                host._inputState.CursorNav.Move(items, -1);
                return;
            case KeyKind.DownArrow:
                host._inputState.CursorNav.Move(items, 1);
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input is "k":
                host._inputState.CursorNav.Move(items, -1);
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input is "j":
                host._inputState.CursorNav.Move(items, 1);
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input is "c":
                CopySelectedFullText();
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input is "p":
                CopySelectedPrimaryInput();
                return;
            default:
                // 模态：其余键吞掉（不进输入缓冲 — 基准光标态 PromptInput 卸载）
                return;
        }
    }

    private bool TryHandleCursorNavModifiedArrow(KeyPress key)
    {
        var items = host._collab.View.Messages.Items;
        if (key is { Kind: KeyKind.UpArrow, Shift: true, Ctrl: false, Meta: false })
        {
            host._inputState.CursorNav.MoveToUserMessage(items, -1);
            return true;
        }

        if (key is { Kind: KeyKind.DownArrow, Shift: true, Ctrl: false, Meta: false })
        {
            host._inputState.CursorNav.MoveToUserMessage(items, 1);
            return true;
        }

        if (key is { Kind: KeyKind.UpArrow, Ctrl: true, Shift: false, Meta: false })
        {
            host._inputState.CursorNav.MoveToEdge(items, first: true);
            return true;
        }

        if (key is { Kind: KeyKind.DownArrow, Ctrl: true, Shift: false, Meta: false })
        {
            host._inputState.CursorNav.MoveToEdge(items, first: false);
            return true;
        }

        return false;
    }

    /// <summary>光标态 c — 选中项全文复制（MessageCursor.ExtractFullText → 剪贴板委托 +
    /// 通知队列反馈"已复制全文"）；不可复制类型/未注入剪贴板静默无操作。</summary>
    public void CopySelectedFullText() =>
        CopyToClipboard(host._inputState.CursorNav.ExtractFullText(host._collab.View.Messages.Items), "已复制全文");

    /// <summary>光标态 p — 选中工具调用主参数复制（MessageCursor.ExtractPrimaryInput → 剪贴板委托 +
    /// 通知队列反馈"已复制主参数"）；非工具调用项/映射外工具/未注入剪贴板静默无操作。</summary>
    public void CopySelectedPrimaryInput() =>
        CopyToClipboard(host._inputState.CursorNav.ExtractPrimaryInput(host._collab.View.Messages.Items), "已复制主参数");

    /// <summary>剪贴板写入 + 通知反馈（文本 null = 无可复制面静默；未注入剪贴板委托静默 — 降级无操作）。</summary>
    public void CopyToClipboard(string? text, string feedback)
    {
        if (text is null || host._callbacks.CopyToClipboard is null)
        {
            return;
        }

        host._callbacks.CopyToClipboard(text);
        host._hostState.Notifications.Enqueue(feedback);
    }

    /// <summary>进入消息光标导航（Shift+↑ — 定位最后一条用户消息；无可导航消息 no-op）。</summary>
    public void BeginCursorNavigation() => host._inputState.CursorNav.Begin(host._collab.View.Messages.Items);

    /// <summary>Enter 切换选中分组展开态（选中非分组消息 no-op — 基准仅 grouped_tool_use 可展开）。</summary>
    public void ToggleSelectedGroupExpansion()
    {
        if (host._inputState.CursorNav.SelectedIndex is >= 0 and var index
            && index < host._collab.View.Messages.Count
            && host._collab.View.Messages.Items[index] is SubagentGroupItem group)
        {
            group.Coordinator.IsExpanded = !group.Coordinator.IsExpanded;
        }
    }

    /// <summary>Esc 两级退出 — 任一分组展开先全部收起（导航保持、操作条保持）；
    /// 否则退出光标导航并卸载底部操作条。</summary>
    public void EscapeCursorNavigation()
    {
        var expandedGroups = host._collab.View.Messages.Items
            .OfType<SubagentGroupItem>()
            .Where(static group => group.Coordinator.IsExpanded)
            .ToList();
        if (expandedGroups.Count > 0)
        {
            foreach (var group in expandedGroups)
            {
                group.Coordinator.IsExpanded = false;
            }

            return;
        }

        host._inputState.CursorNav.Exit();
    }
}
