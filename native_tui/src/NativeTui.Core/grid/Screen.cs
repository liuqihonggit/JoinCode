namespace NativeTui.Core.Grid;

/// <summary>
/// 终端 cell 网格 — 渲染管线的帧缓冲（对齐基准 ink/screen.ts）。
/// 职责：cols×rows 的 cell 存储、文本写入（宽字符自动占位）、Resize 保留左上、
/// golden 序列化（ToAnsiText — L1 cell golden 测试的期望输出形态）。
/// 线程模型：单线程（MainLoop）持有，跨线程由上层 Painter 投递。
/// </summary>
public sealed class Screen : IDisposable
{
    private Cell[] _cells;

    /// <summary>行级 damage 标记（6.2 — 基准 ink/screen.ts damage 语义：本帧写入过的行；
    /// diff 层跳过干净行 O(全屏)→O(变化)。写入路径必标（漏标 = 漏渲染）；Clear 重置；
    /// 双缓冲交换后 front 保留上帧标记（Compose 时 prev damage 可用）。</summary>
    private bool[] _damageRows;

    /// <summary>行级链接区间表（DSG043 P3 — 与 Rows 等长；空表 = 该行无链接）。
    /// 链接是行级原子数据非 cell 属性：链接变化必然伴随该行 cell 文本变化（diff 层天然重写整行），
    /// 无需 cell 级失效通知；Clear 原子清空防帧重画残留。</summary>
    private List<IReadOnlyList<LinkSpan>> _links;

    /// <summary>写入裁剪区栈（TASK066 F6 — 滚动区 overscan 窗口写入防写穿，对齐基准 ink 输出层
    /// 视口裁剪 render-node-to-output.ts:617 跳过可视窗外 children）：栈空 = 全屏可写（既有语义
    /// 零破坏）；ScrollBox 渲染期经 <see cref="ClipScope(Layout.Rect)"/> 压入自身 frame — 项写入越界丢弃
    ///（Render 调用副作用保留 — 动画推进/状态更新照常，终端输出按帧裁剪）。读路径不裁剪
    ///（选区/hit-test 全屏读取不受限）。</summary>
    private readonly Stack<Rect> _clips = new();

    /// <summary>创建指定尺寸的网格（全空白）。样式池为本帧私有（单缓冲场景）。</summary>
    public Screen(int cols, int rows)
        : this(cols, rows, new StylePool())
    {
    }

    /// <summary>
    /// 创建指定尺寸的网格并共享样式池 — 帧双缓冲场景：前后帧 Screen 必须共享同一池，
    /// 否则同一样式在不同帧拿到不同 styleId，CellDiffer 会产生假 diff（每帧全量重绘）。
    /// </summary>
    public Screen(int cols, int rows, StylePool sharedStyles)
    {
        Cols = cols;
        Rows = rows;
        _cells = CreateBlankCells(cols, rows);
        _links = NewLinkTable(rows);
        _damageRows = new bool[rows];
        Styles = sharedStyles;
    }

    /// <summary>行是否为本帧写入（damage — diff 层行过滤消费；越界 false）。</summary>
    public bool IsRowDamaged(int row) => row >= 0 && row < Rows && _damageRows[row];

    /// <summary>damage 标记是否可用（构造/Resize 均重建 — 恒 true；false = diff 层降级全量扫描的防御兜底面）。</summary>
    internal bool HasDamageTracking => _damageRows.Length == Rows;

    /// <summary>列数。</summary>
    public int Cols { get; private set; }

    /// <summary>行数。</summary>
    public int Rows { get; private set; }

    /// <summary>样式 intern 池（本帧缓冲关联）。</summary>
    public StylePool Styles { get; }

    /// <summary>读写指定 cell（越界返回 Blank，写入被忽略；写入另受 <see cref="_clips"/> 裁剪区栈顶限制 —
    /// 栈非空且 cell 在栈顶区域外时丢弃，TASK066 F6）。</summary>
    public Cell this[int row, int col]
    {
        get
        {
            if (row < 0 || row >= Rows || col < 0 || col >= Cols)
            {
                return Cell.Blank;
            }

            return _cells[row * Cols + col];
        }
        set
        {
            if (row < 0 || row >= Rows || col < 0 || col >= Cols || IsClipped(row, col))
            {
                return;
            }

            _cells[row * Cols + col] = value;
            _damageRows[row] = true;
        }
    }

    /// <summary>写入是否被裁剪区栈顶拦截（栈空 = 不裁剪 — 既有全屏写入语义零开销快速路径）。</summary>
    private bool IsClipped(int row, int col)
    {
        if (_clips.Count == 0)
        {
            return false;
        }

        var clip = _clips.Peek();
        return row < clip.Y || row >= clip.Y + clip.Height || col < clip.X || col >= clip.X + clip.Width;
    }

    /// <summary>行是否被裁剪区栈顶整体排除（行级写入入口 SetLinks 用 — 行在区域外丢弃）。</summary>
    private bool IsClippedRow(int row)
    {
        if (_clips.Count == 0)
        {
            return false;
        }

        var clip = _clips.Peek();
        return row < clip.Y || row >= clip.Y + clip.Height;
    }

    /// <summary>压入写入裁剪区并返回 using 作用域（TASK066 F6 — 推荐形态
    /// <c>using var _ = screen.ClipScope(frame);</c>，Dispose 弹出 — 结构性成对保障，
    /// 不暴露裸 Push/Pop 防泄漏失衡；嵌套 push 取栈顶最近区域）。</summary>
    public ClipScopeHandle ClipScope(Rect clip)
    {
        _clips.Push(clip);
        return new ClipScopeHandle(this);
    }

    /// <summary>裁剪区作用域 — <see cref="Screen.ClipScope(Layout.Rect)"/> 的 using 配对体（弹出幂等防御 — 空栈不抛）。</summary>
    public readonly struct ClipScopeHandle : IDisposable
    {
        private readonly Screen _screen;

        /// <summary>创建作用域（仅经 <see cref="Screen.ClipScope(Layout.Rect)"/> — 保证 push 配对）。</summary>
        internal ClipScopeHandle(Screen screen)
        {
            _screen = screen;
        }

        /// <summary>退出作用域弹出裁剪区（空栈 no-op — 防御性双 Dispose 容忍）。</summary>
        public void Dispose()
        {
            if (_screen._clips.Count > 0)
            {
                _screen._clips.Pop();
            }
        }
    }

    /// <summary>清空全部 cell 为空白（链接表原子清空 — 帧重画防旧链接残留）；
    /// damage 重置（新帧从零标记 — 调用时序保证 Compose 先于下帧 Clear，prev damage 不受影响）。</summary>
    public void Clear()
    {
        Array.Fill(_cells, Cell.Blank);
        for (var row = 0; row < _links.Count; row++)
        {
            _links[row] = [];
        }

        Array.Clear(_damageRows);
    }

    /// <summary>写入行级链接区间表（替换式 — 渲染器每帧重写本行区间；越界忽略；
    /// 裁剪区栈顶区域外的行丢弃 — TASK066 F6，与 cell 写入同语义）；
    /// 标记行 damage（链接变化必伴 cell 变化，防御性标记 — 漏标 = 漏渲染）。</summary>
    public void SetLinks(int row, IReadOnlyList<LinkSpan> spans)
    {
        if (row < 0 || row >= Rows || IsClippedRow(row))
        {
            return;
        }

        _links[row] = spans;
        _damageRows[row] = true;
    }

    /// <summary>读取行级链接区间表（越界返回空表 — 消费方零防御成本）。</summary>
    public IReadOnlyList<LinkSpan> Links(int row) =>
        row >= 0 && row < Rows ? _links[row] : [];

    /// <summary>调整尺寸，保留左上角既有内容（基准 resize 语义：先擦后画防闪烁由 diff 层处理）。</summary>
    public void Resize(int cols, int rows)
    {
        if (cols == Cols && rows == Rows)
        {
            return;
        }

        var resized = CreateBlankCells(cols, rows);
        var copyCols = Math.Min(cols, Cols);
        var copyRows = Math.Min(rows, Rows);
        for (var row = 0; row < copyRows; row++)
        {
            Array.Copy(_cells, row * Cols, resized, row * cols, copyCols);
        }

        var resizedLinks = NewLinkTable(rows);
        for (var row = 0; row < copyRows; row++)
        {
            resizedLinks[row] = _links[row];
        }

        _cells = resized;
        _links = resizedLinks;
        // 结构变化全标 damage（保守 — diff 层尺寸不同走全量，标记仅为行过滤安全性兜底）
        _damageRows = new bool[rows];
        Array.Fill(_damageRows, true);
        Cols = cols;
        Rows = rows;
    }

    /// <summary>新建行级链接表（全部空表 — 与行数等长）。</summary>
    private static List<IReadOnlyList<LinkSpan>> NewLinkTable(int rows)
    {
        var table = new List<IReadOnlyList<LinkSpan>>(rows);
        for (var row = 0; row < rows; row++)
        {
            table.Add(Array.Empty<LinkSpan>());
        }

        return table;
    }

    /// <summary>
    /// 在指定行列写入文本（宽字符占 Wide+SpacerTail 两格，零宽字符跳过，
    /// 宽字符放不下或越过 rightBound 即停止）。返回下一个可写列。
    /// rightBound 为 exclusive 右边界（帧裁剪），默认不限制（屏幕全宽）。
    /// </summary>
    public int WriteText(int row, int col, ReadOnlySpan<char> text, int styleId = 0, int rightBound = int.MaxValue)
    {
        var bound = Math.Min(rightBound, Cols);
        var index = 0;
        while (index < text.Length)
        {
            var ch = text[index];
            if (ch < 0x80)
            {
                index++;
                if (ch < 0x20 && ch != '\0')
                {
                    continue;
                }

                if (col >= bound)
                {
                    break;
                }

                this[row, col] = new Cell(new Rune(ch), styleId, CellWidth.Default);
                col++;
                continue;
            }

            var rune = RuneWidth.DecodeRune(text, index, out var consumed);
            index += consumed;
            var width = RuneWidth.Of(rune);
            if (width == 0)
            {
                continue;
            }

            if (width == 2)
            {
                if (col + 1 >= bound)
                {
                    break;
                }

                this[row, col] = new Cell(rune, styleId, CellWidth.Wide);
                this[row, col + 1] = new Cell(rune, styleId, CellWidth.SpacerTail);
                col += 2;
            }
            else
            {
                if (col >= bound)
                {
                    break;
                }

                this[row, col] = new Cell(rune, styleId, CellWidth.Default);
                col++;
            }
        }

        return col;
    }

    /// <summary>
    /// 序列化为带 SGR 的 ANSI 文本（L1 golden 期望形态）：
    /// 样式变化处插入 transition，SpacerTail 跳过，行尾默认空白（空格+默认样式）裁剪，
    /// 行尾为非 Default 样式时发重置序列。
    /// </summary>
    public string ToAnsiText()
    {
        var builder = new System.Text.StringBuilder();
        for (var row = 0; row < Rows; row++)
        {
            if (row > 0)
            {
                builder.Append('\n');
            }

            var lastContentCol = FindLastContentColumn(row);
            var currentStyle = 0;
            for (var col = 0; col <= lastContentCol; col++)
            {
                var cell = _cells[row * Cols + col];
                if (cell.Width == CellWidth.SpacerTail)
                {
                    continue;
                }

                if (cell.StyleId != currentStyle)
                {
                    builder.Append(Styles.Transition(currentStyle, cell.StyleId));
                    currentStyle = cell.StyleId;
                }

                builder.Append(cell.Value.ToString());
            }

            if (currentStyle != 0)
            {
                builder.Append(Styles.Transition(currentStyle, 0));
            }
        }

        return builder.ToString();
    }

    private int FindLastContentColumn(int row)
    {
        for (var col = Cols - 1; col >= 0; col--)
        {
            if (!_cells[row * Cols + col].Equals(Cell.Blank))
            {
                return col;
            }
        }

        return -1;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // 数组交给 GC，无句柄需要释放；实现 IDisposable 仅为统一 using 惯例
    }

    private static Cell[] CreateBlankCells(int cols, int rows)
    {
        var cells = new Cell[cols * rows];
        Array.Fill(cells, Cell.Blank);
        return cells;
    }
}
