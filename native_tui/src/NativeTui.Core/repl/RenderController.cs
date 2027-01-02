namespace NativeTui.Core.Repl;

/// <summary>渲染控制器 — 从 ReplShell 提取的独立顶层类（提取类）。</summary>
internal sealed class RenderController(ReplShell host) {
    /// <summary>inline 短会话底部锚定开关（Inline.BottomAnchor — TASK428：1 = 实时帧最小高 rows-1；0 = 回退帧高=内容高）。</summary>
    private readonly bool _bottomAnchor = TuiParams.GetInt("Inline.BottomAnchor") != 0;
    /// <summary>渲染一帧并差分上屏：inline 走相对光标 + append（历史滚入 scrollback）+ DEC 2026 原子上屏；视口走绝对定位 diff。
    /// internal = resize/渲染测试的单帧驱动面。transcript 模态：视口投影 + 帧拍 Tick（S6 接线）+ 帧尾光标走搜索栏位。</summary>
    internal void RenderAndFlush()
    {
        HandleScreenClearIfPending();
        if (host._renderState.InlineBrowse && host._driver.IsBusy) host.ExitInlineBrowse();
        PrepareRenderState();
        if (host._screenBuffers.Back is not { } back || host._screenBuffers.Front is not { } front) return;
        back.Clear();
        UpdateRenderAnimations();
        host._collab.View.Render(back, host._collab.Theme);
        if (host._renderState.InlineBrowsePendingWheel != 0)
        {
            host._collab.View.Messages.ScrollBy(host._renderState.InlineBrowsePendingWheel);
            host._renderState.InlineBrowsePendingWheel = 0;
        }
        host.ApplySelectionHighlight(back, host._inputState.Selection);
        if (host._renderState.Inline) RenderInlineFrame(back, front);
        else RenderFullscreenFrame(back, front);
        host._output.Flush();
        host._screenBuffers.Front = back;
        host._screenBuffers.Back = front;
        host._renderState.FrontValid = true;
    }

    private void HandleScreenClearIfPending()
    {
        if (!host._renderState.ScreenClearPending) return;
        host._renderState.ScreenClearPending = false;
        host._output.Write(Sgr.Reset + Csi.EraseScreen() + Csi.EraseSavedLines() + Csi.CursorPosition(1, 1));
        host._output.Flush();
        host._renderState.FrontValid = false;
        host._screenBuffers.PrevOverride = null;
        host._renderState.Cursor = new CursorPos(Col: 0, Row: 0);
    }

    private void PrepareRenderState()
    {
        SyncSuggestionState();
        SyncCursorHighlight();
        host.SyncTranscriptView();
        host.SyncStatusLine();
        host._collab.View.HelpOpen = host._hostState.HelpOpen;
        host._collab.View.FocusMode = host._hostState.FocusMode && host._hostState.TuiFocusHidePanels;
        host.SyncWorkspaceView();
        ReassertTerminalModesIfIdle();
        EnsureScreens();
    }

    private void UpdateRenderAnimations()
    {
        host._hostState.TerminalStatus?.SetStatus(ComputeSessionStatus());
        host._hostState.TerminalStatus?.Tick(ReplShell.TickMs);
        AdvanceAnimClock();
        host._transcript.Tick(ReplShell.TickMs);
        host._collab.View.Footer.Notifications?.Tick(host._renderState.AnimTimeMs);
        host._collab.View.Input = host._inputState.Input.Text;
        host._collab.View.CursorCol = host._inputState.Input.CursorCol;
        host._collab.View.Footer = host._collab.View.Footer with {
            ModalDialogActive = host._hostState.Permission.IsPending
                || host._dialogs.CommandDialog.IsPending
                || host._dialogs.AskQuestions.IsPending
                || host._dialogs.ModelPicker.IsPending,
            BackgroundRunningCount = host._collab.View.BackgroundTasks.RunningCount,
            InputMode = host._hostState.InputMode,
        };
        host._collab.View.ViewportRender = !host._renderState.Inline || host._renderState.InlineBrowse || host._collab.View.WorkspaceSplitVisible(host._sizeSource.Current.Cols);
        // 塌缩判定锚定终端真实行数（而非 inline 浏览态 rows−1 的帧高），避免阈值边界进出浏览态时 footer/输入框基线跳一行
        host._collab.View.ViewportRows = host._sizeSource.Current.Rows;
    }

    private void RenderInlineFrame(Screen back, Screen front)
    {
        var viewportRows = host._sizeSource.Current.Rows;
        var cursorCols = host._collab.View.MainWidth(back.Cols);
        var frameEnd = host._collab.View.Transcript is { } transcript
            ? TranscriptRenderer.CursorPos(transcript, back.Rows)
            : host._collab.View.InputCursorPos(back.Rows, cursorCols, host._inputState.Input.CursorCol);
        var prev = host._renderState.FrontValid ? front : host._screenBuffers.PrevOverride;
        if (host._renderState.ForceFullReset)
        {
            host._renderState.ForceFullReset = false;
            host._screenBuffers.BlankPrev ??= new Screen(0, 0, sharedStyles: host._collab.Pool);
            prev = host._screenBuffers.BlankPrev;
        }
        string output;
        CursorPos cursorAfter;
        if (host._renderState.SoftReanchor)
        {
            // TASK428 — 软重锚定：ED2 + 归位整帧重绘，不发 ED3（退出浏览 / 高度变化路径）。
            host._renderState.SoftReanchor = false;
            output = host._collab.InlineComposer.Reanchor(back, host._renderState.Cursor, frameEnd, out cursorAfter);
        }
        else
        {
            output = host._collab.InlineComposer.Compose(prev, back, viewportRows, host._renderState.Cursor, frameEnd, out cursorAfter);
        }
        host._renderState.Cursor = cursorAfter;
        host._screenBuffers.PrevOverride = null;
        if (output.Length > 0)
        {
            host._output.Write(host._renderState.SyncOutputSupported
                ? Csi.SynchronizedOutputBegin() + output + Csi.SynchronizedOutputEnd()
                : output);
        }
    }

    private void RenderFullscreenFrame(Screen back, Screen front)
    {
        var output = host._collab.Composer.Compose(host._renderState.FrontValid ? front : null, back);
        if (output.Length > 0) host._output.Write(output);
        var cursorRow = back.Rows - 1;
        // TASK419 — 视口主列限宽居中：光标物理列 = 主列左偏移 + 输入区内偏移；先夹主列右缘（偏移 + 主列宽），
        // 再兜底夹终端列数。未触发（偏移 0、主列宽 = 终端列数）时与旧公式逐值一致。
        // 仅视口帧走此路径；inline 帧走 RenderInlineFrame（scrollback 相对定位，不加物理偏移）。
        var mainXOffset = host._collab.View.MainXOffset(back.Cols);
        var mainWidth = host._collab.View.MainWidth(back.Cols);
        var cursorCol = Math.Min(back.Cols, Math.Min(mainXOffset + mainWidth, mainXOffset + PromptInputBox.ContentPaddingX + PromptInputBox.PromptWidth + host._inputState.Input.CursorCol + 1));
        if (output.Length > 0 || host._renderState.LastViewportCursor != (cursorRow, cursorCol))
        {
            host._output.Write(Csi.CursorPosition(cursorRow, cursorCol));
            host._renderState.LastViewportCursor = (cursorRow, cursorCol);
        }
    }

    /// <summary>动画时钟推进 + 广播：每拍 +50ms，喂给滚动区全部 IAnimatable（基准 useBlink 共享时钟 — 全实例同步闪烁）；
    /// spinner 专属墙钟一并注入（elapsed 暂停感知，语义区别于动画相位时钟）。
    /// A7 接线 — 失焦冻结相位时钟（host._hostState.FocusBlurred 时不推进 — 失焦用户不可见动画全停省 CPU，
    /// 恢复继续；spinner 墙钟照常注入 — 停滞检测用真实时间，失焦期流逝真实存在）。</summary>
    internal void AdvanceAnimClock()
    {
        if (!host._hostState.FocusBlurred)
        {
            host._renderState.AnimTimeMs += ReplShell.TickMs;
        }

        foreach (var item in host._collab.View.Messages.Items)
        {
            if (item is IAnimatable animatable)
            {
                animatable.AnimTimeMs = host._renderState.AnimTimeMs;
            }
        }

        host._collab.Spinner.WallNowMs = Environment.TickCount64;
    }

    /// <summary>动画相位时钟（A7 测试断言面 — 失焦冻结/恢复推进验证）。</summary>
    internal long AnimTimeMsInternal => host._renderState.AnimTimeMs;

    /// <summary>会话三态归并（A5 — 对齐基准 REPL.tsx:1187 sessionStatus 优先级）：
    /// 权限/命令对话框挂起 = waiting（回合挂起等用户）；回合进行 = busy；其余 idle。</summary>
    private TerminalSessionStatus ComputeSessionStatus() =>
        host._hostState.Permission.IsPending || host._dialogs.CommandDialog.IsPending || host._dialogs.AskQuestions.IsPending
            ? TerminalSessionStatus.Waiting
            : host._driver.IsBusy ? TerminalSessionStatus.Busy : TerminalSessionStatus.Idle;

    /// <summary>后缓冲（resize 测试断言面 — 屏尺寸/重建复用判定）。</summary>
    internal Screen? BackBuffer => host._screenBuffers.Back;

    /// <summary>前缓冲（渲染完成帧 — 测试断言面：RenderAndFlush 写入 host._screenBuffers.Back 后交换至此）。</summary>
    internal Screen? FrontBuffer => host._screenBuffers.Front;

    /// <summary>resize 跨尺寸 diff 旧帧（测试断言面 — 重建时保留旧屏供 InlineComposer append/fullReset）。</summary>
    internal Screen? PrevOverride => host._screenBuffers.PrevOverride;

    /// <summary>同步补全建议到视图（渲染前状态投影 — EnsureScreens 屏高计算依赖建议区高度，必须先行）：
    /// 斜杠建议优先；未激活时 @ 文件建议占用建议区（S10 接线 — 投影 CommandSuggestion 形态，
    /// 裸名渲染借参数模式通道，列宽 = 最长路径 + 4）。</summary>
    private void SyncSuggestionState()
    {
        if (host._inputState.Suggester is { IsActive: true })
        {
            host._collab.View.Suggestions = host._inputState.Suggester.Items;
            host._collab.View.SuggestionIndex = host._inputState.Suggester.SelectedIndex;
            host._collab.View.SuggestionNameColumnWidth = host._inputState.Suggester.NameColumnWidth;
            host._collab.View.SuggestionArgumentMode = host._inputState.Suggester.IsArgumentMode;
        }
        else if (host._atState.Items is { Count: > 0 })
        {
            host._collab.View.Suggestions = host._atState.Items;
            host._collab.View.SuggestionIndex = host._atState.Index;
            host._collab.View.SuggestionNameColumnWidth = host._atState.Items.Max(static item => item.Name.Length) + 4;
            host._collab.View.SuggestionArgumentMode = true;
        }
        else if (host._shellState.Items is { Count: > 0 })
        {
            host._collab.View.Suggestions = host._shellState.Items;
            host._collab.View.SuggestionIndex = host._shellState.Index;
            host._collab.View.SuggestionNameColumnWidth = host._shellState.Items.Max(static item => item.Name.Length) + 4;
            host._collab.View.SuggestionArgumentMode = true;
        }
        else
        {
            host._collab.View.Suggestions = null;
            host._collab.View.SuggestionIndex = 0;
            host._collab.View.SuggestionNameColumnWidth = 0;
            host._collab.View.SuggestionArgumentMode = false;
        }

        host._collab.View.GhostSuffix = host._hostState.Search is { Current.Length: > 0 } ? host._hostState.Search.Current : host._inputState.Suggester?.GhostSuffix ?? string.Empty;
        // S7 队列元组化 — 渲染投影显示形态（每次重投影新列表：队列实例类型与视图契约解耦）
        host._collab.View.QueuedInputs = host._hostState.QueuedInputs.Select(static entry => entry.Display).ToList();
    }

    /// <summary>同步消息光标选中态到视图（渲染前状态投影）：
    /// 高亮项（ScrollBox 渲染后整块背景覆写）+ 消息操作条（MessageActionsState.Of(选中项) —
    /// null = 光标态未激活不渲染；键位提示条随选中项动态派生 c 复制/p 主参数段）。</summary>
    private void SyncCursorHighlight()
    {
        var selected = host._inputState.CursorNav.IsCursorActive
            && host._inputState.CursorNav.SelectedIndex is >= 0 and var index
            && index < host._collab.View.Messages.Count
                ? host._collab.View.Messages.Items[index]
                : null;
        host._collab.View.Messages.HighlightItem = selected;
        host._collab.View.MessageActions = selected is not null ? MessageActionsState.Of(selected) : null;
    }

    /// <summary>
    /// 尺寸计算（含首帧）成对重建双缓冲 — 尺寸取自注入源（resize 事件化，不读 Console 静态环境）；
    /// inline 屏高 = max(视口高 − 1, 内容总高)（短会话按视口底部锚定，内容超视口时消息全量展示、
    /// 自然滚入终端 scrollback），重建时保留旧帧跨尺寸 diff（增长 append / 宽度变 fullReset）；
    /// 视口模式屏高 = 尺寸源行数；transcript 模态屏高 = 终端行数（整屏模态 — 进出 transcript 行数变化触发重建跨尺寸 diff）。
    /// </summary>
    /// <summary>stdin 长静默 gap 自愈（基准 App.tsx:359-368 — tmux detach→attach / ssh 重连 / 休眠唤醒
    /// 场景终端侧 DEC 模式被外部重置）：静默超 5s 重发 bracketed paste Enable（幂等 —
    /// 模式已生效时无害 no-op；持续静默每周期重断言直到输入恢复）。</summary>
    private void ReassertTerminalModesIfIdle()
    {
        if (!host._collab.ModeReasserter.ShouldReassert(Environment.TickCount64))
        {
            return;
        }

        host._output.Write(DecPrivateMode.Enable(DecPrivateModeKind.BracketedPaste));
        host._output.Flush();
    }

    internal void EnsureScreens()
    {
        var (cols, rows) = host._sizeSource.Current;
        if (host._renderState.Inline && host._renderState.LastViewportRows != 0 && rows != host._renderState.LastViewportRows)
        {
            // inline 终端高度变化 — 物理屏已被终端 reflow 重排（相对光标模型失同步），屏对象可复用
            // （屏高=内容高与 rows 无关）但必须重新锚定重绘。TASK428：走软重锚定（ED2+归位整帧重绘，
            // 不发 ED3）而非 ForceFullReset —— 高度变化不丢终端既有 scrollback；宽度变化的 reflow 失同步
            // 仍由 InlineComposer 列数分支走 FullReset（终端 reflow 兼容性保留，见报告说明）。
            host._renderState.SoftReanchor = true;
        }

        host._renderState.LastViewportRows = rows;
        var backRows = host._renderState.Inline
            ? (host._transcript.IsActive
                // TASK175 — 转录模态帧高也是视口高 − 1：与下方浏览态同一物理约束（每行收尾的 CRLF
                // 还占一行，屏高取 rows 就整帧上滚一格）。此前取 rows，真机表现为详情页首行
                // 「按 ESC 退出」被永久顶出视口（进备用屏也一样 — 备用屏无 scrollback，顶掉即丢）。
                ? Math.Max(8, rows - 1)
                : host._renderState.InlineBrowse
                    // TASK109 P19 — 浏览态帧高 = 视口高 − 1：整帧重画每行收尾的 CRLF 还占一行物理行，
                    // 这样正好填满视口、不触发视口底滚屏（否则每次浏览输出都会把首行顶进 scrollback）
                    ? Math.Max(8, rows - 1)
                    : host._collab.View.WorkspaceSplitVisible(cols)
                        // TASK407 — 工作区分栏同浏览态：整帧按视口高 − 1，右侧面板才能获得完整可见高度
                        ? Math.Max(8, rows - 1)
                        // TASK428 — 实时 inline 也按视口底部锚定：短会话内容不足一屏时帧高取视口高 − 1，
                        // 输入框贴底（旧行为帧高=内容高，短会话悬顶、输入框停在屏幕中段、下方留白）；
                        // 内容超视口时仍取内容全高，历史自然滚入终端 scrollback 的可滚动语义不变。
                        : _bottomAnchor
                            ? Math.Max(8, Math.Max(rows - 1, host._collab.View.MeasureContentHeight(cols)))
                            : Math.Max(8, host._collab.View.MeasureContentHeight(cols)))
            : rows;
        if (host._screenBuffers.Back is not null && cols == host._screenBuffers.Back.Cols && backRows == host._screenBuffers.Back.Rows)
        {
            return;
        }

        host._screenBuffers.PrevOverride = host._renderState.Inline && host._renderState.FrontValid ? host._screenBuffers.Front : null;
        host._screenBuffers.Front = new Screen(cols, backRows, sharedStyles: host._collab.Pool);
        host._screenBuffers.Back = new Screen(cols, backRows, sharedStyles: host._collab.Pool);
        host._renderState.FrontValid = false;
    }

    /// <summary>退出输出 — inline：清尾部动态区（间隔+输入区+footer），历史留终端 scrollback 可复制；视口：清屏复位；
    /// transcript 残留防御（引擎死亡路径已先退出，此处兜底）：清屏复位（transcript 态无 scrollback 语义可保留）。
    /// S9 接线 — 尾部对称恢复硬件光标（DEC 25 show，幂等可重入；崩溃路径由宿主全局异常兜底补发）；
    /// S7 接线 — 尾部对称 Disable bracketed paste（DEC 2004 — Run 启用的对称恢复）。</summary>
    public void WriteExit()
    {
        if (!host._renderState.Inline || host._collab.View.Transcript is not null)
        {
            WriteExitSequences(Sgr.Reset + Csi.EraseScreen() + Csi.CursorPosition(1, 1) + CursorLifecycle.Show);
            return;
        }

        // 光标在输入位（上帧 frameEnd = 光标所在视觉行）→ 上移（光标视觉行距顶线 + 顶线距间隔行）到间隔行 →
        // 清尾部动态区行 → 内容底行换行（DSG044 L3 软折行：上移量随光标视觉行增长，单行 = 既有 2 行语义）
        var cols = host._sizeSource.Current.Cols;
        var tail = host._collab.View.TailHeightOf(cols);
        var visualLines = InputLineLayout.Wrap(host._inputState.Input.Text, Math.Max(1, cols - PromptInputBox.PromptWidth));
        var (cursorVisual, _) = PromptInputBox.LocateVisualCursor(host._inputState.Input.Text, visualLines, host._inputState.Input.CursorCol);
        var up = cursorVisual + 2;
        WriteExitSequences(Sgr.Reset + Csi.CursorUp(up) + "\r" + string.Concat(Enumerable.Repeat(Csi.EraseLine() + "\r\n", tail - 1)) + Csi.EraseLine() + "\r\n" + CursorLifecycle.Show);

        // S10 接线 — 命令使用记忆持久化（fire-and-forget + try-catch 静默：退出路径不因持久化失败阻塞/报错）
        _ = host.SaveCommandUsageAsync();
    }

    /// <summary>退出序列发射公共收尾（S7 接线 — 统一追加 bracketed paste Disable + Flush +
    /// stdin 排空：基准 ink.tsx:1664-1718 drainStdin — 退出前清空在途键事件防泄漏到
    /// 恢复 cooked 后的 shell 命令行；
    /// A6 接线 — 焦点上报对称 Disable（仅启用过）+ 终端状态三路清理（标题空/CLEAR_TAB_STATUS/进度 clear））。</summary>
    private void WriteExitSequences(string sequences)
    {
        // TASK066 C3 — 备用屏兜底对称退出（transcript 残留防御 — 引擎死亡路径已退，此处幂等重入
        // no-op）：先回主屏再发退出序列，清屏复位作用于主屏（后发则清在备用屏上、主屏残留旧内容）
        host._hostState.AlternateScreen?.Exit();
        var focusDisable = host._hostState.TerminalStatus is not null
            ? DecPrivateMode.Disable(DecPrivateModeKind.FocusReporting)
            : string.Empty;
        // TASK077 — 主屏鼠标武装对称解除（Run 启用 ?1000h/?1002h/?1006h，退出必须 Disable
        // 否则终端残留鼠标应用模式影响 shell 正常使用）
        // 开关 JCC_NO_MOUSE_TRACKING — 未启用则无需 Disable（避免发送冗余序列）
        var mouseDisable = TuiDisplayFlags.MouseTrackingEnabled
            ? DecPrivateMode.Disable(DecPrivateModeKind.MouseSgrEncoding)
              + DecPrivateMode.Disable(DecPrivateModeKind.MouseAnyEventTracking)
              + DecPrivateMode.Disable(DecPrivateModeKind.MouseEventTracking)
              + DecPrivateMode.Disable(DecPrivateModeKind.MouseClickTracking)
            : string.Empty;
        var kittyDisable = host._renderState.KittyKeyboard ? KittyKeyboardProtocol.Disable : string.Empty;
        // Vim 光标形状开关开启时尾对称复位默认光标（DECSCUSR 0 q；关闭 = 空串，旧序列逐字不变）
        host._output.Write(sequences + DecPrivateMode.Disable(DecPrivateModeKind.BracketedPaste) + mouseDisable + focusDisable + kittyDisable + VimController.CursorShapeResetSequence);
        host._hostState.TerminalStatus?.Shutdown();
        host._output.Flush();
        ReplShell.DrainPendingConsoleInput();
    }
}
