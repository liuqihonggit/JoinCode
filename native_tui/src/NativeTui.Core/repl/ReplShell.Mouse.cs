namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 鼠标事件与选区渲染（partial；行为已迁入 MouseController）。</summary>
public sealed partial class ReplShell
{
    private readonly MouseController _mouse;

    public void HandleMouseEvent(MouseEvent evt) => _mouse.HandleMouseEvent(evt);

    private void ApplySelectionHighlight(Screen screen, SelectionState selection) => _mouse.ApplySelectionHighlight(screen, selection);

    /// <summary>鼠标事件与选区行为 — 从 ReplShell 迁出的独立控制器（持有宿主引用访问共享状态）。</summary>
    private sealed class MouseController(ReplShell host)
    {
    /// <summary>鼠标事件路由（TASK066 C5+C6 连线 — HandleKeyPress 顶部拦截后的唯一分派面）：
    /// <list type="bullet">
    /// <item><b>模态互斥</b>：权限/命令对话框/模型选择器/三对话框（导出/快速打开/全局搜索）/
    /// 搜索/后台任务选中态/详情/帮助面板挂起期间鼠标事件直接吞掉（模态期间不可交互 — 含滚轮；
    /// 对齐 HandleKeyPress 模态链序的镜像判定）。</item>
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
    public void HandleMouseEvent(MouseEvent evt)
    {
        // 模态互斥 — 挂起期间鼠标全吞（含滚轮；链序对齐 HandleKeyPress 的模态分派序）
        // TASK109 P19 — help 面板例外：它只占 11 行却会压缩消息区，用户必须能滚轮翻看被挤掉的历史
        var isWheel = evt.Kind is MouseKind.WheelUp or MouseKind.WheelDown;
        if (host._hostState.Permission.IsPending
            || host._dialogs.CommandDialog.IsPending
            || host._dialogs.ModelPicker.IsPending
            || host._dialogs.ExportDialog is not null
            || host._dialogs.QuickOpenDialog is not null
            || host._dialogs.GlobalSearchDialog is not null
            || host._hostState.Search is not null
            || host._collab.View.BackgroundTasks.IsSelectionActive
            || host._dialogs.BackgroundTaskDetailOpen
            || (host._hostState.HelpOpen && !isWheel))
        {
            return;
        }

        // transcript 特例 — 滚轮滚动 + 选区交互（Press/Drag/Release），其余鼠标吞掉
        if (host._transcript.IsActive)
        {
            if (evt.Kind is MouseKind.WheelUp or MouseKind.WheelDown)
            {
                host._inputState.Selection.Clear();
                // C5 P3 — 加速度步长（基准 computeWheelStep :255-265 — 窗内连发 ramp/超窗回 base）；
                // E 收尾 — 方向参数（翻转挂起/弹跳判定/真翻转重置 — 基准 computeWheelStep :177-217）
                var down = evt.Kind == MouseKind.WheelDown;
                var step = host._wheelSpeed.OnWheelEvent(down);
                host._transcript.ScrollBy(down ? step : -step);
            }
            else if (evt.Kind is MouseKind.Press or MouseKind.Drag or MouseKind.Release)
            {
                // 第二屏选区交互 — transcript 全屏渲染坐标与 host._screenBuffers.Back 一致，无需 inline 转换
                host._inputState.Selection.HandleMouse(evt, BuildSelectionScreen());
                if (evt.Kind == MouseKind.Release)
                {
                    CopySelectionIfSettled();
                }
            }

            return;
        }

        // TASK077 — hover 高亮：Move 事件经 HitTest 查询，命中注入提示词项时切换 hover 样式。
        // DEC 1003 启用无按钮移动上报（Move 事件量经终端节流可控；状态变化由每拍渲染消费）
        // 开关 JCC_NO_HOVER — 设置时禁用 hover 高亮；JCC_NO_MOUSE_TRACKING 隐式禁用（无 Move 事件）
        if (TuiDisplayFlags.HoverHighlightEnabled
            && evt.Kind == MouseKind.Move
            && host._collab.View.Messages.Items.OfType<PromptContextItem>().Any())
        {
            var screenRow = evt.Row;
            if (host._renderState.Inline && host._collab.ViewportProbe is { } probe)
            {
                var viewportOffset = probe.QueryViewportOffset(host._renderState.Cursor.Row);
                screenRow = TerminalViewportProbe.ScreenRowFromSgr(evt.Row, viewportOffset);
            }

            var hitId = host._collab.View.HitTests.HitTest(screenRow, evt.Col);
            foreach (var promptItem in host._collab.View.Messages.Items.OfType<PromptContextItem>())
            {
                promptItem.IsHovered = PromptContextItem.IsPromptHit(hitId) && promptItem.HitTestId == hitId;
            }

            return;
        }

        // TASK066 C2 消费 — 单击命中分派（先于选区锚定；模态互斥/transcript 特例之后 —
        // 挂起期间点击已吞不变）：无修饰左键 Press 经命中表查询，面板行命中 → 选中该行 +
        // 单击直查（对齐基准 CoordinatorAgentStatus.tsx:73-75 onClick 单击即查看；一次点击等价
        // 键位 Shift+Down 定位 + Enter 查看两步）；命中 null / 非面板域 id 回落既有 Press 链零破坏。
        // 差异注明：基准组件 click 于 Release 无拖拽单击时经 dispatchClick 触发（App.tsx:650-654 —
        // Press 无差别锚定选区、Release 固化无选区才分发组件），w2 于 Press 即触发（单击语义等价、
        // 面板区域点击不残留选区 anchor）；基准 hover 高亮（AgentLine onMouseEnter/onMouseLeave
        // CoordinatorAgentStatus.tsx:99-127）不在本接线范围（w2 无 hover 追踪通道）
        if (evt.Kind == MouseKind.Press
            && evt.Button == MouseButton.Left
            && !evt.Shift && !evt.Meta && !evt.Ctrl
            && TryDispatchHitTestClick(evt))
        {
            return;
        }

        switch (evt.Kind)
        {
            case MouseKind.WheelUp:
                // 基准 scroll:lineUp 先清选区（ScrollKeybindingHandler.tsx:468 — 滚动使屏幕
                // 坐标选区错位）；inline 模式终端原生回看 no-op（ScrollIfViewport 先例）；
                // 步长 = 加速度 ramp（C5 P3 — 基准 computeWheelStep :255-265）；
                // E 收尾 — 方向参数 false（翻转挂起/弹跳判定 — 基准 computeWheelStep :177-217）
                host._inputState.Selection.Clear();
                host.ScrollMain(-host._wheelSpeed.OnWheelEvent(down: false));
                return;
            case MouseKind.WheelDown:
                host._inputState.Selection.Clear();
                host.ScrollMain(host._wheelSpeed.OnWheelEvent(down: true));
                return;
            case MouseKind.WheelLeft or MouseKind.WheelRight:
                // 无横向滚动面 — no-op（w2 滚动区仅纵向；基准同样未消费横向滚轮）
                return;
            default:
                // 选区交互 — Press/Drag/Release 路由状态机（滚轮/Move 已在上方 return）
                // TASK077 — inline 模式 SGR 鼠标坐标是终端视口坐标，选区高亮用 Screen 内容坐标，
                // 用 TerminalViewportProbe 转换（与 TryDispatchHitTestClick 同一转换路径）
                var selectionEvt = evt;
                if (host._renderState.Inline && host._collab.ViewportProbe is { } probe)
                {
                    var viewportOffset = probe.QueryViewportOffset(host._renderState.Cursor.Row);
                    selectionEvt = evt with { Row = TerminalViewportProbe.ScreenRowFromSgr(evt.Row, viewportOffset) };
                }
                host._inputState.Selection.HandleMouse(selectionEvt, BuildSelectionScreen());
                if (evt.Kind == MouseKind.Release)
                {
                    CopySelectionIfSettled();
                }

                return;
        }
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

        // 注入提示词折叠项点击 — 打开该轮注入详情页（/prompt 打开最近一轮，同效）
        // 开关 JCC_NO_CLICK_EXPAND — 设置时禁用点击展开（仅保留 /prompt / ctrl+o 键盘入口）
        if (TuiDisplayFlags.ClickExpandEnabled && PromptContextItem.IsPromptHit(hitId))
        {
            host.TogglePromptContext(host._collab.View.Messages.Items.OfType<PromptContextItem>()
                .FirstOrDefault(i => i.HitTestId == hitId));
            return true;
        }

        // 面板空白命中（溢出行 "+N more" 等）— 吞：面板是 UI 交互区不启动文本选区
        //（对齐基准面板 Box onClick 包裹区域形态 CoordinatorAgentStatus.tsx:72-75）
        if (hitId == BackgroundTaskPanel.PanelHitId)
        {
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
                screen[row, col] = cell with { StyleId = inverseStyle };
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
    }
    }
}
