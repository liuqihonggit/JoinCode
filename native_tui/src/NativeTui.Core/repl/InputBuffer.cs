namespace NativeTui.Core.Repl;

/// <summary>
/// 输入缓冲编辑器 — 对齐基准 hooks/useTextInput 的编辑语义 + PromptInput.tsx 的多行/粘贴/undo 增强。
/// 光标为文本内偏移（0..Text.Length），所有操作边界钳制；Render 时由 PromptInputBox 消费。
/// 多行：InsertNewline 插入换行符拆逻辑行，Home/End/Kill 收敛为行内语义（单行时与全文语义逐字节一致），
/// MoveCursorVertically 跨行垂直移动保持目标列（短行钳制行尾）。
/// 粘贴：Paste 入口经 PastedContentTracker 清洗+折叠登记（显示 [Pasted text #N]，提交取 ExpandedText 全文）。
/// undo：结构性编辑前压快照栈（容量 100，相同文本去重），Undo 弹栈恢复文本与光标（基准 ctrl+_/ctrl+shift+-）。
/// </summary>
public sealed partial class InputBuffer
{
    /// <summary>undo 快照栈容量（超容量淘汰最旧）。</summary>
    private static readonly int UndoCapacity = TuiParams.GetInt("InputBuffer.UndoCapacity"); // yaml默认 100

    private readonly StringBuilder _text = new();
    private readonly PastedContentTracker _pasteTracker = new();
    private readonly List<UndoSnapshot> _undoStack = [];
    private readonly List<UndoSnapshot> _redoStack = [];
    private bool _hasAppliedTruncation;
    private bool _undoRedoEnabled;
    private bool _undoRestoreAttachments;
    private Func<AttachmentListState>? _captureAttachments;
    private Action<AttachmentListState>? _restoreAttachments;

    /// <summary>创建空缓冲。</summary>
    public InputBuffer()
    {
    }

    private InputBuffer(string text, int cursorCol)
    {
        _text.Append(text);
        CursorCol = cursorCol;
    }

    /// <summary>工厂：指定文本与光标位置（测试/恢复用）。</summary>
    public static InputBuffer Of(string text, int cursorCol) => new(text, cursorCol);

    /// <summary>当前文本。</summary>
    public string Text => _text.ToString();

    /// <summary>光标文本内偏移（0..Text.Length）。</summary>
    public int CursorCol { get; private set; }

    /// <summary>是否含换行符（多行形态 — 单行路径全部走原语义零变化）。</summary>
    public bool IsMultiline
    {
        get
        {
            for (var i = 0; i < _text.Length; i++)
            {
                if (_text[i] == '\n')
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>逻辑行数（按 \n 拆分；空文本为 1 行）。</summary>
    public int LineCount
    {
        get
        {
            var count = 1;
            for (var i = 0; i < _text.Length; i++)
            {
                if (_text[i] == '\n')
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>光标所在逻辑行索引（0 起）。</summary>
    public int CursorLineIndex => LineOf(CursorCol);

    /// <summary>光标在所在逻辑行内的偏移（0 起，不含换行符）。</summary>
    public int CursorLineColumn => ColumnOf(CursorCol);

    /// <summary>undo 可用（快照栈非空）。</summary>
    public bool CanUndo => _undoStack.Count > 0;

    /// <summary>redo 可用（撤销重做总开关开启且重做栈非空）。</summary>
    public bool CanRedo => _undoRedoEnabled && _redoStack.Count > 0;

    /// <summary>
    /// 标记撤销检查点（TASK407 — 粘贴图片等「附件登记先于文本插入」场景用：
    /// 在附件变更前强制拍摄含附件快照的新组快照，使后续 Insert 的 undo 一并恢复附件）。
    /// 未开启撤销重做时 no-op。
    /// </summary>
    public void MarkUndoCheckpoint()
    {
        if (!_undoRedoEnabled)
        {
            return;
        }

        _forceNewUndoGroup = true;
        PushUndoSnapshotCore(clearRedo: true, forcePush: true);
    }

    /// <summary>
    /// 配置撤销/重做历史（TASK407 — 非 Vim 输入区撤销重做 + 附件恢复）。
    /// 关闭时保持旧行为：Undo 不记重做栈、不恢复附件、Redo 恒 false。
    /// </summary>
    /// <param name="enabled">是否启用重做栈与附件快照。</param>
    /// <param name="restoreAttachments">撤销/重做时是否恢复附件列表快照。</param>
    /// <param name="captureAttachments">附件快照拍摄委托（可为 null）。</param>
    /// <param name="restoreAttachmentsAction">附件快照恢复委托（可为 null）。</param>
    internal void ConfigureUndoRedo(
        bool enabled,
        bool restoreAttachments,
        Func<AttachmentListState>? captureAttachments,
        Action<AttachmentListState>? restoreAttachmentsAction)
    {
        _undoRedoEnabled = enabled;
        _undoRestoreAttachments = enabled && restoreAttachments;
        _captureAttachments = captureAttachments;
        _restoreAttachments = restoreAttachmentsAction;
        if (!enabled)
        {
            _redoStack.Clear();
        }
    }

    /// <summary>提交全文（折叠引用展开回登记原文 — 显示折叠形态，提交全文语义）。</summary>
    public string ExpandedText => _pasteTracker.ExpandReferences(Text);

    /// <summary>在光标处插入字符，光标后移。</summary>
    public void Insert(char ch)
    {
        PushUndoSnapshot();
        BeginEditText();
        _text.Insert(CursorCol, ch);
        CursorCol++;
    }

    /// <summary>在光标处插入文本（E4 接线 — 图片附件占位 [Image #N] 插入入口，基准 insertTextAtCursor
    /// PromptInput.tsx:1181；与 Paste 共用 InsertText 实现）— 空文本无操作，光标移到插入段末尾。</summary>
    public void Insert(string text) => InsertText(text);

    /// <summary>在光标处插入换行符（基准 shift+enter 换行）— 光标落到新行行首。</summary>
    public void InsertNewline()
    {
        PushUndoSnapshot();
        BeginEditText();
        _text.Insert(CursorCol, '\n');
        CursorCol++;
    }

    /// <summary>删除光标前字符（光标 0 时无操作）— 行首时删除前一行的换行符（合并两行）；
    /// grapheme 语义（DSG044 L2）：删光标前完整 cluster（emoji 代理对/ZWJ 链/组合符附加一次删整块，
    /// 不留半代理对 — 对齐基准 deleteTokenBefore 的 grapheme 边界）；
    /// chip 整删（8.16 — 基准 deleteTokenBefore）：光标紧邻 [Pasted text #N…]/[Image #N] 折叠引用
    /// 之后时一次退格删整块引用（逐字符删 15+ 次不可用）。</summary>
    public void Backspace()
    {
        BeginEditText();
        if (CursorCol == 0)
        {
            return;
        }

        var chipStart = FindChipStartBeforeCursor();
        if (chipStart >= 0)
        {
            PushUndoSnapshot();
            _text.Remove(chipStart, CursorCol - chipStart);
            CursorCol = chipStart;
            return;
        }

        PushUndoSnapshot();
        var start = PreviousGraphemeStart(CursorCol);
        _text.Remove(start, CursorCol - start);
        CursorCol = start;
    }

    /// <summary>光标前的完整折叠引用 chip 起点（[Pasted text #N…]/[Image #N] — 右边界必须紧贴
    /// 光标才算整删目标；未匹配返回 -1）。</summary>
    private int FindChipStartBeforeCursor()
    {
        var text = _text.ToString();
        if (CursorCol < 2 || text[CursorCol - 1] != ']')
        {
            return -1;
        }

        var open = text.LastIndexOf('[', CursorCol - 2);
        if (open < 0)
        {
            return -1;
        }

        var chip = text.AsSpan(open, CursorCol - open);
        return ChipPattern().IsMatch(chip) ? open : -1;
    }

    /// <summary>折叠引用 chip 模式（基准 deleteTokenBefore token 形态 — 行内可带 +M lines 尾缀）。</summary>
    [GeneratedRegex(@"^\[(?:Pasted text|Image) #\d+(?: \+\d+ lines)?\]$")]
    private static partial Regex ChipPattern();

    /// <summary>删除光标处字符（光标在末尾时无操作）。</summary>
    public void Delete()
    {
        BeginEditText();
        if (CursorCol >= _text.Length)
        {
            return;
        }

        PushUndoSnapshot();
        _text.Remove(CursorCol, 1);
    }

    /// <summary>光标左移一个 grapheme（钳制 0；跨换行符移动 — \n 占一个偏移；
    /// grapheme 语义 DSG044 L2：emoji 代理对/ZWJ 链/组合符附加一次跨整块 —
    /// 对齐基准 Cursor.ts prevOffset 跳 grapheme 边界）。</summary>
    public void Left()
    {
        BeginEditText();
        CursorCol = PreviousGraphemeStart(CursorCol);
    }

    /// <summary>光标右移一个 grapheme（钳制文本长度；跨换行符移动；
    /// grapheme 语义 DSG044 L2 — 对齐基准 Cursor.ts nextOffset）。</summary>
    public void Right()
    {
        BeginEditText();
        CursorCol = NextGraphemeStart(CursorCol);
    }

    /// <summary>光标左侧最近的 grapheme 起点（按键级调用 — ToString 分配可接受；
    /// 光标在 cluster 中间[异常态]归到本 cluster 起点）。</summary>
    private int PreviousGraphemeStart(int cursor)
    {
        var text = _text.ToString();
        var prevStart = 0;
        var start = 0;
        while (start < cursor && GraphemeSegmenter.TryNext(text, start, out var end))
        {
            if (end >= cursor)
            {
                return start;
            }

            prevStart = start;
            start = end;
        }

        return prevStart;
    }

    /// <summary>光标右侧最近的 grapheme 终点（光标在 cluster 中间[异常态]归到本 cluster 终点）。</summary>
    private int NextGraphemeStart(int cursor)
    {
        var text = _text.ToString();
        var start = 0;
        while (GraphemeSegmenter.TryNext(text, start, out var end))
        {
            if (start >= cursor || end > cursor)
            {
                return end;
            }

            start = end;
        }

        return _text.Length;
    }

    /// <summary>光标跳到当前逻辑行行首（单行 = 全文首，对齐既有语义）。</summary>
    public void Home()
    {
        BeginEditText();
        CursorCol -= CursorLineColumn;
    }

    /// <summary>光标跳到当前逻辑行行尾（单行 = 全文尾，对齐既有语义）。</summary>
    public void End()
    {
        BeginEditText();
        var line = CursorLineIndex;
        CursorCol = LineStartOffset(line) + LineLength(line);
    }

    /// <summary>垂直移动光标 dy 行（基准 multiline 上下键）— 保持目标列，短行钳制行尾；首/末行外无操作。</summary>
    public void MoveCursorVertically(int dy)
    {
        BeginEditText();
        var line = CursorLineIndex;
        var targetLine = Math.Clamp(line + dy, 0, LineCount - 1);
        if (targetLine == line)
        {
            return;
        }

        var column = CursorLineColumn;
        CursorCol = LineStartOffset(targetLine) + Math.Min(column, LineLength(targetLine));
    }

    /// <summary>视觉行垂直移动（DSG044 L4 — 基准 useTextInput.ts:269-316 三级回退第一级）：
    /// 软折行内上下键细移 — 同显示列移到相邻视觉行（grapheme 边界对齐，短行钳制行尾）；
    /// 首/末视觉行外返回 false（调用方走第二级逻辑行/第三级历史导航回退）。
    /// cols = 终端总宽（折行内容宽 = cols - PromptWidth，与渲染投影同公式）。</summary>
    public bool TryMoveVisualVertically(int dy, int cols)
    {
        BeginEditText();
        var (visualLines, logicalLines, index, displayCol) = VisualContext(cols);
        var target = index + dy;
        if (target < 0 || target >= visualLines.Count)
        {
            return false;
        }

        CursorCol = LogicalStart(logicalLines, visualLines[target].LogicalLine)
            + visualLines[target].StartOffset
            + OffsetForDisplayCol(logicalLines[visualLines[target].LogicalLine], visualLines[target], displayCol);
        return true;
    }

    /// <summary>视觉行 Home（DSG044 L4 — 基准 Cursor.ts:426-442）：中部 → 视觉行首；
    /// 已在视觉行首 → 上一视觉行尾（连按上跳）；视觉行 0 首 → 保持 0（全局首）。</summary>
    public void HomeVisual(int cols)
    {
        BeginEditText();
        var (visualLines, logicalLines, index, displayCol) = VisualContext(cols);
        if (displayCol > 0)
        {
            CursorCol = LogicalStart(logicalLines, visualLines[index].LogicalLine) + visualLines[index].StartOffset;
            return;
        }

        if (index == 0)
        {
            return;
        }

        var previous = visualLines[index - 1];
        CursorCol = LogicalStart(logicalLines, previous.LogicalLine) + previous.StartOffset + previous.Length;
    }

    /// <summary>视觉行 End（DSG044 L4 — 基准 Cursor.ts:455-460 视觉行尾语义）。</summary>
    public void EndVisual(int cols)
    {
        BeginEditText();
        var (visualLines, logicalLines, index, _) = VisualContext(cols);
        var current = visualLines[index];
        CursorCol = LogicalStart(logicalLines, current.LogicalLine) + current.StartOffset + current.Length;
    }

    /// <summary>视觉行上下文（折行投影 + 光标视觉行定位）— cols 语义同 <see cref="TryMoveVisualVertically"/>。</summary>
    private (List<VisualLine> VisualLines, List<string> LogicalLines, int Index, int DisplayCol) VisualContext(int cols)
    {
        var text = _text.ToString();
        var visualLines = InputLineLayout.Wrap(text, Math.Max(1, cols - PromptInputBox.PromptWidth));
        var logicalLines = PromptInputBox.SplitLogicalLines(text);
        var (index, displayCol) = PromptInputBox.LocateVisualCursor(text, visualLines, CursorCol);
        return (visualLines, logicalLines, index, displayCol);
    }

    /// <summary>逻辑行全局 char 起点（逻辑行长度 + 换行符累计）。</summary>
    private static int LogicalStart(List<string> logicalLines, int logicalLine)
    {
        var start = 0;
        for (var i = 0; i < logicalLine; i++)
        {
            start += logicalLines[i].Length + 1;
        }

        return start;
    }

    /// <summary>视觉行内显示列 → char 偏移（逐 grapheme 累计宽度，超行尾钳制）。</summary>
    private static int OffsetForDisplayCol(string lineText, VisualLine visual, int displayCol)
    {
        var pos = visual.StartOffset;
        var width = 0;
        while (pos < visual.StartOffset + visual.Length && width < displayCol)
        {
            if (!GraphemeSegmenter.TryNext(lineText, pos, out var next))
            {
                break;
            }

            width += RuneWidth.WidthOfGrapheme(lineText.AsSpan(pos, next - pos));
            pos = next;
        }

        return pos - visual.StartOffset;
    }

    /// <summary>清空文本并重置光标（提交语义 — 同步清空 undo 栈与粘贴登记簿，对齐基准提交后 clearBuffer）。</summary>
    public void Clear()
    {
        BeginEditText();
        _text.Clear();
        CursorCol = 0;
        _undoStack.Clear();
        _pasteTracker.Clear();
        _hasAppliedTruncation = false;
    }

    /// <summary>当前粘贴登记快照（DSG045 — 提交入史携带：Clear 前由调用方取）。</summary>
    public IReadOnlyDictionary<int, string> PastedSnapshot => _pasteTracker.Snapshot;

    /// <summary>全量替换文本 + 注入历史粘贴登记（DSG045 — 历史导航恢复回放：
    /// 文本与登记同步恢复，提交时 ExpandedText 用恢复后登记展开回原文；pasted=null 等价普通 Replace）。</summary>
    public void ReplaceWithPasted(string text, IReadOnlyDictionary<int, string>? pasted, bool cursorToStart = false)
    {
        PushUndoSnapshot();
        BeginEditText();
        _text.Clear();
        _text.Append(text);
        CursorCol = cursorToStart ? 0 : text.Length;
        _pasteTracker.LoadPasted(pasted);
        MaybeTruncateWholeInput();
    }

    /// <summary>全量替换文本（历史导航/补全接受用）— cursorToStart=true 光标置行首（基准历史导航语义），否则置末尾。</summary>
    public void Replace(string text, bool cursorToStart = false)
    {
        PushUndoSnapshot();
        BeginEditText();
        _text.Clear();
        _text.Append(text);
        CursorCol = cursorToStart ? 0 : text.Length;
        MaybeTruncateWholeInput();
    }

    /// <summary>全量替换文本并指定光标位置（S10 接线 — @ 文件补全替换写回：token 段替换后光标置
    /// 替换段末尾而非全文末尾，中部替换不跳尾）；cursorCol 钳制到 [0, text.Length]。</summary>
    public void ReplaceAt(string text, int cursorCol)
    {
        PushUndoSnapshot();
        BeginEditText();
        _text.Clear();
        _text.Append(text);
        CursorCol = Math.Clamp(cursorCol, 0, text.Length);
    }
}
