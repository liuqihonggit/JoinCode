namespace NativeTui.Core.Repl;

/// <summary>鼠标控制器 — 从 ReplShell 提取的独立顶层类（提取类）。</summary>
internal sealed class MouseController(ReplShell host) {
    /// <summary>鼠标事件路由（TASK066 C5+C6 连线 — HandleKeyPress 顶部拦截后的唯一分派面）：
    /// <list type="bullet">
    /// <item><b>模态互斥</b>：权限/命令对话框/模型选择器/三对话框（导出/快速打开/全局搜索）/会话选择器/
    /// 搜索/后台任务选中态/详情/帮助面板挂起期间鼠标点击与拖拽直接吞掉（模态期间不可点击交互；
    /// 对齐 HandleKeyPress 模态链序的镜像判定）。例外：对话框打开期间的滚轮合成 ↑/↓ 经既有模态
    /// 按键链路由（列表焦点/匹配上下移动 — 不再整段被吞），帮助面板静态无滚动面保持主视图滚动。</item>
    /// <item><b>transcript 特例</b>：激活时滚轮走 transcript 内滚动（对齐基准滚轮经键位系统
    /// 路由 ScrollBox 行滚动），其余鼠标吞掉（全屏模态选区交互不在 C6 范围 — 基准 transcript
    /// 为 ink 屏级选区，w2 选区高亮渲染未接线，先吞后扩展）。</item>
    /// <item><b>滚轮（C5 + P3 ramp）</b>：WheelUp/WheelDown → 滚动区行滚动（ScrollIfViewport —
    /// 步长经 host._wheelSpeed 加速度 ramp：40ms 窗内连发乘数 +0.3 递增 cap max(6, base×2)、
    /// 首事件/超窗回 base（基准 computeWheelStep :255-265）；inline 模式终端原生回看 no-op
    /// 先例）+ 清选区（基准 scroll:lineUp/lineDown 先 clearSelection —
    /// ScrollKeybindingHandler.tsx:468/480，内容滚动后屏幕坐标选区错位）；WheelLeft/Right no-op
    ///（无横向滚动面）。</item>
    /// <item><b>选区交互（C6 前半）</b>：Press/Drag/Release → host._inputState.Selection.HandleMouse
    ///（SelectionScreen 投影自 host._screenBuffers.Front 前缓冲）+ Release 后选中即复制（CopySelectionIfSettled）。</item>
    /// <item><b>命中分派（C2 消费）</b>：无修饰左键 Press → host._collab.View.HitTests.HitTest 查询本帧标注 —
    /// 后台任务面板行命中 → 选中该行 + 单击直查（基准 CoordinatorAgentStatus.tsx:73-75 行 onClick
    /// 直接 enter/exitTeammateView 单击即查看；w2 等价 = TrySelectByHitId 定位 + 详情挂载）；
    /// 面板空白命中吞（UI 区域不锚选区）；未命中/非面板域 id 回落选区链（零破坏）。</item>
    /// </list>
    /// 光标态互斥：基准 handleMouseEvent（App.tsx:542-679）只有 selection/hyperlink/hover 处理，
    /// 无"鼠标 Press 退出光标导航"逻辑（w2 MessageCursor 为自创特性无基准对应物）— 不做退出，
    /// 鼠标照常路由选区交互。</summary>
    /// <summary>滚动条拖拽捕获态（Press 滑块进入；Release 结束 — 捕获期间 Drag/Release 归滚动条消费，
    /// 不启动文本选区；false = 未捕获，事件回落既有选区/命中链）。</summary>
    private bool _scrollbarCaptured;

    /// <summary>滑块抓取点距滑块顶边的行偏移（拖拽映射保持抓取点不跳变）。</summary>
    private int _scrollbarGrabOffsetRows;

    public void HandleMouseEvent(MouseEvent evt)
    {
        var isWheel = evt.Kind is MouseKind.WheelUp or MouseKind.WheelDown;
        // TASK426 — Ctrl+滚轮界面密度缩放（Windows Terminal 鼠标上报时会转发 b=80/81，不自行缩放字体）：
        // 优先于模态滚轮路由，任何界面下都能调整留白档位；Interaction.CtrlWheelZoom=0 时回退旧行为（普通滚轮滚动）。
        if (isWheel && evt.Ctrl && !evt.Shift && TuiZoom.CtrlWheelEnabled)
        {
            var delta = evt.Kind == MouseKind.WheelUp ? 1 : -1;
            TuiZoom.Step(delta);
            host._hostState.Notifications.Enqueue(
                TuiZoom.StepNotice(),
                timeout: TimeSpan.FromMilliseconds(TuiParams.GetLong("UiStateController.NoPromptNoticeMs")));
            return;
        }

        // 模态对话框滚轮不再整段吞掉：合成 ↑/↓ 经既有模态按键链路由（列表焦点/历史匹配上下移动，
        // 与直接按方向键语义一致 — 权限/问答/命令确认/选择器/导出/快速打开/全局搜索/会话选择器/
        // 历史搜索/后台任务选中态通用）；帮助面板除外（静态键位清单无滚动面 — 滚轮照旧滚主视图）。
        if (isWheel && IsDialogModalOpen())
        {
            host.HandleRawKeyPress(KeyPress.Named(evt.Kind == MouseKind.WheelUp ? KeyKind.UpArrow : KeyKind.DownArrow));
            return;
        }

        if (IsMouseBlocked(isWheel)) return;
        if (host._transcript.IsActive) { HandleTranscriptMouse(evt); return; }
        if (TryHandleScrollbar(evt)) return;
        if (TryHandleHover(evt)) return;
        if (evt.Kind == MouseKind.Press && evt.Button == MouseButton.Left && !evt.Shift && !evt.Meta && !evt.Ctrl && TryDispatchHitTestClick(evt)) return;
        switch (evt.Kind) {
            case MouseKind.WheelUp:
                host._inputState.Selection.Clear();
                host.ScrollMain(-host._wheelSpeed.OnWheelEvent(down: false));
                return;
            case MouseKind.WheelDown:
                host._inputState.Selection.Clear();
                host.ScrollMain(host._wheelSpeed.OnWheelEvent(down: true));
                return;
            case MouseKind.WheelLeft or MouseKind.WheelRight:
                return;
            default:
                HandleSelectionMouse(evt);
                return;
        }
    }

    /// <summary>模态对话框集合（滚轮合成 ↑/↓ 的路由范围 — 与 <see cref="IsMouseBlocked"/> 的对话框项
    /// 同源；帮助面板不在内：其滚轮沿既有「帮助打开时滚轮可滚主视图」行为）。</summary>
    private bool IsDialogModalOpen()
    {
        return host._hostState.Permission.IsPending
            || host._dialogs.CommandDialog.IsPending
            || host._dialogs.AskQuestions.IsPending
            || host._dialogs.ModelPicker.IsPending
            || host._dialogs.ExportDialog is not null
            || host._dialogs.QuickOpenDialog is not null
            || host._dialogs.GlobalSearchDialog is not null
            || host._dialogs.SessionPickerDialog is not null
            || host._hostState.Search is not null
            || host._collab.View.BackgroundTasks.IsSelectionActive
            || host._dialogs.BackgroundTaskDetailOpen;
    }

    private bool IsMouseBlocked(bool isWheel)
    {
        return IsDialogModalOpen()
            || host._hostState.HelpOpen && !isWheel;
    }

    private void HandleTranscriptMouse(MouseEvent evt)
    {
        if (evt.Kind is MouseKind.WheelUp or MouseKind.WheelDown)
        {
            host._inputState.Selection.Clear();
            var down = evt.Kind == MouseKind.WheelDown;
            var step = host._wheelSpeed.OnWheelEvent(down);
            host._transcript.ScrollBy(down ? step : -step);
        }
        else if (evt.Kind is MouseKind.Press or MouseKind.Drag or MouseKind.Release)
        {
            if (evt.Kind == MouseKind.Press
                && evt.Button == MouseButton.Left
                && !evt.Shift && !evt.Meta && !evt.Ctrl
                && TuiDisplayFlags.ClickExpandEnabled
                && TryDispatchLinkClick(evt.Row, evt.Col))
            {
                return;
            }

            host._inputState.Selection.HandleMouse(evt, BuildSelectionScreen());
            if (evt.Kind == MouseKind.Release) CopySelectionIfSettled();
        }
    }

    /// <summary>滚动条鼠标交互（轨道翻页 / 滑块拖拽 / hover 高亮）— 命中优先于选区链：
    /// Press 滑块进入捕获态，捕获期间 Drag 映射到 <see cref="ScrollBox.ScrollTop"/>、Release 释放；
    /// Press 轨道按视口行数翻页；所有消费事件不锚选区。滚动条未绘制时清空捕获态与 hover 并回落。</summary>
    /// <returns>true = 事件已被滚动条消费；false = 回落既有 hover/选区/命中分派链。</returns>
    private bool TryHandleScrollbar(MouseEvent evt)
    {
        var view = host._collab.View;
        if (!view.ScrollbarPresent)
        {
            _scrollbarCaptured = false;
            view.ScrollbarHovered = false;
            return false;
        }

        var screenRow = ProbeRow(evt.Row);
        var hitId = view.HitTests.HitTest(screenRow, evt.Col);
        var overThumb = hitId == ReplView.ScrollbarThumbHitId;
        var overTrack = hitId == ReplView.ScrollbarTrackHitId;

        // 捕获态：Drag 跟随映射、Release 释放；其余事件（含其它 Press）吞掉，不启动选区。
        if (_scrollbarCaptured)
        {
            switch (evt.Kind)
            {
                case MouseKind.Drag:
                    DragScrollbarTo(screenRow);
                    return true;
                case MouseKind.Release:
                    _scrollbarCaptured = false;
                    return true;
                default:
                    return evt.Kind == MouseKind.Press;
            }
        }

        if (evt.Kind != MouseKind.Press || evt.Button != MouseButton.Left || evt.Shift || evt.Meta || evt.Ctrl)
        {
            return false;
        }

        if (overThumb)
        {
            _scrollbarCaptured = true;
            _scrollbarGrabOffsetRows = screenRow - view.ScrollbarThumbRect.Y;
            return true;
        }

        if (overTrack)
        {
            PageJumpScrollbar(screenRow);
            return true;
        }

        return false;
    }

    /// <summary>轨道翻页：命中轨道上半区上翻一页、下半区下翻一页（步长 = 消息区视口行数）。</summary>
    private void PageJumpScrollbar(int screenRow)
    {
        var view = host._collab.View;
        var step = Math.Max(1, view.ScrollbarViewportHeight);
        var above = screenRow < view.ScrollbarThumbRect.Y;
        host.ScrollMain(above ? -step : step);
    }

    /// <summary>滑块拖拽映射：抓取点保持在滑块内，轨道行偏移按比例换算到 ScrollTop（边界钳制，
    /// 比例与 <see cref="ReplView.RenderScrollIndicator"/> 的 thumbTop 投影同源）。</summary>
    private void DragScrollbarTo(int screenRow)
    {
        var view = host._collab.View;
        if (view.ScrollbarMaxThumbTop <= 0 || view.Messages.MaxScroll <= 0)
        {
            return;
        }

        var trackTop = view.ScrollbarTrackRect.Y;
        var thumbTop = Math.Clamp(screenRow - _scrollbarGrabOffsetRows - trackTop, 0, view.ScrollbarMaxThumbTop);
        var target = (int)Math.Round((double)thumbTop * view.Messages.MaxScroll / view.ScrollbarMaxThumbTop);
        var delta = target - view.Messages.ScrollTop;
        if (delta != 0)
        {
            host.ScrollMain(delta);
        }
    }

    /// <summary>视口行坐标换算（inline 模式 SGR 坐标 → Screen 内容坐标，与既有 hover/选区链同一探测口径）。</summary>
    private int ProbeRow(int row)
    {
        if (host._renderState.Inline && host._collab.ViewportProbe is { } probe)
        {
            var viewportOffset = probe.QueryViewportOffset(host._renderState.Cursor.Row);
            return TerminalViewportProbe.ScreenRowFromSgr(row, viewportOffset);
        }

        return row;
    }

    private bool TryHandleHover(MouseEvent evt)
    {
        if (!TuiDisplayFlags.HoverHighlightEnabled)
        {
            host._collab.View.JumpToBottomPillHovered = false;
            host._collab.View.ScrollbarHovered = false;
            return false;
        }

        if (evt.Kind != MouseKind.Move) return false;
        var items = host._collab.View.Messages.Items;
        var screenRow = evt.Row;
        if (host._renderState.Inline && host._collab.ViewportProbe is { } probe)
        {
            var viewportOffset = probe.QueryViewportOffset(host._renderState.Cursor.Row);
            screenRow = TerminalViewportProbe.ScreenRowFromSgr(evt.Row, viewportOffset);
        }
        var hitId = host._collab.View.HitTests.HitTest(screenRow, evt.Col);
        host._collab.View.JumpToBottomPillHovered = hitId == ReplView.JumpToBottomHitId;
        host._collab.View.ScrollbarHovered = hitId is ReplView.ScrollbarTrackHitId or ReplView.ScrollbarThumbHitId;
        for (var i = 0; i < items.Count; i++)
        {
            switch (items[i])
            {
                case PromptContextItem promptItem:
                    promptItem.IsHovered = TuiDisplayFlags.ClickExpandEnabled && PromptContextItem.IsPromptHit(hitId) && promptItem.HitTestId == hitId;
                    break;
                case ToolCallItem callItem:
                    callItem.IsHovered = TuiDisplayFlags.ClickExpandEnabled && hitId is not null && callItem.HitTestId == hitId;
                    break;
                case ToolResultItem resultItem:
                    resultItem.IsHovered = hitId is not null && resultItem.HitTestId == hitId;
                    break;
                case SwarmGroupItem swarmItem:
                    swarmItem.HoveredHitId = TuiDisplayFlags.ClickExpandEnabled && hitId is not null && hitId.StartsWith(SwarmGroupItem.HeaderHitPrefix, StringComparison.Ordinal)
                        ? hitId
                        : null;
                    break;
                case UserMessageItem userItem:
                    // TASK418 — 用户消息行级 hover（渲染侧按 IsHovered 切 UserMessageBackgroundHover 底色）。
                    userItem.IsHovered = IsRowInsideItemFrame(userItem, screenRow);
                    break;
            }
        }
        return true;
    }

    /// <summary>TASK418 — 行级命中：本帧渲染快照中该消息项的 frame 是否覆盖屏幕行 screenRow
    ///（视口外/未渲染项无帧 → false，退出即清 hover）。</summary>
    private bool IsRowInsideItemFrame(UserMessageItem item, int screenRow)
    {
        foreach (var (entry, frame) in host._collab.View.Messages.LastRenderedFrames)
        {
            if (ReferenceEquals(entry, item))
            {
                return frame.Height >= 1 && screenRow >= frame.Y && screenRow < frame.Y + frame.Height;
            }
        }

        return false;
    }

    private void HandleSelectionMouse(MouseEvent evt)
    {
        var selectionEvt = evt;
        if (host._renderState.Inline && host._collab.ViewportProbe is { } probe)
        {
            var viewportOffset = probe.QueryViewportOffset(host._renderState.Cursor.Row);
            selectionEvt = evt with { Row = TerminalViewportProbe.ScreenRowFromSgr(evt.Row, viewportOffset) };
        }
        host._inputState.Selection.HandleMouse(selectionEvt, BuildSelectionScreen());
        if (evt.Kind == MouseKind.Release) CopySelectionIfSettled();
    }

    /// <summary>命中表单击分派（TASK066 C2 消费 — HandleMouseEvent Press 分支）：
    /// HitTest 查询本帧标注（ReplView 渲染接线填充）→ 面板级命中吞（UI 区域不锚选区）/
    /// 行级命中选中 + 单击直查（ShowSelectedBackgroundTask 复用键位 Enter 查看路径 —
    /// 查看后保持选中态可继续键位导航）/ 其他域 id 或未命中返回 false 回落既有选区 Press 链。
    /// 分派原语对齐基准 dispatchClick（hit-test.ts:49-89 — 查找 + 分派）：w2 无 DOM 冒泡树 —
    /// 单层 id 精确匹配等价（当前唯一标注源为后台任务面板，消息项 HitTestId 全 DIM null；
    /// 未来其他域 id 不匹配即回落，前向兼容）。
    /// TASK077 — inline 模式 SGR 鼠标坐标是终端视口坐标，HitTest 注册的是 Screen 内容坐标。
    /// 用 TerminalViewportProbe 查询偏移量转换：screenRow = sgrRow - viewportOffset。</summary>
    /// <param name="evt">左键无修饰 Press 事件（Row/Col 为 0-based SGR 终端视口坐标）。</param>
    /// <returns>true = 命中已消费（吞事件）；false = 未命中回落选区链。</returns>
    private bool TryDispatchHitTestClick(MouseEvent evt)
    {
        var screenRow = evt.Row;
        if (host._renderState.Inline && host._collab.ViewportProbe is { } probe)
        {
            var viewportOffset = probe.QueryViewportOffset(host._renderState.Cursor.Row);
            screenRow = TerminalViewportProbe.ScreenRowFromSgr(evt.Row, viewportOffset);
        }

        // 超链接应用内点击优先于无 HitTestId 项的空命中 — 命中 Screen.Links(screenRow) 的 http/https 链接区间时交由宿主打开浏览器
        if (TuiDisplayFlags.ClickExpandEnabled && TryDispatchLinkClick(screenRow, evt.Col))
        {
            return true;
        }

        var hitId = host._collab.View.HitTests.HitTest(screenRow, evt.Col);
        if (hitId is null)
        {
            return false;
        }

        // TASK079 用户指令 — 工具结果行点击原地展开/收起（查看 AI 用 read/edit 看了什么）
        if (hitId.StartsWith("tool-result:", StringComparison.Ordinal))
        {
            if (host._collab.View.Messages.Items.FirstOrDefault(i => i.HitTestId == hitId) is ToolResultItem result)
            {
                result.ToggleExpand();
            }

            return true;
        }

        // 蜂群编队组头与节点点击 — 折叠/展开编队树，或展开/收起单节点详情抽屉
        if (TuiDisplayFlags.ClickExpandEnabled && hitId.StartsWith(SwarmGroupItem.HeaderHitPrefix, StringComparison.Ordinal))
        {
            var swarm = host._collab.View.Messages.Items.OfType<SwarmGroupItem>()
                .FirstOrDefault(i => string.Equals(i.HeaderHitId, hitId, StringComparison.Ordinal));
            if (swarm is not null) swarm.IsExpanded = !swarm.IsExpanded;
            return true;
        }

        if (TuiDisplayFlags.ClickExpandEnabled && hitId.StartsWith(SwarmGroupItem.NodeHitPrefix, StringComparison.Ordinal))
        {
            foreach (var swarm in host._collab.View.Messages.Items.OfType<SwarmGroupItem>())
            {
                var prefix = swarm.NodeHitId(string.Empty);
                if (hitId.StartsWith(prefix, StringComparison.Ordinal))
                {
                    swarm.ToggleNodeDetail(hitId[prefix.Length..]);
                    return true;
                }
            }

            return true;
        }

        // 注入提示词折叠项点击 — 打开该轮注入详情页（/prompt 打开最近一轮，同效）
        // 开关 JCC_NO_CLICK_EXPAND — 设置时禁用点击展开（仅保留 /prompt / ctrl+o 键盘入口）
        if (TuiDisplayFlags.ClickExpandEnabled && PromptContextItem.IsPromptHit(hitId))
        {
            host.TogglePromptContext(host._collab.View.Messages.Items.OfType<PromptContextItem>()
                .FirstOrDefault(i => i.HitTestId == hitId));
            return true;
        }

        // 思考块点击展开/收起（含思考摘要的 Markdown/纯文本助手消息）
        if (TuiDisplayFlags.ClickExpandEnabled && hitId.StartsWith("thinking:", StringComparison.Ordinal))
        {
            var item = host._collab.View.Messages.Items.FirstOrDefault(i => i.HitTestId == hitId);
            if (item is MarkdownMessageItem md) md.ToggleThinking();
            else if (item is AssistantMessageItem msg) msg.ToggleThinking();
            return true;
        }

        // 工具调用标题行点击 — 展开或收起紧随其后的工具结果块
        if (TuiDisplayFlags.ClickExpandEnabled && hitId.StartsWith("tool-call:", StringComparison.Ordinal))
        {
            var items = host._collab.View.Messages.Items;
            for (var i = 0; i < items.Count - 1; i++)
            {
                if (items[i].HitTestId == hitId)
                {
                    if (items[i + 1] is ToolResultItem pairedResult) pairedResult.ToggleExpand();
                    break;
                }
            }

            return true;
        }

        // 面板空白命中（溢出行 "+N more" 等）— 吞：面板是 UI 交互区不启动文本选区
        //（对齐基准面板 Box onClick 包裹区域形态 CoordinatorAgentStatus.tsx:72-75）
        if (hitId == BackgroundTaskPanel.PanelHitId)
        {
            return true;
        }

        // 回底胶囊点击 — 回到消息区底部并恢复钉底（与 Ctrl+End 热键同一通道 ScrollMainToBottom；
        // 胶囊渲染注册 ReplView.JumpToBottomHitId，纯导航动作不挂 ClickExpand 开关）
        if (hitId == ReplView.JumpToBottomHitId)
        {
            host.ScrollMainToBottom();
            return true;
        }

        // 行级命中 — 选中该行（终态行可选：基准 AgentLine 任意状态 onClick 均可查看，
        // CoordinatorAgentStatus.tsx:74）+ 单击直查（等价键位 Enter 查看路径）
        if (host._collab.View.BackgroundTasks.TrySelectByHitId(hitId))
        {
            host.ShowSelectedBackgroundTask();
            return true;
        }

        return false;
    }

    private bool TryDispatchLinkClick(int screenRow, int col)
    {
        if (host._screenBuffers.Front is not { } front)
        {
            return false;
        }

        var links = front.Links(screenRow);
        for (var i = 0; i < links.Count; i++)
        {
            var span = links[i];
            if (col < span.StartCol || col >= span.EndCol)
            {
                continue;
            }

            if (span.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || span.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (host._callbacks.OpenUrl is { } openUrl)
                {
                    openUrl(span.Url);
                    return true;
                }
            }
            else if (span.Url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                var target = span.Url["file://".Length..];
                var hash = target.IndexOf('#');
                if (hash >= 0) target = target[..hash];
                if (host._callbacks.OpenFile is { } openFile)
                {
                    openFile(target);
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>选区屏幕投影（TASK066 C6 — SelectionScreen 从 host._screenBuffers.Front 前缓冲逐 cell
    /// 读，快照语义：每次交互传入当时的屏幕状态）：LineAt 供词/行粒度扫描（Blank 投影空格、
    /// SpacerTail 投影空格），CellAt 供文本提取（按 cell 跳过宽字符占位 — CJK 复制不再插入
    /// 空格，列号始终是 cell 网格坐标）；host._screenBuffers.Front 未就绪（null / host._renderState.FrontValid=false
    /// 渲染前）返回空投影（尺寸 0 — 交互 no-op 化，防 NRE 防选中陈旧帧内容）。</summary>
    private SelectionScreen BuildSelectionScreen()
    {
        if (host._screenBuffers.Front is not { } front || !host._renderState.FrontValid)
        {
            return new SelectionScreen(static _ => ReadOnlySpan<char>.Empty, 0, 0);
        }

        return new SelectionScreen(FrontLineAt, front.Cols, front.Rows, FrontCellCharAt, FrontCellContinuationAt);
    }

    /// <summary>选区高亮叠加（TASK066 C6 补全 — SelectionState.Bounds 投影到 Screen cell 网格做反色）。
    /// 在 host._collab.View.Render 之后、差分上屏之前调用 — 选区几何与 cell 内容都齐备，反色自动 diff 出屏。
    /// 选区坐标为屏幕网格坐标（0-based），与 host._screenBuffers.Back cell 索引直接对应；Bounds 已 NormalizeBounds（Start ≤ End，End inclusive）。</summary>
    public void ApplySelectionHighlight(Screen screen, SelectionState selection)
    {
        if (selection.Bounds is not { } bounds)
        {
            return;
        }

        var inverseStyle = screen.Styles.GetOrAdd(new TextStyle { Inverse = true });
        var startRow = Math.Max(0, bounds.Start.Row);
        var endRow = Math.Min(screen.Rows - 1, bounds.End.Row);
        for (var row = startRow; row <= endRow; row++)
        {
            var colStart = row == bounds.Start.Row ? bounds.Start.Col : 0;
            var colEnd = row == bounds.End.Row ? bounds.End.Col : screen.Cols - 1;
            colStart = Math.Max(0, colStart);
            colEnd = Math.Min(screen.Cols - 1, colEnd);
            for (var col = colStart; col <= colEnd; col++)
            {
                var cell = screen[row, col];
                if (cell.Width == CellWidth.SpacerTail)
                {
                    continue;
                }

                var existing = screen.Styles.Get(cell.StyleId);
                var preservedInverse = screen.Styles.GetOrAdd(existing with { Inverse = true });
                screen[row, col] = cell with { StyleId = preservedInverse };
            }
        }
    }

    /// <summary>前缓冲行文本（0-based 行 → 定长 Cols 文本；越界行返回空 span —
    /// SelectionScreen.LineAt 约定；鼠标事件低频，逐行分配可接受）。</summary>
    private ReadOnlySpan<char> FrontLineAt(int row)
    {
        if (host._screenBuffers.Front is not { } front || row < 0 || row >= front.Rows)
        {
            return ReadOnlySpan<char>.Empty;
        }

        var chars = new char[front.Cols];
        for (var col = 0; col < front.Cols; col++)
        {
            var cell = front[row, col];
            var scalar = cell.Value.Value;
            chars[col] = cell.Width == CellWidth.SpacerTail || scalar > 0xFFFF ? ' ' : (char)scalar;
        }

        return new string(chars);
    }

    /// <summary>前缓冲单 cell 字符（SelectionScreen.CellAt 约定）：宽字符 SpacerTail 与
    /// 补充平面 scalar 返回 <c>'\0'</c>（提取时跳过）；Blank 返回空格；越界返回 <c>'\0'</c>。</summary>
    private char FrontCellCharAt(int row, int col)
    {
        if (host._screenBuffers.Front is not { } front || row < 0 || row >= front.Rows || col < 0 || col >= front.Cols)
        {
            return '\0';
        }

        var cell = front[row, col];
        var scalar = cell.Value.Value;
        if (cell.Width == CellWidth.SpacerTail || scalar > 0xFFFF)
        {
            return '\0';
        }

        return scalar == 0 ? ' ' : (char)scalar;
    }

    /// <summary>前缓冲 cell 是否为宽字符 SpacerTail 延续（SelectionScreen.CellContinuationAt 约定 —
    /// 词粒度扫描据此把占位 cell 并入前导宽字符 run，CJK 双击不再被占位空格断词）。</summary>
    private bool FrontCellContinuationAt(int row, int col)
    {
        if (host._screenBuffers.Front is not { } front || row < 0 || row >= front.Rows || col < 0 || col >= front.Cols)
        {
            return false;
        }

        return front[row, col].Width == CellWidth.SpacerTail;
    }

    /// <summary>选中即复制（TASK066 C6 — Release 后选区固化即复制，基准 useCopyOnSelect.ts:44-80：
    /// isDragging=true 拖拽中等待 / 无选区重置 / settled（hasSelection &amp; !isDragging）且未
    /// 复制过才触发 — 事件驱动的 Release 路由天然等价（每次 Release 一次，基准 copiedRef 的
    /// "新拖拽重置"由新 Press 重锚定保证）；纯空白选区跳过（:74-77 trim 检查）；复制后选区
    /// 保留不清（copySelectionNoClear — 高亮留观）；委托 null = 复制能力降级无操作）。</summary>
    private void CopySelectionIfSettled()
    {
        if (host._callbacks.CopySelection is null || !host._inputState.Selection.HasSelection)
        {
            return;
        }

        var text = host._inputState.Selection.GetSelectedText(BuildSelectionScreen());
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        host._callbacks.CopySelection(text);
        NotifySelectionCopied(text);
    }

    /// <summary>Ctrl+C 有选区时复制选中文本（TASK415 — 对齐 Kimi Code 2.6 全屏 Ctrl-C 复制选区）：
    /// 复制后清除选区（下一次 ctrl+c 回到打断/退出语义）；无选区/纯空白/无复制委托返回 false 不消费。
    /// 与 <see cref="CopySelectionIfSettled"/> 共用同一选区文本提取与回调（不新增复制通道）。</summary>
    /// <returns>是否已复制并清除选区。</returns>
    public bool TryCopyCurrentSelection()
    {
        if (host._callbacks.CopySelection is null || !host._inputState.Selection.HasSelection)
        {
            return false;
        }

        var text = host._inputState.Selection.GetSelectedText(BuildSelectionScreen());
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        host._callbacks.CopySelection(text);
        NotifySelectionCopied(text);
        host._inputState.Selection.Clear();
        return true;
    }

    /// <summary>选区复制轻提示（Interaction.CopyFeedback — 1 开启：footer 通知已复制字符数/行数；
    /// 0 静默复制，不打扰；开关经 <see cref="TuiParams"/> 实时读取，env 切换即时生效）。
    /// 行/字符口径沿用 <see cref="TranscriptSelection.DescribeCopy"/>；纯空白/空文本在调用前已拦截，
    /// 未注入复制委托也不会进入本方法。时长复用 <c>UiStateController.NoPromptNoticeMs</c>（约 3s），
    /// 优先级保持 Medium（高优先级通知抢占由 ReplNotifications 侧语义承载）。</summary>
    private void NotifySelectionCopied(string text)
    {
        if (TuiParams.GetInt("Interaction.CopyFeedback") == 0)
        {
            return;
        }

        host._hostState.Notifications.Enqueue(
            FormatCopyFeedback(text),
            timeout: TimeSpan.FromMilliseconds(TuiParams.GetLong("UiStateController.NoPromptNoticeMs")));
    }

    /// <summary>复制反馈文案格式化（单行 = 非换行字符数；多行或末尾换行 = 行数）。纯静态纯函数便于单测。</summary>
    internal static string FormatCopyFeedback(string text)
    {
        var lines = text.Count(c => c == '\n') + (text.EndsWith('\n') ? 0 : 1);
        var chars = text.Count(c => c != '\n');
        return lines > 1 || text.EndsWith('\n')
            ? $"已复制选中文本 · {lines} 行"
            : $"已复制选中文本 · {chars} 字符";
    }
}
