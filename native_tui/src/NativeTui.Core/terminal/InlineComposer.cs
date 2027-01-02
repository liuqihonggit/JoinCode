namespace NativeTui.Core.Terminal;

/// <summary>内容坐标光标位置（列/行，行相对帧内容顶部；inline 模式下内容顶可滚入终端 scrollback）。</summary>
public readonly record struct CursorPos(int Col, int Row);

/// <summary>
/// inline（非 alt-screen）帧组装器 — 对齐基准 ink/log-update.ts 主屏渲染语义：
/// ① 相对光标操作（CR/LF/CUU/CUB/CUF）— 终端滚动后绝对坐标不可知，只有相对量可靠；
/// ② 增长行 append（LF 前进）自然滚入终端 scrollback 成为原生历史（可被终端选择复制）；
/// ③ 收缩清底部行（EraseLine）；④ 跨尺寸（列数变化 reflow）→ fullReset
/// （EraseScreen+EraseSavedLines+光标归位 绝对锚定整帧重绘 — reflow 后物理光标不可知，
/// 相对 CUU 落点失同步，对齐基准 clearTerminal.ts:59-69 + log-update.ts:509-512 renderFrame）；
/// 同行数（布局未变）时 scrollback 区差异忽略（不可达、回写会被钳制成残影，旧策略升级重置会擦历史）；
/// 软重锚定（ED2+归位整帧重绘，不发 ED3）用于退出浏览/高度变化/帧高收缩等保留历史的重锚场景；
/// ⑤ 首帧不清屏（保留终端既有历史）；⑥ 零变化零光标移动 → 零输出。
/// 帧尾光标由调用方指定（frameEndCursor，通常为输入框光标位），返回 nextCursor 供下帧传入。
/// OSC 8 超链接（DSG043 P3）：行级链接区间（Screen.SetLinks）在 cell 流输出时按区间边界
/// 注入开/闭序列对（与 SGR 正交 — 终端流上独立标记，对齐基准 ink Link 同构）；
/// 终端不支持（hyperlinksSupported=false）零注入纯文本降级。
/// </summary>
public sealed class InlineComposer
{
    /// <summary>超链接支持（false = 零注入降级 — Host 启动探测注入或测试显式关闭）。</summary>
    private readonly bool _hyperlinksSupported;

    /// <summary>创建组装器 — 超链接支持经 HyperlinkEmitter 终端白名单探测（默认）。</summary>
    public InlineComposer()
        : this(NativeTui.Core.Repl.HyperlinkEmitter.IsHyperlinkSupported())
    {
    }

    /// <summary>创建组装器（显式指定超链接支持 — 测试/降级通道）。</summary>
    public InlineComposer(bool hyperlinksSupported)
    {
        _hyperlinksSupported = hyperlinksSupported;
    }
    /// <summary>
    /// 组装 inline 帧输出。prev 为 null 表示首帧（从当前终端行起画，不清屏）；
    /// viewportRows 为终端视口行数（推算 scrollback 深度）；prevCursor 为上一帧尾光标
    /// （内容坐标），frameEndCursor 为本帧尾目标光标。
    /// </summary>
    public string Compose(Screen? prev, Screen next, int viewportRows, CursorPos prevCursor, CursorPos frameEndCursor, out CursorPos nextCursor)
    {
        var builder = new StringBuilder();
        var cursor = prevCursor;

        if (prev is null)
        {
            // 首帧光标物理列未知（终端提示符后任意列），无条件 CR 归零起点
            builder.Append('\r');
            cursor = new CursorPos(0, cursor.Row);
            RenderSlice(builder, next, 0, next.Rows, ref cursor);
        }
        else if (prev.Cols != next.Cols)
        {
            FullReset(builder, next, ref cursor);
        }
        else if (IsShrinkBeyondViewport(prev, next, viewportRows))
        {
            // TASK109 — 帧高收缩到视口内（inline 浏览态进入、消息收缩）：只清视口后整帧重画，
            // **不清 scrollback**。原路径走 FullReset 会把用户终端历史（EraseSavedLines）一并抹掉，
            // 而收缩本身不破坏历史 —— 只是被清首行不可达，重锚定到视口顶即可。
            // 必须先于差量路径判定：重锚定会整帧重画，scrollback 区的差异无关紧要，
            // 否则"窗口顶部行与原全量帧不同"会把这里误判成不可达改写而回退 fullReset。
            RepaintViewport(builder, next, ref cursor);
        }
        else
        {
            if (next.Rows < prev.Rows)
            {
                ClearBottomRows(builder, next.Rows, prev.Rows, ref cursor);
            }

            // 6.2 damage 行过滤 — 跳过双帧均未写入的干净行（长会话大屏 O(全屏)→O(变化)）；
            // TASK428 — 不可达的 scrollback 行同样跳过：相对光标回写会被终端钳制在视口顶 → 行错位残影，
            // 这些行的改色/图标/闪烁相位差异留在终端历史里即可（升级 FullReset 会连用户既有历史一起清掉）。
            var scrollbackRows = ScrollbackRows(prev.Rows, viewportRows);
            var damage = DamageUnion(prev, next);
            foreach (var (row, startCol, endCol) in CellDiffer.ScanSegments(prev, next, damage))
            {
                if (row < scrollbackRows)
                {
                    continue;
                }

                MoveTo(builder, ref cursor, new CursorPos(startCol, row));
                AppendStyledCells(builder, next, row, startCol, endCol, ref cursor);
            }

            if (next.Rows > prev.Rows)
            {
                RenderSlice(builder, next, prev.Rows, next.Rows, ref cursor);
            }
        }

        MoveTo(builder, ref cursor, frameEndCursor);
        nextCursor = frameEndCursor;
        return builder.ToString();
    }

    /// <summary>
    /// 帧占用的物理行中落进 scrollback 的行数 —— 帧占 <paramref name="frameRows"/> + 1 物理行：
    /// 每行收尾的 CRLF 会多产出一行空行承载光标（<see cref="RenderSlice"/> 语义），
    /// 故恰好填满视口时（frameRows == viewportRows）顶行已被这条尾随换行顶进 scrollback。
    /// 旧式 <c>frameRows - viewportRows</c> 少算这一行，会让"顶行不可达"的收缩/改写漏判 →
    /// 相对 CUU 被终端钳制在视口顶，写错行 → 残影。
    /// </summary>
    private static int ScrollbackRows(int frameRows, int viewportRows) =>
        Math.Max(0, frameRows + 1 - viewportRows);

    /// <summary>prev ∪ next damage 行并集（6.2 — 与 CellDiffer.DamageUnion 同语义；null = 降级全量）。</summary>
    private static bool[]? DamageUnion(Screen prev, Screen next)
    {
        if (!prev.HasDamageTracking || !next.HasDamageTracking)
        {
            return null;
        }

        var rows = Math.Min(prev.Rows, next.Rows);
        var union = new bool[rows];
        for (var row = 0; row < rows; row++)
        {
            union[row] = prev.IsRowDamaged(row) || next.IsRowDamaged(row);
        }

        return union;
    }

    /// <summary>收缩是否必须重锚定（不能走 ClearBottomRows + 差量）：
    /// ① 被清首行已落进 scrollback 区（CUU 被终端钳制在视口顶，从视口顶清行会错擦可见区并引发多余滚屏）；
    /// ② 上一帧顶行已在 scrollback（可达下界 &gt; 0）—— 差量要回写的帧首行同样不可达，CUU 钳制会行错位残影。
    /// 两条任一成立 → <see cref="RepaintViewport"/> 软重锚定（ED2+归位整帧重画，不发 ED3）。
    /// 可达下界是 scrollback 深度（含尾随空行 — 见 <see cref="ScrollbackRows"/>）。</summary>
    private static bool IsShrinkBeyondViewport(Screen prev, Screen next, int viewportRows)
    {
        if (next.Rows >= prev.Rows)
        {
            return false;
        }

        var scrollbackRows = ScrollbackRows(prev.Rows, viewportRows);
        return next.Rows < scrollbackRows || scrollbackRows > 0;
    }

    /// <summary>fullReset：2J+3J+光标归位 绝对锚定（对齐基准 clearTerminal.ts:59-69 — 终端
    /// resize 时 conhost reflow 重排缓冲区，物理光标落点由 reflow 决定，相对 CUU 从旧内容坐标
    /// 信念出发必然失同步；清视口+清 scrollback+归零后整帧重绘，重排无关确定性对齐）→
    /// 整帧重绘 [0, Rows)（对齐基准 log-update.ts:509-512 renderFrame — scrollback 由重绘自然重建）。</summary>
    private void FullReset(StringBuilder builder, Screen next, ref CursorPos cursor)
    {
        builder.Append(Csi.EraseScreen());
        builder.Append(Csi.EraseSavedLines());
        builder.Append(Csi.CursorPosition(1, 1));
        cursor = new CursorPos(0, 0);
        RenderSlice(builder, next, 0, next.Rows, ref cursor);
    }

    /// <summary>
    /// 视口重画（TASK109）：清视口（ED 2 — 保留 scrollback）+ 光标归位 + 从视口顶整帧重画。
    /// 用于帧高收缩（inline 浏览态进入、长会话高度收缩）：被清的行已在 scrollback 不可达，
    /// 相对 CUU 会被终端钳制在视口顶，故必须重锚定；但历史本身无需丢弃 —— 与
    /// <see cref="FullReset"/> 的差别就是不发 ED 3。
    /// TASK428：帧高 ≥ 视口时也不再回退 FullReset —— 整帧重画的尾随 CRLF 会把顶行自然顶出视口
    /// （与增长 append 同一物理语义），可见尾部由本帧重绘覆盖；清保存行只会抹掉用户既有历史。
    /// </summary>
    private void RepaintViewport(StringBuilder builder, Screen next, ref CursorPos cursor)
    {
        ReanchorFrame(builder, next, ref cursor);
    }

    /// <summary>软重锚定（不发 ED3）：ED2 + CUP(1,1) + 整帧重绘，光标绝对归位。
    /// 与 <see cref="FullReset"/> 的唯一差别是不发 EraseSavedLines —— 终端既有 scrollback 保留。</summary>
    private void ReanchorFrame(StringBuilder builder, Screen next, ref CursorPos cursor)
    {
        builder.Append(Csi.EraseScreen());
        builder.Append(Csi.CursorPosition(1, 1));
        cursor = new CursorPos(0, 0);
        RenderSlice(builder, next, 0, next.Rows, ref cursor);
    }

    /// <summary>
    /// 软重锚定公开面（TASK428 — 退出浏览态 / 终端高度变化路径）：不清 scrollback，
    /// 从当前光标位置重锚到帧尾光标；返回输出序列与下一帧尾光标。
    /// </summary>
    public string Reanchor(Screen next, CursorPos prevCursor, CursorPos frameEndCursor, out CursorPos nextCursor)
    {
        var builder = new StringBuilder();
        var cursor = prevCursor;
        ReanchorFrame(builder, next, ref cursor);
        MoveTo(builder, ref cursor, frameEndCursor);
        nextCursor = frameEndCursor;
        return builder.ToString();
    }

    /// <summary>
    /// 清底部行 [firstClearedRow, prevRows) — 光标移到被清首行，逐行 EraseLine + LF 行进
    /// （最后行不 LF，防止多余滚屏）；光标停在最后被清行行首。
    /// </summary>
    private static void ClearBottomRows(StringBuilder builder, int firstClearedRow, int prevRows, ref CursorPos cursor)
    {
        MoveTo(builder, ref cursor, new CursorPos(0, firstClearedRow));
        for (var row = firstClearedRow; row < prevRows; row++)
        {
            builder.Append(Csi.EraseLine());
            if (row + 1 < prevRows)
            {
                builder.Append("\r\n");
            }
        }

        cursor = new CursorPos(0, prevRows - 1);
    }

    /// <summary>
    /// 渲染行切片 [startRow, endRow)：每行 CR+LF 前进到目标行（LF 在视口底滚屏创建新行 —
    /// CUD 无法创建行）、行内写到内容末列、行尾 CR+LF（对齐基准 renderFrameSlice 每行收尾）。
    /// </summary>
    private void RenderSlice(StringBuilder builder, Screen next, int startRow, int endRow, ref CursorPos cursor)
    {
        for (var row = startRow; row < endRow; row++)
        {
            if (cursor.Row < row)
            {
                MoveTo(builder, ref cursor, new CursorPos(0, row));
            }
            else if (cursor.Col > 0)
            {
                builder.Append('\r');
                cursor = new CursorPos(0, row);
            }

            var lastContent = FindLastContentColumn(next, row);
            if (lastContent >= 0)
            {
                AppendStyledCells(builder, next, row, 0, lastContent, ref cursor);
            }

            builder.Append("\r\n");
            cursor = new CursorPos(0, row + 1);
        }
    }

    /// <summary>相对光标移动：跨行 CR + CUU/LF（向下必用 LF — 视口底滚屏创建行）+ CUF；同行 CUF/CUB。</summary>
    private static void MoveTo(StringBuilder builder, ref CursorPos cursor, CursorPos target)
    {
        if (cursor.Row != target.Row)
        {
            builder.Append('\r');
            var dy = target.Row - cursor.Row;
            if (dy > 0)
            {
                builder.Append('\n', dy);
            }
            else
            {
                builder.Append(Csi.CursorUp(-dy));
            }

            if (target.Col > 0)
            {
                builder.Append(Csi.CursorForward(target.Col));
            }
        }
        else
        {
            var dx = target.Col - cursor.Col;
            if (dx > 0)
            {
                builder.Append(Csi.CursorForward(dx));
            }
            else if (dx < 0)
            {
                builder.Append(Csi.CursorBackward(-dx));
            }
        }

        cursor = target;
    }

    /// <summary>写样式化 cell 段 — 委托 <see cref="AnsiCellWriter"/>（样式 + OSC 8 区间注入公共件；
    /// 相对光标列由本地 cursor 跟踪换算）。</summary>
    private void AppendStyledCells(StringBuilder builder, Screen next, int row, int startCol, int endCol, ref CursorPos cursor)
    {
        var cursorCol = cursor.Col;
        AnsiCellWriter.AppendStyledCells(builder, next, row, startCol, endCol, _hyperlinksSupported, ref cursorCol);
        cursor = new CursorPos(cursorCol, cursor.Row);
    }

    /// <summary>行内最后非空列（无内容返回 -1）。</summary>
    private static int FindLastContentColumn(Screen screen, int row)
    {
        for (var col = screen.Cols - 1; col >= 0; col--)
        {
            if (!screen[row, col].Equals(Cell.Blank))
            {
                return col;
            }
        }

        return -1;
    }
}
