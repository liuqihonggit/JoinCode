namespace NativeTui.Core.Repl;

/// <summary>输入控制器 — 从 ReplShell 提取的独立顶层类（提取类）。</summary>
internal sealed class InputController(ReplShell host) {
    /// <summary>排空键盘事件（非阻塞）— 输入泵通道（RawStdinPump / Win32InputPump）
    /// 排空已解析键统一分派；泵内归一/paste 重组语义见各实现。</summary>
    /// <summary>输入区视觉行垂直移动薄封装（L4 接线 — cols 取当前终端宽，成功 true = 键已消化）。</summary>
    public bool TryMoveInputVisual(int dy) => host._inputState.Input.TryMoveVisualVertically(dy, host._sizeSource.Current.Cols);

    public bool DrainInput() => host._inputPump.Drain(HandleRawKeyPress);



    /// <summary>bash 续行判定（7.11 — 基准 multiline 光标前为 \）：Enter 删 \ 插换行不提交。</summary>
    public bool IsBackslashContinue() =>
        host._inputState.Input.CursorCol > 0
        && host._inputState.Input.Text.Length > 0
        && host._inputState.Input.Text[host._inputState.Input.CursorCol - 1] == '\\';

    /// <summary>按键归一 + 分派（对齐基准 useTextInput.mapKey 优先级顺序 — 测试经 ConsoleKeyInfo 全链注入）；
    /// 文本变化才刷新建议（导航/移动键不重置选中索引；程序化填充跳过 — 历史导航不触发补全）。</summary>
    public void HandleKey(ConsoleKeyInfo keyInfo)
    {
        var key = ConsoleKeyAdapter.ToKeyPress(keyInfo);
        if (key is null)
        {
            return;
        }

        HandleRawKeyPress(key);
    }

    /// <summary>按键直入分派（S7 接线 — paste 重组通道 + 测试 KeyPress 注入面）—
    /// 共用 textBefore/建议刷新链（paste 后文本变化同样刷新 @ 文件补全）。</summary>
    public void HandleRawKeyPress(KeyPress key)
    {
        // TASK106 — 键入即清选区：Release 后选区高亮按基准保留（copySelectionNoClear「留观」），
        // 但用户一开始打字，高亮仍压在输入框边框/文字上会被当成渲染残留（真机：拖拽后边框像断了一截）。
        // Mouse 事件不清 — Press 重锚选区、Release 触发复制都在鼠标链路里。
        // TASK415 — 例外：选区存在时按 Ctrl+C（app:interrupt 键位同形）优先复制选中文本并清选区，
        // 不打断回合、不触发退出确认（对齐 Kimi Code 2.6 全屏 Ctrl-C 复制选区）。
        if (key.Kind != KeyKind.Mouse && host._inputState.Selection.HasSelection)
        {
            if (ReplShell.CtrlCCopySelection
                && key is { Ctrl: true, Meta: false, Kind: KeyKind.Char, Input: "c" }
                && host.TryCopySelection())
            {
                return;
            }

            host._inputState.Selection.Clear();
        }

        host._collab.ModeReasserter.MarkInputReceived(Environment.TickCount64);
        var textBefore = host._inputState.Input.Text;
        HandleKeyPress(key);
        // TASK066 E3 — vim 镜像统一同步点（基准 useVimInput 每次按键实时读宿主真身
        // props.value/textInput.offset，useVimInput.ts:72/82/182 — C# 引擎持镜像经 Sync 通道等价）：
        // 覆盖用户编辑链（INSERT 透传/NORMAL PassThrough/Enter 提交清空）与 HandleKeyPress 内
        // 程序化填充（历史导航/补全接受）；跨线程回填路径在 FillInput 内各自同步
        host.SyncVimMirror();
        if (host._uiState.ProgrammaticFill)
        {
            host._uiState.ProgrammaticFill = false;
            return;
        }

        if (host._inputState.Input.Text != textBefore)
        {
            // 用户开始输入（空 → 非空，逐字插入/粘贴落字同路径）：清失败标记，占位提示恢复默认；
            // 程序化填充（历史导航/补全接受）在上方 ProgrammaticFill 分支已早退，不到这里
            if (textBefore.Length == 0 && host._inputState.Input.Text.Length > 0)
            {
                host._hostState.TurnFailed = false;
                host._collab.View.TurnFailed = false;
            }

            // E4 接线 — 文本变化即修剪孤儿附件（占位被删的附件清除 — 对齐基准
            // PromptInput.tsx:1185-1200 useEffect on input；导航/移动键不变文本不修剪）
            PruneOrphanedAttachments();
            host.UpdateSuggestions();
        }
    }

    /// <summary>按键分派 — 权限对话框模态优先（数字/Esc/上下/Enter 路由对话框）→ 模型选择器模态
    /// （M7-6：Esc/上下/Enter 路由选择器）→ 搜索模态（Ctrl+R 反向搜索）→ 消息光标导航模态
    /// （交互层 Step1：光标激活时 ↑↓/kj/Shift 跳转/Enter 展开/Esc 两级退出）→ 后台任务面板
    /// 选中导航模态（M8-8 登记遗留：选中态激活时 ↑↓/kj 移动/Enter 查看/x 停止/Esc 退出，
    /// 其余键吞掉 — 与光标导航互斥且后于其分派）→ 补全激活专属键
    /// （Up/Down 导航/Tab 接受/Enter 执行/Esc 关闭，基准 Autocomplete 上下文优先于 Chat）
    /// → transcript 全屏模态（S6 收敛：Controller.IsActive 时整屏独占 — 激活时光标态不可达
    /// （进入被建议后分派拦截），j/k 归 transcript less 键位）
    /// → 帮助面板模态（S6：空闲态 '?' 弹出/Esc 关闭）
    /// ，其余 Emacs 编辑（Ctrl/Meta 词操作 + kill ring），控制键走编辑/提交/权限，字符插入。
    /// 全局键层表驱动（TASK066 B4 — esc 识别（chat:cancel）与 ctrl 组合分派走 host._keybindings
    /// 键位表查询：单键 MatchAction / 序列 MatchSequence / 首键 IsSequenceStart；模态内部键保持硬编码）。</summary>
    public void HandleKeyPress(KeyPress key)
    {
        // 防御归一 — 真实终端已由解析层归一（ESC[Z / kitty CSI 9;*u / ConsoleKeyAdapter），
        // 这里再兜底一次合成/遗留通道的 Tab+Shift，确保它与 BackTab 走同一权限循环语义。
        if (key is { Kind: KeyKind.Tab, Shift: true })
        {
            key = key with { Kind = KeyKind.BackTab };
        }

        if (HandlePreDispatchKey(key)) return;
        if (TryRouteModalKey(key)) return;
        if (TryHandleScrollKey(key)) return;
        if (TryHandleModeKey(key)) return;
        if (TryHandleEditingShortcut(key)) return;
        if (TryHandleBasicEditingKey(key)) return;
        HandleCharOrPageKey(key);
    }

    /// <summary>主视图滚动动作查询（Scroll 上下文默认绑定：PageUp/PageDown/Ctrl+Home/Ctrl+End）。
    /// TASK428 — Shift+PageUp/PageDown 兜底映射：默认绑定未带 Shift 修饰，键位表未命中时
    /// 显式归到翻页动作，保证 Shift 组合键始终可滚动历史（用户表改绑不影响该兜底）。</summary>
    private KeybindingAction? ResolveScrollAction(KeyPress key)
    {
        if (host._keybindings.MatchAction(KeybindingContext.Scroll, key) is not { } action)
        {
            if (key.Shift && key.Kind is KeyKind.PageUp or KeyKind.PageDown)
            {
                return key.Kind == KeyKind.PageUp ? KeybindingAction.ScrollPageUp : KeybindingAction.ScrollPageDown;
            }

            return null;
        }

        return action is KeybindingAction.ScrollPageUp or KeybindingAction.ScrollPageDown or KeybindingAction.ScrollTop or KeybindingAction.ScrollBottom
            ? action
            : null;
    }

    /// <summary>TASK428 — inline 实时视图翻页键资格：Shift+PageUp/PageDown 始终放行；
    /// 非修饰键仅在输入为空/单行且消息区可滚动（MaxScroll &gt; 0）时翻页；
    /// 多行输入或无历史保持既有输入行首/行尾语义；钉底态 PageDown 无下方历史，回退行尾语义。</summary>
    private bool ScrollKeyEligibleInRealtimeInline(KeyPress key, KeybindingAction action)
    {
        if (key.Shift)
        {
            return true;
        }

        var input = host._inputState.Input;
        if (input.IsMultiline)
        {
            return false;
        }

        var messages = host._collab.View.Messages;
        // inline 实时帧高=内容全高（非浏览态 MaxScroll 常为 0），需以内容高对比视口高（rows−1）判断可滚性。
        var cols = host._sizeSource.Current.Cols;
        var viewportRows = Math.Max(1, host._sizeSource.Current.Rows - 1);
        var scrollable = messages.MaxScroll > 0
            || host._collab.View.MeasureContentHeight(cols) > viewportRows;
        if (!scrollable)
        {
            return false;
        }

        if (action == KeybindingAction.ScrollPageDown && messages.Sticky)
        {
            return false;
        }

        return true;
    }

    /// <summary>主视图滚动键分派（键位表驱动 — 用户改绑/解绑 Scroll 动作即生效）。
    /// inline 实时视图：Shift+PageUp/PageDown 始终翻页；非修饰键在空/单行输入且有历史时翻页，
    /// 其余归输入行首/行尾；进入浏览态（滚轮上翻/PageUp）或全屏视口后按既有翻页语义。</summary>
    private bool TryHandleScrollKey(KeyPress key)
    {
        if (ResolveScrollAction(key) is not { } action)
        {
            return false;
        }

        if (host._renderState.Inline && !host._renderState.InlineBrowse
            && action is KeybindingAction.ScrollPageUp or KeybindingAction.ScrollPageDown
            && !ScrollKeyEligibleInRealtimeInline(key, action))
        {
            return false;
        }

        var page = Math.Max(1, host._sizeSource.Current.Rows - 8);
        switch (action)
        {
            case KeybindingAction.ScrollPageUp:
                host.ScrollMain(-page);
                return true;
            case KeybindingAction.ScrollPageDown:
                host.ScrollMain(page);
                return true;
            case KeybindingAction.ScrollTop:
                host.ScrollMain(-1_000_000);
                return true;
            case KeybindingAction.ScrollBottom:
                host.ScrollMainToBottom();
                return true;
            default:
                return false;
        }
    }

    private bool HandlePreDispatchKey(KeyPress key)
    {
            // A7 接线 — 焦点事件拦截（DEC 1004 CSI I/O）：吞掉不分派（不插入字符），
            // 更新失焦态 + 转发协调器（标题动画暂停/恢复）
            if (key.Kind is KeyKind.FocusIn or KeyKind.FocusOut)
            {
                host._hostState.FocusBlurred = key.Kind == KeyKind.FocusOut;
                host._hostState.TerminalStatus?.SetFocused(!host._hostState.FocusBlurred);
                return true;
            }

            // TASK066 C5+C6 接线 — 鼠标事件拦截（对齐焦点拦截先例）：吞掉不进按键链
            //（不插字符/不清序列前缀 — 鼠标不是按键），路由模态互斥 + 滚轮滚动 + 选区交互
            if (key.Kind == KeyKind.Mouse && key.Mouse is { } mouseEvent)
            {
                host.HandleMouseEvent(mouseEvent);
                return true;
            }

            // M2 序列前缀清除 — 非 ctrl 键（打字/箭头/Esc 等）插断序列前缀（B4 数据源化后清首键记录）：
            // 防陈旧前缀被后续第二键误触序列（HandleCtrlKey 入口只清 ctrl 键路径）；
            // TASK407 — 先尝试匹配「ctrl+首键 + 普通字符」序列（Ctrl+X o 专注模式），命中消费则不入编辑链。
            if (!key.Ctrl && host._hostState.SequenceFirstKey is { } sequenceFirst)
            {
                host._hostState.SequenceFirstKey = null;
                if (key.Kind == KeyKind.Char && !key.Meta
                    && host._keybindings.MatchSequence(KeybindingContext.Chat, [sequenceFirst, key]) is { } sequenceAction
                    && DispatchCtrlAction(sequenceAction))
                {
                    return true;
                }
            }

            // TASK109 P19 — inline 浏览态遇任意按键即退出（用户在浏览历史时开始操作输入 → 回到实时视图）；
            // 主视图滚动键例外（PageUp/PageDown/Shift+PageUp/PageDown/Ctrl+Home/Ctrl+End 在浏览态内继续翻看历史）。
            if (ResolveScrollAction(key) is null)
            {
                host.ExitInlineBrowse();
            }

        return false;
    }

    private bool TryRouteModalKey(KeyPress key)
    {
        if (TryRoutePrimaryModalKey(key)) return true;
        if (TryRouteDialogModalKey(key)) return true;
        return TryRouteSecondaryModalKey(key);
    }

    private bool TryRoutePrimaryModalKey(KeyPress key)
    {
        if (host._hostState.Permission.IsPending) { host.HandlePermissionKey(key); return true; }
        if (host._dialogs.CommandDialog.IsPending) { host.HandleCommandDialogKey(key); return true; }
        if (host._dialogs.AskQuestions.IsPending) { host.HandleAskQuestionKey(key); return true; }
        if (host._dialogs.ModelPicker.IsPending) { host.HandleModelPickerKey(key); return true; }
        return false;
    }

    private bool TryRouteDialogModalKey(KeyPress key)
    {
        if (host._dialogs.ExportDialog is not null) { host.HandleExportDialogKey(key); return true; }
        if (host._dialogs.QuickOpenDialog is not null) { host.HandleQuickOpenKey(key); return true; }
        if (host._dialogs.GlobalSearchDialog is not null) { host.HandleGlobalSearchKey(key); return true; }
        if (host._dialogs.SessionPickerDialog is not null) { host.HandleSessionPickerKey(key); return true; }
        if (host._dialogs.IdleReturnDialog is not null) { host.HandleIdleReturnKey(key); return true; }
        if (host._hostState.Search is not null) { host.HandleSearchKey(key); return true; }
        if (host._inputState.CursorNav.IsCursorActive) { host.HandleCursorNavKey(key); return true; }
        return false;
    }

    private bool TryRouteSecondaryModalKey(KeyPress key)
    {
        if (host._dialogs.BackgroundTaskDetailOpen) { host.HandleBackgroundTaskDetailKey(key); return true; }
        if (host._collab.View.BackgroundTasks.IsSelectionActive) { host.HandleBackgroundTaskSelectionKey(key); return true; }
        if (host.HandleSuggestionKey(key)) return true;
        if (host._transcript.IsActive) { host.HandleTranscriptKey(key); return true; }
        if (host._hostState.HelpOpen) { host.HandleHelpKey(key); return true; }
        if (host.IsHelpTrigger(key)) { host.OpenHelpPanel(); return true; }
        return false;
    }

    private bool TryHandleModeKey(KeyPress key)
    {
            // TASK066 板块 E 连线 E3 — vim 键路由（插位：帮助触发之后、x 停止任务/全局 esc 键之前 —
            // 基准 vim 层是输入组件最外包装 useVimInput.ts:175-295，模态/overlay 优先于输入组件，
            // 上述全部模态分支先行 return 保证挂起时 vim 不劫持；'?' 帮助触发在前保持可达（基准
            // NORMAL 态 '?' 经 useVimInput.ts:288-294 onChange('?') 间接路径仍触发帮助）；'x' 停止
            // 任务被 vim 吞（基准 NORMAL 态 x 进命令状态机 executeX 空文本 no-op — 空闲空输入
            // 停止入口 vim 开启时不可达，对齐基准）；INSERT 透传原编辑链（引擎仅记账）、NORMAL
            // 拦截驱动命令状态机、Esc 分流见 TryHandleVimKey；vim 关闭（null）零行为变化
            if (host._inputState.VimEngine is not null && host.TryHandleVimKey(key))
            {
                return true;
            }

            // M8-8 后续 — 空闲态 x 停止后台任务（置于帮助面板之后：面板有 running 条目时 x 优先停止，
            // 无 running 时 x 落入下方字符插入 — 打字语义不受影响）
            if (host.IsStopTaskTrigger(key))
            {
                host.StopRunningBackgroundTask();
                return true;
            }

            // M8-8 登记遗留 — Shift+Down 进入后台任务面板选中态（基准 useBackgroundTaskNavigation.ts:181-189：
            // 有后台任务时进入导航；与下方 Shift+Up 进消息光标导航对称）。门槛 = 空闲空输入 + 面板有
            // running 条目（忙时/打字中不进入 — 回合中面板仍渲染但不可交互；无 running 落入下方
            // 历史导航；不需停止委托 — 导航与查看无外部依赖，x 停止在选中态内降级无操作）
            if (key is { Kind: KeyKind.DownArrow, Shift: true, Ctrl: false, Meta: false }
                && !host.IsBusy
                && host._inputState.Input.Text.Length == 0
                && host._collab.View.BackgroundTasks.HasRunning)
            {
                host.BeginBackgroundTaskSelection();
                return true;
            }

            if (key is { Kind: KeyKind.UpArrow, Shift: true, Ctrl: false, Meta: false })
            {
                host.BeginCursorNavigation();
                return true;
            }

            // chat:cycleMode 键位表驱动（默认 shift+tab → BACKTAB）— 与 chat:cancel 同口径，
            // 用户改绑/解绑即生效；放在模态路由之后保证补全/对话框已有专属处理优先。
            if (host._keybindings.MatchAction(KeybindingContext.Chat, key) == KeybindingAction.ChatCycleMode)
            {
                host.CyclePermissionMode();
                return true;
            }

            // TASK066 B4 — esc 键识别走表（chat:cancel 默认绑定 escape — 用户表改绑/解绑即生效）；
            // 语义分支保持不动：忙时排队弹回/双击打断（时间窗逻辑在 HandleEscape）、闲时清输入
            //（输入框空/有内容语义分流沿用 — 只换键识别不换语义）
            if (host._keybindings.MatchAction(KeybindingContext.Chat, key) == KeybindingAction.ChatCancel)
            {
                host.HandleEscape();
                return true;
            }

            return TryHandleQuickPanelTriggers(key);
    }

    private bool TryHandleQuickPanelTriggers(KeyPress key)
    {
        // S12 四域接线 — ctrl+shift+p 快速打开 / ctrl+shift+f 全局搜索触发键位
        if (ReplShell.IsQuickOpenTrigger(key))
        {
            host.BeginQuickOpen();
            return true;
        }
        if (ReplShell.IsGlobalSearchTrigger(key))
        {
            host.BeginGlobalSearch();
            return true;
        }
        return false;
    }

    private bool TryHandleEditingShortcut(KeyPress key)
    {
            if (key.Ctrl && key.Kind is KeyKind.LeftArrow or KeyKind.RightArrow)
            {
                MoveWord(key.Kind == KeyKind.LeftArrow ? -1 : 1);
                return true;
            }

            if (key.Kind == KeyKind.Backspace)
            {
                if (key.Meta || key.Ctrl)
                {
                    host._inputState.Input.KillWordBefore();
                }
                else
                {
                    host._inputState.Input.Backspace();
                }

                return true;
            }

            if (key.Kind == KeyKind.Delete)
            {
                if (key.Meta)
                {
                    host._inputState.Input.KillToLineEnd();
                }
                else
                {
                    host._inputState.Input.Delete();
                }

                return true;
            }

            if (key.Ctrl && key.Kind == KeyKind.Char)
            {
                HandleCtrlKey(key);
                return true;
            }

            if (key.Meta && key.Kind == KeyKind.Char)
            {
                HandleMetaKey(key);
                return true;
            }
        return false;
    }

    private bool TryHandleBasicEditingKey(KeyPress key)
    {
        switch (key.Kind)
        {
            case KeyKind.Return when key.Shift || key.Meta:
                host._inputState.Input.InsertNewline();
                return true;
            case KeyKind.Return when IsBackslashContinue():
                host._inputState.Input.Backspace();
                host._inputState.Input.InsertNewline();
                return true;
            case KeyKind.Return:
                host.Submit();
                return true;
            case KeyKind.LeftArrow:
                host._inputState.Input.Left();
                return true;
            case KeyKind.RightArrow:
                host._inputState.Input.Right();
                return true;
            case KeyKind.UpArrow when TryMoveInputVisual(-1):
                return true;
            case KeyKind.DownArrow when TryMoveInputVisual(1):
                return true;
            case KeyKind.UpArrow:
                host.NavigateHistory(-1);
                return true;
            case KeyKind.DownArrow:
                host.NavigateHistory(1);
                return true;
            case KeyKind.Home:
                host._inputState.Input.HomeVisual(host._sizeSource.Current.Cols);
                return true;
            case KeyKind.End:
                host._inputState.Input.EndVisual(host._sizeSource.Current.Cols);
                return true;
            case KeyKind.Paste:
                HandlePaste(key.Input);
                return true;
            default:
                return false;
        }
    }

    private void HandleCharOrPageKey(KeyPress key)
    {
        switch (key.Kind)
        {
            case KeyKind.Char:
                HandleCharKey(key);
                break;
            case KeyKind.PageUp:
                host._inputState.Input.Home();
                break;
            case KeyKind.PageDown:
                host._inputState.Input.End();
                break;
        }
    }

    private void HandleCharKey(KeyPress key)
    {
        if (host._hostState.InputMode == InputMode.Prompt && host._inputState.Input.Text.Length == 0 && key.Input == "!")
        {
            host.SetInputMode(InputMode.Bash);
            return;
        }
        if (key.Input.Length == 1)
        {
            if (!char.IsSurrogate(key.Input[0])) host._inputState.Input.Insert(key.Input[0]);
        }
        else if (key.Input.Length == 2 && char.IsHighSurrogate(key.Input[0]) && char.IsLowSurrogate(key.Input[1]))
        {
            host._inputState.Input.InsertText(key.Input);
        }
    }

    /// <summary>
    /// 粘贴分桶分派（E4 接线 — 对齐基准 usePasteHandler.ts:126-175 粘贴分桶决策序）：
    /// ImagePasteDetector.Detect 把粘贴块分桶为图片路径行 + 非图片行 →
    /// 图片行经 <see cref="host._callbacks.LoadImageFromFile"/> 读取（非 null：附件登记 <see cref="AttachmentList.Add"/>
    /// + 输入区插 [Image #N] 占位 — 基准 onImagePaste PromptInput.tsx:1151-1183；
    /// null（委托未注入/读失败）：该行回退非图片处理）；非图片行 + 回退行拼接走
    /// InputBuffer.Paste 纯文本链（清洗/超阈值折叠登记 [Pasted text #N] — 零破坏）；
    /// 全图片行处理完无文本不进 Paste（基准 imagePaths 全命中且非图片行为空时无 onPaste）。
    /// 多占位间空格分隔（基准 pendingSpaceAfterPillRef 同一粘贴事件内 prefix 语义 —
    /// PromptInput.tsx:1180-1182，跨事件的 lazy space 完整形态留宿主域后续接线）。
    /// 可见行数上限 = min(rows-10, 2)（基准 PromptInput.tsx:1220 — 防多行原文直插挤爆输入区）。
    /// </summary>
    /// <param name="pastedText">bracketed paste 整块原文（可为空 — 剪贴板位图粘贴终端发空块）。</param>
    public void HandlePaste(string? pastedText)
    {
        var maxVisibleLines = Math.Min(Math.Max(0, host._sizeSource.Current.Rows - 10), PastedContentTracker.DefaultMaxVisibleLines);
        var detected = ImagePasteDetector.Detect(pastedText);
        if (!detected.HasImage)
        {
            // 纯文本路径零破坏 — 无图片路径时原样走既有 Paste 链（空块 Paste("") 无操作）
            host._inputState.Input.Paste(pastedText ?? string.Empty, maxVisibleLines);
            return;
        }

        var textLines = new List<string>(detected.NonImageLines);
        var pendingSpaceAfterPill = false;
        foreach (var match in detected.ImagePaths)
        {
            var attachment = host._callbacks.LoadImageFromFile?.Invoke(match.Path);
            if (attachment is null)
            {
                // 读失败/无文件读取能力 — 该行回退非图片处理（基准全失败回退原文粘贴的逐行形态：
                // 委托未注入时所有图片行进回退桶 = 整块降级纯文本粘贴）
                textLines.Add(match.Path);
                continue;
            }

            host._inputState.Input.MarkUndoCheckpoint();
            var (_, placeholder) = host._inputState.Attachments.Add(attachment);
            host._inputState.Input.Insert(pendingSpaceAfterPill ? " " + placeholder : placeholder);            pendingSpaceAfterPill = true;
        }

        if (textLines.Count > 0)
        {
            host._inputState.Input.Paste(string.Join("\n", textLines), maxVisibleLines);
        }
    }

    /// <summary>孤儿附件修剪（E4 接线 — 对齐基准 PromptInput.tsx:1185-1200 useEffect on input：
    /// [Image #N] 占位被删的附件清除，覆盖退格整删/Ctrl+U/逐字符删除等一切移除引用的编辑）—
    /// 挂在 HandleRawKeyPress 文本变化刷新处（编辑键路径统一钩位，纯文本无附件时空转零开销）。</summary>
    public void PruneOrphanedAttachments() => host._inputState.Attachments.PruneOrphans(host._inputState.Input.Text);

    /// <summary>Ctrl 组合分派（对齐基准 handleCtrl 表 + TASK066 B4 全局键层表驱动）：
    /// 非模态全局键匹配走 <see cref="host._keybindings"/> 查询 — 完整序列（MatchSequence）与单键
    ///（MatchAction，Chat 桶键级回退 Global）命中后经 <see cref="DispatchCtrlAction"/> 分派，
    /// 序列首键（IsSequenceStart）置前缀等待（用户表覆盖/解绑即生效）；
    /// 未接管键落字面 Emacs 编辑 switch（a/b/c/d/f/h/k/n/p/u/w/y/_ — 编辑域键位表不管辖）。
    /// 入口捕获复位 — 任何其他 ctrl 键到达即作废前缀态，无超时简化；
    /// 前缀态优先于 End() 编辑语义 — 单独 ctrl+e 仍是行尾，语义不破坏。</summary>
    public void HandleCtrlKey(KeyPress key)
    {
        var prefixKey = host._hostState.SequenceFirstKey;
        host._hostState.SequenceFirstKey = null;
        if (TryDispatchCtrlCommand(key, prefixKey)) return;
        if (host._keybindings.IsSequenceStart(KeybindingContext.Chat, key))
        {
            host._hostState.SequenceFirstKey = key;
            return;
        }
        if (TryHandleCtrlNavigationKey(key.Input)) return;
        TryHandleCtrlEditKey(key.Input);
    }

    private bool TryDispatchCtrlCommand(KeyPress key, KeyPress? prefixKey)
    {
        if (prefixKey is { } first && host._keybindings.MatchSequence(KeybindingContext.Chat, [first, key]) is { } sequenceAction
            && DispatchCtrlAction(sequenceAction))
        {
            return true;
        }
        if ((host._driver.IsBusy || host._backgroundQueries.Count > 0)
            && host._keybindings.MatchAction(KeybindingContext.Task, key) == KeybindingAction.TaskBackground)
        {
            host.ToggleQueryBackground();
            return true;
        }
        return host._keybindings.MatchAction(KeybindingContext.Chat, key) is { } action && DispatchCtrlAction(action);
    }

    private bool TryHandleCtrlNavigationKey(string input)
    {
        switch (input)
        {
            case "a": host._inputState.Input.Home(); return true;
            case "b": host._inputState.Input.Left(); return true;
            case "e": host._inputState.Input.End(); return true;
            case "f": host._inputState.Input.Right(); return true;
            case "h": host._inputState.Input.Backspace(); return true;
            case "k": host._inputState.Input.KillToLineEnd(); return true;
            case "n": host.ScrollMain(3); return true;
            case "p": host.ScrollMain(-3); return true;
            case "u": host._inputState.Input.KillToLineStart(); return true;
            case "w": host._inputState.Input.KillWordBefore(); return true;
            case "y": host._inputState.Input.Yank(); return true;
            case "_": host._inputState.Input.Undo(); return true;
            default: return false;
        }
    }

    private void TryHandleCtrlEditKey(string input)
    {
        switch (input)
        {
            case "c":
                if (host.IsBusy) host._engine.Interrupt();
                else host.HandleExitCtrlC();
                break;
            case "d":
                if (host._inputState.Input.Text.Length > 0) host._inputState.Input.Delete();
                break;
        }
    }

    /// <summary>TASK066 B4 — 全局键层表驱动分派（ctrl/meta 组合键路径，MatchAction/MatchSequence 命中后路由）：
    /// chat:cancel→取消/打断（esc 识别在 HandleKeyPress 表查询，ctrl 改绑路径在此分派 —
    /// 语义分支忙时排队弹回/双击打断/闲时清输入在 HandleEscape 统一承载）；
    /// chat:externalEditor→外部编辑器 / app:toggleTranscript→转录切换 / app:redraw→强制重绘 /
    /// history:search→反向搜索 / chat:stash→输入暂存 / app:exit→双击退出（空输入门槛 — 有文本时
    /// 返回 false 落 ctrl+d 删除字符编辑语义）；
    /// chat:imagePaste→剪贴板贴图（TASK066 板块 E 收尾 — win 默认 alt+v 经 HandleMetaKey 表查询
    /// 路由至此 / 其余平台 ctrl+v 经 HandleCtrlKey 路由至此）；
    /// app:interrupt 恒 false — 保留键 ctrl+c 固定复制（TASK059 退出安全决策；打断由 Esc 双击承载，
    /// 表绑定 app:interrupt 不新增打断通道）；
    /// 其余 action 返回 false 落 HandleCtrlKey 字面编辑 switch（编辑域/未接线 action 不管辖）。
    /// </summary>
    /// <param name="action">表命中的键位动作。</param>
    /// <returns>是否已消费（true = 分派完成，不再落编辑键路径）。</returns>
    public bool DispatchCtrlAction(KeybindingAction action)
    {
        switch (action)
        {
            case KeybindingAction.ChatCancel: // chat:cancel（默认 escape — 改绑 ctrl 组合键在此承接取消语义）
                host.HandleEscape();
                return true;
            case KeybindingAction.ChatExternalEditor: // chat:externalEditor（默认 ctrl+g / ctrl+x ctrl+e）
                host.LaunchExternalEditor();
                return true;
            case KeybindingAction.AppToggleTranscript: // app:toggleTranscript（默认 ctrl+o）
                // main 新语义 — ToggleTranscript 进入时清建议态（防激活期建议劫持 Up/Tab/Enter/Esc）
                host.ToggleTranscript();
                return true;
            case KeybindingAction.AppRedraw: // app:redraw（默认 ctrl+l）
                host.ForceFullRepaint();
                return true;
            case KeybindingAction.HistorySearch: // history:search（默认 ctrl+r）
                host.BeginOrCycleSearch();
                return true;
            case KeybindingAction.ChatStash: // chat:stash（默认 ctrl+s）
                host.StashInput();
                return true;
            case KeybindingAction.ChatRedo: // chat:redo（默认 ctrl+shift+z — TASK407 开关族门控）
                if (!host._hostState.ComposerUndoRedo)
                {
                    return false;
                }

                host._inputState.Input.Redo();
                return true;
            case KeybindingAction.ChatFocusMode: // chat:focusMode（默认 ctrl+x o — TASK407 开关族门控）
                if (!host._hostState.TuiFocusMode)
                {
                    return false;
                }

                host.ToggleFocusMode();
                return true;
            case KeybindingAction.ChatTranscriptSelect: // chat:transcriptSelect（默认 ctrl+x [ — TASK407）
                if (!host._hostState.TuiTranscriptSelect)
                {
                    return false;
                }

                host.ToggleTranscriptSelectMode();
                return true;
            case KeybindingAction.ChatWorkspaceToggle: // chat:workspaceToggle（默认 ctrl+x w — TASK407）
                if (!host._hostState.TuiWorkspace)
                {
                    return false;
                }

                host.ToggleWorkspace();
                return true;
            case KeybindingAction.ChatWorkspaceNextTab: // chat:workspaceNextTab（默认 ctrl+x n — TASK407）
                if (!host._hostState.TuiWorkspace)
                {
                    return false;
                }

                host.SwitchWorkspaceTab(next: true);
                return true;
            case KeybindingAction.ChatWorkspacePrevTab: // chat:workspacePrevTab（默认 ctrl+x p — TASK407）
                if (!host._hostState.TuiWorkspace)
                {
                    return false;
                }

                host.SwitchWorkspaceTab(next: false);
                return true;
            case KeybindingAction.ChatWorkspaceScrollDown: // chat:workspaceScrollDown（默认 ctrl+x j — TASK407）
                if (!host._hostState.TuiWorkspace)
                {
                    return false;
                }

                host.ScrollWorkspace(1);
                return true;
            case KeybindingAction.ChatWorkspaceScrollUp: // chat:workspaceScrollUp（默认 ctrl+x k — TASK407）
                if (!host._hostState.TuiWorkspace)
                {
                    return false;
                }

                host.ScrollWorkspace(-1);
                return true;
            case KeybindingAction.ChatImagePaste: // chat:imagePaste（win 默认 alt+v / 其余 ctrl+v —
                // 基准 defaultBindings.ts:15 IMAGE_PASTE_KEY 平台分支；Meta 路径 HandleMetaKey
                // 表查询与 Ctrl 路径本方法共用此分派 — 两侧入口对齐基准 useKeybindings 单消费面）
                host.PasteImageFromClipboard();
                return true;
            case KeybindingAction.TaskBackground: // task:background（Task 上下文默认 ctrl+b）
                host.ToggleQueryBackground();
                return true;
            case KeybindingAction.ChatModelPicker: // chat:modelPicker（默认 meta+p — 等价键入 /model，选择器由引擎装饰器拦截打开）
                host.SubmitShortcut("/model");
                return true;
            case KeybindingAction.ChatFastMode: // chat:fastMode（默认 meta+o — 等价键入 /fast 切换快速模式）
                host.SubmitShortcut("/fast");
                return true;
            case KeybindingAction.AppToggleBrief: // app:toggleBrief（基准 KAIROS 条件键，默认表不绑 — 用户键位表可绑）
                // 等价键入 /brief 切换简要消息模式（走 SubmitCore 全链 — 登录门/命令目录同源）
                host.SubmitShortcut("/brief");
                return true;
            case KeybindingAction.AppExit: // app:exit（默认 ctrl+d — 双击确认窗口逻辑在 HandleExitCtrlD 保留）
                if (host._inputState.Input.Text.Length == 0)
                {
                    host.HandleExitCtrlD();
                    return true;
                }

                return false; // 有文本 — ctrl+d 是删除字符（编辑语义，落字面 switch "d"）
            case KeybindingAction.AppInterrupt: // app:interrupt（默认 ctrl+c）— 保留键固定复制，见方法注释
                return false;
            default:
                return false;
        }
    }

    /// <summary>Meta/Alt 组合分派（对齐基准 handleMeta 表 + TASK066 板块 E 收尾表驱动升级 —
    /// HandleCtrlKey B4 同形态）：非模态全局键匹配走 <see cref="host._keybindings"/> 查询
    ///（MatchAction，Chat 桶键级回退 Global）命中后经 <see cref="DispatchCtrlAction"/> 分派
    ///（chat:imagePaste win 默认 alt+v — 用户表覆盖/解绑即生效）；未接管键落字面编辑
    /// switch（b/f/d/y — 编辑域键位表不管辖；chat:modelPicker / chat:fastMode 表命中后分派为
    /// 键入对应斜杠命令；其余未接管键落 default no-op）。</summary>
    public void HandleMetaKey(KeyPress key)
    {
        // TASK066 板块 E 收尾 — Meta 组合键表驱动分派（对齐 HandleCtrlKey B4 形态）
        if (host._keybindings.MatchAction(KeybindingContext.Chat, key) is { } action && DispatchCtrlAction(action))
        {
            return;
        }

        switch (key.Input)
        {
            case "b":
                MoveWord(-1);
                break;
            case "f":
                MoveWord(1);
                break;
            case "d":
                host._inputState.Input.KillWordAfter();
                break;
            case "y":
                host._inputState.Input.YankPop();
                break;
            default:
                break;
        }
    }

    /// <summary>词移动统一入口。</summary>
    public void MoveWord(int direction)
    {
        if (direction < 0)
        {
            host._inputState.Input.WordLeft();
        }
        else
        {
            host._inputState.Input.WordRight();
        }
    }
}
