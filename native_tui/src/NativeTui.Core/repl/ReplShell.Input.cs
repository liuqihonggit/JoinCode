namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 输入事件与编辑（partial；行为已迁入 InputController）。</summary>
public sealed partial class ReplShell
{
    private readonly InputController _inputCtrl;
    private bool TryMoveInputVisual(int dy) => _inputCtrl.TryMoveInputVisual(dy);
    private bool DrainInput() => _inputCtrl.DrainInput();
    private bool IsBackslashContinue() => _inputCtrl.IsBackslashContinue();
    internal void HandleKey(ConsoleKeyInfo keyInfo) => _inputCtrl.HandleKey(keyInfo);
    internal void HandleRawKeyPress(KeyPress key) => _inputCtrl.HandleRawKeyPress(key);
    private void HandleKeyPress(KeyPress key) => _inputCtrl.HandleKeyPress(key);
    private void HandlePaste(string? pastedText) => _inputCtrl.HandlePaste(pastedText);
    private void PruneOrphanedAttachments() => _inputCtrl.PruneOrphanedAttachments();
    private void HandleCtrlKey(KeyPress key) => _inputCtrl.HandleCtrlKey(key);
    private bool DispatchCtrlAction(KeybindingAction action) => _inputCtrl.DispatchCtrlAction(action);
    private void HandleMetaKey(KeyPress key) => _inputCtrl.HandleMetaKey(key);
    private void MoveWord(int direction) => _inputCtrl.MoveWord(direction);

    private sealed class InputController(ReplShell host)
    {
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
        if (key.Kind != KeyKind.Mouse && host._inputState.Selection.HasSelection)
        {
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

        // A7 接线 — 焦点事件拦截（DEC 1004 CSI I/O）：吞掉不分派（不插入字符），
        // 更新失焦态 + 转发协调器（标题动画暂停/恢复）
        if (key.Kind is KeyKind.FocusIn or KeyKind.FocusOut)
        {
            host._hostState.FocusBlurred = key.Kind == KeyKind.FocusOut;
            host._hostState.TerminalStatus?.SetFocused(!host._hostState.FocusBlurred);
            return;
        }

        // TASK066 C5+C6 接线 — 鼠标事件拦截（对齐焦点拦截先例）：吞掉不进按键链
        //（不插字符/不清序列前缀 — 鼠标不是按键），路由模态互斥 + 滚轮滚动 + 选区交互
        if (key.Kind == KeyKind.Mouse && key.Mouse is { } mouseEvent)
        {
            host.HandleMouseEvent(mouseEvent);
            return;
        }

        // M2 序列前缀清除 — 非 ctrl 键（打字/箭头/Esc 等）插断序列前缀（B4 数据源化后清首键记录）：
        // 防陈旧前缀被后续第二键误触序列（HandleCtrlKey 入口只清 ctrl 键路径）
        if (!key.Ctrl && host._hostState.SequenceFirstKey is not null)
        {
            host._hostState.SequenceFirstKey = null;
        }

        // TASK109 P19 — inline 浏览态遇任意按键即退出（用户在浏览历史时开始操作输入 → 回到实时视图）；
        // 键位语义不因浏览态改变（本拍照常分派，退出只影响帧高/滚动位置）
        host.ExitInlineBrowse();

        if (host._hostState.Permission.IsPending)
        {
            host.HandlePermissionKey(key);
            return;
        }

        if (host._dialogs.CommandDialog.IsPending)
        {
            host.HandleCommandDialogKey(key);
            return;
        }

        if (host._dialogs.AskQuestions.IsPending)
        {
            host.HandleAskQuestionKey(key);
            return;
        }

        if (host._dialogs.ModelPicker.IsPending)
        {
            host.HandleModelPickerKey(key);
            return;
        }

        // S12 四域接线 — 三对话框模态统一插位（ModelPicker 之后 Search 之前 — 任务契约链序：
        // Permission > ModelPicker > 三对话框 > Search > Cursor > Suggestion > Transcript > Help > 编辑；
        // 对话框互斥天然由链序保证 — 模态激活期间其余对话框触发键被本分支吞掉）
        if (host._dialogs.ExportDialog is not null)
        {
            host.HandleExportDialogKey(key);
            return;
        }

        if (host._dialogs.QuickOpenDialog is not null)
        {
            host.HandleQuickOpenKey(key);
            return;
        }

        if (host._dialogs.GlobalSearchDialog is not null)
        {
            host.HandleGlobalSearchKey(key);
            return;
        }

        if (host._dialogs.SessionPickerDialog is not null)
        {
            host.HandleSessionPickerKey(key);
            return;
        }

        // TASK066 板块 D D8 — 空闲返回对话框模态（对齐 host._dialogs.ExportDialog 插位模式 —
        // 三对话框之后 Search 之前：拦截提交挂载后吞全部按键，确认/取消后恢复编辑链）
        if (host._dialogs.IdleReturnDialog is not null)
        {
            host.HandleIdleReturnKey(key);
            return;
        }

        if (host._hostState.Search is not null)
        {
            host.HandleSearchKey(key);
            return;
        }

        if (host._inputState.CursorNav.IsCursorActive)
        {
            host.HandleCursorNavKey(key);
            return;
        }

        // M8-8 登记遗留收口 — 后台任务详情对话框模态（选中态 Enter 挂载，Esc/left 关闭 —
        // 对齐 permission/modelPicker 模态优先先例）：插入选中态之前（对话框激活期间全部按键
        // 路由到对话框分支吞掉；选中态保持激活，关闭后无缝回选中导航继续操作 — Enter 挂载
        // 不可重入：本分支拦截 Enter 不再触发 ShowSelectedBackgroundTask）
        if (host._dialogs.BackgroundTaskDetailOpen)
        {
            host.HandleBackgroundTaskDetailKey(key);
            return;
        }

        // M8-8 登记遗留 — 后台任务面板选中导航模态（对齐 host._inputState.CursorNav 轻量模态形态 — 纯状态机
        // 不新增对话框项）：置于光标导航之后（两模态互斥，光标导航优先 — 任务选中态激活时
        // Shift+Up 等键在本分支被吞，不会误入光标导航）、补全之前（选中态吞全部字符键 —
        // 模态语义，字符不进输入框不触发补全）
        if (host._collab.View.BackgroundTasks.IsSelectionActive)
        {
            host.HandleBackgroundTaskSelectionKey(key);
            return;
        }

        if (host.HandleSuggestionKey(key))
        {
            return;
        }

        if (host._transcript.IsActive)
        {
            host.HandleTranscriptKey(key);
            return;
        }

        if (host._hostState.HelpOpen)
        {
            host.HandleHelpKey(key);
            return;
        }

        if (host.IsHelpTrigger(key))
        {
            host.OpenHelpPanel();
            return;
        }

        // TASK066 板块 E 连线 E3 — vim 键路由（插位：帮助触发之后、x 停止任务/全局 esc 键之前 —
        // 基准 vim 层是输入组件最外包装 useVimInput.ts:175-295，模态/overlay 优先于输入组件，
        // 上述全部模态分支先行 return 保证挂起时 vim 不劫持；'?' 帮助触发在前保持可达（基准
        // NORMAL 态 '?' 经 useVimInput.ts:288-294 onChange('?') 间接路径仍触发帮助）；'x' 停止
        // 任务被 vim 吞（基准 NORMAL 态 x 进命令状态机 executeX 空文本 no-op — 空闲空输入
        // 停止入口 vim 开启时不可达，对齐基准）；INSERT 透传原编辑链（引擎仅记账）、NORMAL
        // 拦截驱动命令状态机、Esc 分流见 TryHandleVimKey；vim 关闭（null）零行为变化
        if (host._inputState.VimEngine is not null && host.TryHandleVimKey(key))
        {
            return;
        }

        // M8-8 后续 — 空闲态 x 停止后台任务（置于帮助面板之后：面板有 running 条目时 x 优先停止，
        // 无 running 时 x 落入下方字符插入 — 打字语义不受影响）
        if (host.IsStopTaskTrigger(key))
        {
            host.StopRunningBackgroundTask();
            return;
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
            return;
        }

        if (key is { Kind: KeyKind.UpArrow, Shift: true, Ctrl: false, Meta: false })
        {
            host.BeginCursorNavigation();
            return;
        }

        // TASK066 B4 — esc 键识别走表（chat:cancel 默认绑定 escape — 用户表改绑/解绑即生效）；
        // 语义分支保持不动：忙时排队弹回/双击打断（时间窗逻辑在 HandleEscape）、闲时清输入
        //（输入框空/有内容语义分流沿用 — 只换键识别不换语义）
        if (host._keybindings.MatchAction(KeybindingContext.Chat, key) == KeybindingAction.ChatCancel)
        {
            host.HandleEscape();
            return;
        }

        // S12 四域接线 — ctrl+shift+p 快速打开 / ctrl+shift+f 全局搜索触发键位
        //（键位语义参考 ctrl+o/ctrl+g 先例；置于 Ctrl 字符分派之前 — HandleCtrlKey 的
        // "p"/"f" case 是既有编辑/滚动语义，Shift 叠加位是触发判定的区分键；
        // 忙时/输入中文本均可打开 — 对话框挂滚动区不打断回合、输入草稿保留）
        if (ReplShell.IsQuickOpenTrigger(key))
        {
            host.BeginQuickOpen();
            return;
        }

        if (ReplShell.IsGlobalSearchTrigger(key))
        {
            host.BeginGlobalSearch();
            return;
        }

        if (key.Ctrl && key.Kind is KeyKind.LeftArrow or KeyKind.RightArrow)
        {
            MoveWord(key.Kind == KeyKind.LeftArrow ? -1 : 1);
            return;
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

            return;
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

            return;
        }

        if (key.Ctrl && key.Kind == KeyKind.Char)
        {
            HandleCtrlKey(key);
            return;
        }

        if (key.Meta && key.Kind == KeyKind.Char)
        {
            HandleMetaKey(key);
            return;
        }

        switch (key.Kind)
        {
            case KeyKind.Return when key.Shift || key.Meta:
                // S7 接线 — 基准 multiline：shift+enter 插入换行不提交（enter 才发送）；
                // meta+enter 同为换行（基准 useTextInput.ts:257-265 meta||shift → insert '\n'）
                host._inputState.Input.InsertNewline();
                return;
            case KeyKind.Return when IsBackslashContinue():
                // 7.11 — 基准 useTextInput.ts:249-256 bash 风格续行：光标前为 \ 时 Enter 删 \ 插换行
                host._inputState.Input.Backspace();
                host._inputState.Input.InsertNewline();
                return;
            case KeyKind.Return:
                host.Submit();
                break;
            case KeyKind.BackTab:
                host.CyclePermissionMode();
                break;
            case KeyKind.LeftArrow:
                host._inputState.Input.Left();
                break;
            case KeyKind.RightArrow:
                host._inputState.Input.Right();
                break;
            case KeyKind.UpArrow when TryMoveInputVisual(-1):
                // DSG044 L4 — 基准 useTextInput.ts:269-316 三级回退第一级：视觉行间细移
                //（软折行内/跨逻辑行统一 — 视觉行序列全局有序），成功即消化；
                // 首视觉行返回 false 落到下方历史导航（第三级回退）
                return;
            case KeyKind.DownArrow when TryMoveInputVisual(1):
                return;
            case KeyKind.UpArrow:
                host.NavigateHistory(-1);
                break;
            case KeyKind.DownArrow:
                host.NavigateHistory(1);
                break;
            case KeyKind.Home:
                // DSG044 L4 — 视觉行 Home（基准 Cursor.ts:426-442：视觉行首/连按上跳）
                host._inputState.Input.HomeVisual(host._sizeSource.Current.Cols);
                break;
            case KeyKind.End:
                host._inputState.Input.EndVisual(host._sizeSource.Current.Cols);
                break;
            case KeyKind.Paste:
                // E4 接线 — 粘贴分桶分派（对齐基准 usePasteHandler 分桶决策序）：
                // 图片路径行走附件登记 + [Image #N] 占位，非图片行/降级行拼接走 InputBuffer.Paste
                // 纯文本链（清洗 + 超阈值折叠登记 [Pasted text #N]，提交取 ExpandedText 全文）
                HandlePaste(key.Input);
                break;
            case KeyKind.Char:
                // TASK074 D1b — 空输入+!+Prompt mode → 切 Bash mode（对齐基准 PromptInput.tsx:869-887
                // 空输入+! → onModeChange('bash') + 剥前缀进入态；不插入 ! 字符）
                if (host._hostState.InputMode == InputMode.Prompt && host._inputState.Input.Text.Length == 0 && key.Input == "!")
                {
                    host.SetInputMode(InputMode.Bash);
                    return;
                }
                if (key.Input.Length == 1)
                {
                    // 孤立代理码元（半个 emoji）不入缓冲 — 渲染/序列化会退化成 U+FFFD
                    if (!char.IsSurrogate(key.Input[0]))
                    {
                        host._inputState.Input.Insert(key.Input[0]);
                    }
                }
                else if (key.Input.Length == 2 && char.IsHighSurrogate(key.Input[0]) && char.IsLowSurrogate(key.Input[1]))
                {
                    host._inputState.Input.InsertText(key.Input);
                }

                break;
            case KeyKind.PageUp:
                // 8.11 — PageUp=行首（基准 useTextInput.ts:348-359 非全屏映射）
                host._inputState.Input.Home();
                break;
            case KeyKind.PageDown:
                host._inputState.Input.End();
                break;
            default:
                // Tab/Unknown — 输入域 no-op（对齐基准）
                break;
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

            var (_, placeholder) = host._inputState.Attachments.Add(attachment);
            host._inputState.Input.Insert(pendingSpaceAfterPill ? " " + placeholder : placeholder);
            pendingSpaceAfterPill = true;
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
        // B4 — 序列前缀捕获复位（进入即复位：完整序列分支消费触发；
        // 序列首键分支重新置位延续等待，其余 ctrl 键到达即作废前缀态）
        var prefixKey = host._hostState.SequenceFirstKey;
        host._hostState.SequenceFirstKey = null;

        // B4 — 完整序列触发（chat:externalEditor 默认 ctrl+x ctrl+e — 用户表改绑序列即生效；
        // 序列命中但未接管（如 app:exit 有文本）时继续落下方单键/编辑路径）
        if (prefixKey is { } first && host._keybindings.MatchSequence(KeybindingContext.Chat, [first, key]) is { } sequenceAction
            && DispatchCtrlAction(sequenceAction))
        {
            return;
        }

        // ADR 0165 阶段 1 — Task 上下文（基准 schema.ts:48「前台任务/代理运行时」）：有前台查询运行
        // 或存在后台查询时 ctrl+b 命中 task:background（转后台 / 切回）；闲且无后台任务时该上下文不活跃，
        // ctrl+b 仍落下方编辑 switch（光标左移）——与基准 Task/Chat 上下文分层一致。
        if ((host._driver.IsBusy || host._backgroundQueries.Count > 0)
            && host._keybindings.MatchAction(KeybindingContext.Task, key) == KeybindingAction.TaskBackground)
        {
            host.ToggleQueryBackground();
            return;
        }

        // B4 — 单键全局键分派（chat:externalEditor=ctrl+g / app:toggleTranscript=ctrl+o /
        // app:redraw=ctrl+l / history:search=ctrl+r / chat:stash=ctrl+s / app:exit=ctrl+d 空输入 —
        // 序列键不参与单键匹配，MatchAction 跳过多键 chord 对齐基准 resolver Phase 1）
        if (host._keybindings.MatchAction(KeybindingContext.Chat, key) is { } action && DispatchCtrlAction(action))
        {
            return;
        }

        // B4 — 序列首键挂起（IsSequenceStart — ctrl+x 为 Chat 桶序列首键时置前缀等待后续；
        // 基准 killAgents ctrl+x ctrl+k 未做不预埋，表驱动后用户表可自行扩展序列）
        if (host._keybindings.IsSequenceStart(KeybindingContext.Chat, key))
        {
            host._hostState.SequenceFirstKey = key;
            return;
        }

        switch (key.Input)
        {
            case "a":
                host._inputState.Input.Home();
                break;
            case "b":
                host._inputState.Input.Left();
                break;
            case "c":
                // 对齐基准（用户决策"全部对齐基准"2026-10-23 — 原 TASK059 复制语义移除，
                // 复制走消息光标态 c 键既有通道）：忙时打断（defaultBindings.ts:40 app:interrupt）；
                // 闲时双击退出（800ms 窗口 — useTextInput.ts:108-120 双击退出形态，首击提示）
                if (host.IsBusy)
                {
                    host._engine.Interrupt();
                }
                else
                {
                    host.HandleExitCtrlC();
                }

                break;
            case "d":
                // B4 — 空输入双击退出路径已上移 DispatchCtrlAction(AppExit)；
                // 此处仅有文本时的删除字符（编辑语义 — 键位表不管辖；表解绑 app:exit 时空输入 no-op）
                if (host._inputState.Input.Text.Length > 0)
                {
                    host._inputState.Input.Delete();
                }

                break;
            case "e":
                // B4 — 前缀态消费已上移 MatchSequence 分支（序列第二键不再到达此处）；
                // 非前缀保持 End() 编辑语义（单独 ctrl+e 仍是行尾）
                host._inputState.Input.End();
                break;
            case "f":
                host._inputState.Input.Right();
                break;
            case "h":
                host._inputState.Input.Backspace();
                break;
            case "k":
                host._inputState.Input.KillToLineEnd();
                break;
            case "n":
                host.ScrollMain(3);
                break;
            case "p":
                host.ScrollMain(-3);
                break;
            case "u":
                host._inputState.Input.KillToLineStart();
                break;
            case "w":
                host._inputState.Input.KillWordBefore();
                break;
            case "y":
                host._inputState.Input.Yank();
                break;
            case "_":
                // S7 接线 — 基准 chat:undo 键位（ctrl+_/ctrl+shift+- 同码 \x1f，KeyPressParser 归一为 Ctrl+"_"）
                host._inputState.Input.Undo();
                break;
            default:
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
            case KeybindingAction.ChatImagePaste: // chat:imagePaste（win 默认 alt+v / 其余 ctrl+v —
                // 基准 defaultBindings.ts:15 IMAGE_PASTE_KEY 平台分支；Meta 路径 HandleMetaKey
                // 表查询与 Ctrl 路径本方法共用此分派 — 两侧入口对齐基准 useKeybindings 单消费面）
                host.PasteImageFromClipboard();
                return true;
            case KeybindingAction.TaskBackground: // task:background（Task 上下文默认 ctrl+b）
                host.ToggleQueryBackground();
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
    /// switch（b/f/d/y — 编辑域键位表不管辖；meta+p/o/t 表命中但 DispatchCtrlAction 无
    /// 对应 case 返回 false 落此处 default no-op 零行为变化）。</summary>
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
}
