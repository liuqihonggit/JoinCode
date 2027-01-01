namespace NativeTui.Core.Repl;

internal sealed partial class InteractionController {
    /// <summary>补全激活时的专属键拦截（基准 Autocomplete 上下文 + S10 @ 文件补全）：
    /// 斜杠下拉激活：Up/Down 循环导航、Tab 接受不执行、Enter 接受并提交、Esc 仅关建议（优先于打断/清输入/退出）；
    /// @ 文件下拉激活（斜杠未激活时 — 互斥）：Up/Down 导航、Tab/Right 接受替换 @token、Esc 仅关 @ 建议；
    /// ghost 激活（下拉互斥为空）：RightArrow（光标在末尾）接受幽灵补全、Esc 仅关 ghost；
    /// 其余键返回 false 走正常编辑路径（编辑后刷新建议）。</summary>
    public bool HandleSuggestionKey(KeyPress key)
    {
        if (TryHandleShellSuggestionKey(key)) return true;
        if (TryHandleAtSuggestionKey(key)) return true;
        return TryHandleSuggestOrGhostKey(key);
    }

    private bool TryHandleShellSuggestionKey(KeyPress key)
    {
        // TASK074 D3 — shell 命令补全激活态（bash mode 下；斜杠/@ 建议互斥为空不可达）
        if (host._shellState.Items is not { Count: > 0 } || host._inputState.Suggester is { IsActive: true } || host._atState.Items is not null)
            return false;
        switch (key.Kind)
        {
            case KeyKind.UpArrow when !key.Shift && !key.Ctrl && !key.Meta:
                host._shellState.Index = (host._shellState.Index - 1 + host._shellState.Items.Count) % host._shellState.Items.Count;
                return true;
            case KeyKind.DownArrow when !key.Shift && !key.Ctrl && !key.Meta:
                host._shellState.Index = (host._shellState.Index + 1) % host._shellState.Items.Count;
                return true;
            case KeyKind.Tab:
            case KeyKind.RightArrow when host._inputState.Input.CursorCol == host._inputState.Input.Text.Length:
                AcceptShellSuggestion();
                return true;
            case KeyKind.Escape:
                host._shellState.Items = null;
                host._shellState.Index = 0;
                return true;
            default:
                return false;
        }
    }

    private bool TryHandleAtSuggestionKey(KeyPress key)
    {
        // S10 接线 — @ 文件补全激活态（斜杠建议优先 — 其激活时 @ 投影为空不可达）
        if (host._atState.Items is not { Count: > 0 } || host._inputState.Suggester is { IsActive: true })
            return false;
        switch (key.Kind)
        {
            case KeyKind.UpArrow when !key.Shift && !key.Ctrl && !key.Meta:
                host._atState.Index = (host._atState.Index - 1 + host._atState.Items.Count) % host._atState.Items.Count;
                return true;
            case KeyKind.DownArrow when !key.Shift && !key.Ctrl && !key.Meta:
                host._atState.Index = (host._atState.Index + 1) % host._atState.Items.Count;
                return true;
            case KeyKind.Tab:
            case KeyKind.RightArrow when host._inputState.Input.CursorCol == host._inputState.Input.Text.Length:
            case KeyKind.Return:
                AcceptAtSuggestion();
                return true;
            case KeyKind.Escape:
                host._atState.SuppressedToken = CurrentAtToken(host._inputState.Input.Text, host._inputState.Input.CursorCol);
                host._atState.Items = null;
                return true;
            default:
                return false;
        }
    }

    private bool TryHandleSuggestOrGhostKey(KeyPress key)
    {
        if (host._inputState.Suggester is not { } suggester) return false;
        if (suggester.IsActive) return HandleActiveSuggesterKey(suggester, key);
        if (suggester.GhostSuffix.Length == 0) return false;
        if (key.Kind == KeyKind.RightArrow && host._inputState.Input.CursorCol == host._inputState.Input.Text.Length) {
            FillInput(host._inputState.Input.Text + suggester.GhostSuffix, cursorToStart: false);
            UpdateSuggestions();
            return true;
        }
        if (key.Kind == KeyKind.Escape) {
            suggester.Dismiss();
            return true;
        }
        return false;
    }

    private bool HandleActiveSuggesterKey(SlashSuggester suggester, KeyPress key)
    {
        switch (key.Kind) {
            case KeyKind.UpArrow when !key.Shift && !key.Ctrl && !key.Meta: suggester.Move(-1); return true;
            case KeyKind.DownArrow when !key.Shift && !key.Ctrl && !key.Meta: suggester.Move(1); return true;
            case KeyKind.Tab: AcceptSuggestion(execute: false); return true;
            case KeyKind.Return:
                if (ShouldSubmitTypedArgument(suggester)) { host.Submit(); return true; }
                AcceptSuggestion(execute: true);
                return true;
            case KeyKind.Escape: suggester.Dismiss(); return true;
            default: return false;
        }
    }

    /// <summary>参数模式回车按输入原文执行（TASK407）— 仅在子开关开启、真实值清单、且用户未用方向键选中某行时触发。</summary>
    private static bool ShouldSubmitTypedArgument(SlashSuggester suggester) =>
        suggester.ArgumentEnterTypedEnabled
        && suggester.IsArgumentMode
        && suggester.HasRealArgumentValues
        && !suggester.SelectionMoved;

    /// <summary>接受选中建议（基准 applyCommandSuggestion）— 命令模式：Tab 补全 "/命令 "（尾随空格进参数态）/
    /// Enter 直接提交 "/命令"；参数模式（IsArgumentMode）：真实值清单时补全 "/命令 参数 " 或提交 "/命令 参数"，
    /// 仅占位提示（HasRealArgumentValues=false，如 "&lt;question&gt;"）时 Tab 不填入、Enter 提交输入原文
    ///（修复：占位符被当参数值填入提交，`/btw &lt;question&gt;` 字面量发给了 AI）。</summary>
    public void AcceptSuggestion(bool execute)
    {
        if (host._inputState.Suggester?.Selected is not { } selected)
        {
            return;
        }

        if (host._inputState.Suggester.IsArgumentMode && !host._inputState.Suggester.HasRealArgumentValues)
        {
            if (execute)
            {
                host.Submit();
            }

            return;
        }

        string completed;
        if (host._inputState.Suggester.IsArgumentMode)
        {
            var text = host._inputState.Input.Text;
            var lastSpace = text.LastIndexOf(' ');
            if (lastSpace <= 0)
            {
                return;
            }

            // 保留命令名（含别名）与全部前置参数 token，仅替换当前正在补全的最后一个 token。
            completed = text[..(lastSpace + 1)] + selected.Name;
        }
        else
        {
            completed = $"/{selected.Name}";
        }

        FillInput(execute ? completed : completed + " ", cursorToStart: false);
        UpdateSuggestions();
        if (execute)
        {
            host.Submit();
        }
    }

    /// <summary>历史导航（inline 主模式）— 上=翻旧（光标置行首，基准 cursorToStart）、下=翻新（恢复草稿光标置末尾）；
    /// 到底/到顶保持不动（不回绕）；viewport 旧模式保留滚动语义。</summary>
    public void NavigateHistory(int direction)
    {
        if (!host._renderState.Inline)
        {
            host._collab.View.Messages.ScrollBy(direction * 3);
            return;
        }

        HistoryEntry entry;
        if (direction < 0)
        {
            // TASK074 D4 — 按 InputMode 过滤历史（bash mode 只翻 ! 前缀，prompt mode 只翻非 ! 前缀；
            // 对齐基准 useArrowKeyHistory.ts:42-48 entryMode !== modeFilter continue）
            var wantBash = host._hostState.InputMode == InputMode.Bash;
            while (true)
            {
                if (!host._inputState.History.TryUp(out entry, host._inputState.Input.Text))
                {
                    return;
                }

                if (entry.Text.Length == 0 || ReplShell.IsBashHistoryEntry(entry.Text) == wantBash)
                {
                    break;
                }
            }
        }
        else if (!host._inputState.History.TryDown(out entry))
        {
            return;
        }

        // DSG045 — 登记随条目回放：恢复文本 + 历史粘贴登记注入 tracker（提交展开闭环）
        host._uiState.ProgrammaticFill = true;
        host._inputState.Input.ReplaceWithPasted(entry.Text, entry.PastedContents, cursorToStart: direction < 0);
    }

    /// <summary>历史条目是否 bash 命令（! 前缀 — TASK074 D4 mode 过滤判定）。</summary>
    public static bool IsBashHistoryEntry(string text) => text.Length > 0 && text[0] == '!';

    /// <summary>程序化填充输入（历史导航/补全接受）— 设置跳过标记，HandleKey 尾部不刷新建议。</summary>
    public void FillInput(string text, bool cursorToStart)
    {
        host._uiState.ProgrammaticFill = true;
        host._inputState.Input.Replace(text, cursorToStart);
        // TASK066 E3 — 程序化填充刷新 vim 镜像（历史导航/补全接受/排队弹回/编辑器回填 —
        // DrainEngine 跨线程路径不经 HandleRawKeyPress 统一同步点，各自在此刷新）
        host.SyncVimMirror();
    }

    /// <summary>刷新建议（用户编辑路径；建议状态机内部判定触发条件）+ S10 @ 文件补全刷新
    ///（斜杠建议优先互斥 — 其激活时 @ 投影清空）。</summary>
    public void UpdateSuggestions()
    {
        host._inputState.Suggester?.Update(host._inputState.Input.Text);
        UpdateAtSuggestions();
        UpdateShellSuggestions();
    }

    /// <summary>At 建议是否已被 Esc 抑制 — 只对「已存在的 token」生效：
    /// 裸 @ 的 token 是空串，若把空串当「未抑制」哨兵，刚键入的 @ 会被判成已抑制而弹不出候选。</summary>
    /// <param name="token">光标前 @ 之后的片段（裸 @ 为空串）。</param>
    /// <param name="suppressedToken">上次 Esc 抑制的 token；null = 未抑制。</param>
    public static bool IsAtTokenSuppressed(string token, string? suppressedToken) =>
        suppressedToken is not null && string.Equals(token, suppressedToken, StringComparison.Ordinal);

    /// <summary>@ 文件补全刷新（S10 接线 — 基准 useTypeahead fileSuggestions 分支）：
    /// 光标处前最近 @token（token 内无空白）且斜杠建议未激活时投影建议清单
    ///（CommandSuggestion 形态：Name=相对路径，喂 SuggestionBox 复用渲染）；
    /// 抑制 token 解除（Esc 关闭后输入变化才重新建议）；token 变化时选中索引重置。</summary>
    public void UpdateAtSuggestions()
    {
        var token = CurrentAtToken(host._inputState.Input.Text, host._inputState.Input.CursorCol);
        if (token is null || IsAtTokenSuppressed(token, host._atState.SuppressedToken) || host._inputState.Suggester is { IsActive: true } || host._inputState.AtFileSuggester is null)
        {
            host._atState.Items = null;
            host._atState.Index = 0;
            if (token is null || token != host._atState.SuppressedToken)
            {
                host._atState.SuppressedToken = null;
            }

            return;
        }

        var suggestions = host._inputState.AtFileSuggester.Suggest(token);
        if (suggestions.Count == 0)
        {
            host._atState.Items = null;
            host._atState.Index = 0;
            return;
        }

        host._atState.Items = suggestions
            .Select(static file => new CommandSuggestion(file.RelativePath, string.Empty, [], IsHidden: false, Kind: SuggestKind.File))
            .ToList();
        host._atState.Index = 0;
    }

    /// <summary>shell 命令补全刷新（TASK074 D3 — 基准 useTypeahead getShellCompletions 分支）：
    /// bash mode 下按输入前缀过滤 PATH 可执行文件投影建议清单；非 bash mode 或斜杠/@ 建议激活时清空
    ///（互斥优先级：斜杠 > @ 文件 > shell）。</summary>
    public void UpdateShellSuggestions()
    {
        if (host._hostState.InputMode != InputMode.Bash || host._inputState.Suggester is { IsActive: true } || host._atState.Items is { Count: > 0 })
        {
            host._shellState.Items = null;
            host._shellState.Index = 0;
            return;
        }

        var suggestions = host._inputState.ShellCompleter.Complete(host._inputState.Input.Text);
        if (suggestions.Count == 0)
        {
            host._shellState.Items = null;
            host._shellState.Index = 0;
            return;
        }

        host._shellState.Items = suggestions;
        host._shellState.Index = 0;
    }

    /// <summary>提取光标处前最近的 @token（S10 接线）— 从光标向前扫描到文本头或空白（空格/换行），
    /// 遇 '@' 返回其后到光标的片段；无 '@'/跨空白返回 null（裸 @ 空 token 也触发 — 全部文件列举）。</summary>
    public static string? CurrentAtToken(string text, int cursorCol)
    {
        var clamped = Math.Clamp(cursorCol, 0, text.Length);
        for (var i = clamped - 1; i >= 0; i--)
        {
            var ch = text[i];
            if (ch is ' ' or '\n' or '\t' or '\r')
            {
                return null;
            }

            if (ch == '@')
            {
                return text[(i + 1)..clamped];
            }
        }

        return null;
    }

    /// <summary>接受选中的 @ 文件建议（S10 接线）— 光标前 @token 替换为 @+选中相对路径
    ///（ReplaceAt 光标置替换段末尾，中部替换不跳尾）；程序化填充标记防触发建议刷新
    ///（替换后 token 已是完整路径，无继续补全语义）；建议态清空。</summary>
    public void AcceptAtSuggestion()
    {
        if (host._atState.Items is not { Count: > 0 } || CurrentAtToken(host._inputState.Input.Text, host._inputState.Input.CursorCol) is not { } token)
        {
            return;
        }

        var selected = host._atState.Items[Math.Clamp(host._atState.Index, 0, host._atState.Items.Count - 1)].Name;
        var tokenStart = host._inputState.Input.CursorCol - token.Length - 1;
        var replaced = $"{host._inputState.Input.Text[..(tokenStart + 1)]}{selected}{host._inputState.Input.Text[host._inputState.Input.CursorCol..]}";
        host._uiState.ProgrammaticFill = true;
        host._inputState.Input.ReplaceAt(replaced, tokenStart + 1 + selected.Length);
        host._atState.Items = null;
        host._atState.Index = 0;
    }

    /// <summary>接受 shell 命令补全建议（TASK074 D3 — 基准 typeahead applyCommandSuggestion）：
    /// Tab/Right 接受选中建议，替换整个输入为完整命令名 + 尾随空格（进参数态），光标置末尾。</summary>
    public void AcceptShellSuggestion()
    {
        if (host._shellState.Items is not { Count: > 0 })
        {
            return;
        }

        var selected = host._shellState.Items[Math.Clamp(host._shellState.Index, 0, host._shellState.Items.Count - 1)].Name;
        FillInput(selected + " ", cursorToStart: false);
        host._shellState.Items = null;
        host._shellState.Index = 0;
    }
}
