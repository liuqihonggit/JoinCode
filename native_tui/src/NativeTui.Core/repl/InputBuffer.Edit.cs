namespace NativeTui.Core.Repl;

public sealed partial class InputBuffer {

    /// <summary>光标程序化定位（TASK066 板块 E 连线 E3 — 基准 textInput.setOffset，
    /// useVimInput.ts:74/90 switchToNormalMode/switchToInsertMode 的光标落位通道）：
    /// 钳制到 [0, Text.Length]；不压 undo 快照（纯移动无文本变更 — 对齐 Left/Right 先例）。</summary>
    public void SetCursor(int offset)
    {
        BeginEditText();
        CursorCol = Math.Clamp(offset, 0, _text.Length);
    }

    /// <summary>
    /// 粘贴入口（bracketed paste 事件到达）— 清洗（去 ANSI/\r 归一/Tab 展开）后判定折叠：
    /// 超阈值登记为 [Pasted text #N +M lines] 引用插入，否则原文直插；显示折叠形态，提交取 ExpandedText。
    /// </summary>
    public void Paste(string rawText, int? maxVisibleLines = null)
    {
        // DSG045 批2 — 快照须捕获粘贴前登记（登记动作先于 InsertText 的 Push 会污染快照）；
        // 先显式压栈（同 Text 去重使 InsertText 内的 Push 合并，栈内快照登记=粘贴前状态）
        PushUndoSnapshot();
        InsertText(_pasteTracker.RegisterPaste(rawText, maxVisibleLines));
        MaybeTruncateWholeInput();
    }

    /// <summary>whole-input 截断检查（对齐基准 useMaybeTruncateInput）— 超 TruncationThreshold 时
    /// 留前/后 500 字符 + 中段折叠为 [...Truncated text #N]，每轮只应用一次（_hasAppliedTruncation 标记，
    /// Clear 重置）。接线点：Paste/Replace/ReplaceWithPasted 末尾。</summary>
    private void MaybeTruncateWholeInput()
    {
        if (_hasAppliedTruncation || _text.Length <= PastedContentTracker.TruncationThreshold)
        {
            return;
        }

        var truncated = _pasteTracker.TruncateIfTooLong(_text.ToString());
        _text.Clear();
        _text.Append(truncated);
        CursorCol = Math.Clamp(CursorCol, 0, _text.Length);
        _hasAppliedTruncation = true;
    }

    /// <summary>词左移（Alt+B / Ctrl+Left）— 跳到前一词首：越过非词字符到词首；CJK 单字成词。</summary>
    public void WordLeft()
    {
        BeginEditText();
        CursorCol = PrevWordStart(CursorCol);
    }

    /// <summary>词右移（Alt+F / Ctrl+Right）— 跳到下一个词首：词内跳过本词剩余部分再越过非词字符；CJK 单字成词。</summary>
    public void WordRight()
    {
        BeginEditText();
        CursorCol = NextWordStart(CursorCol);
    }

    /// <summary>剪切到当前逻辑行行首（Ctrl+U）— 删除光标前行内文本，prepend 入 kill ring（单行 = 全文行首）。</summary>
    public void KillToLineStart()
    {
        var lineStart = LineStartOffset(CursorLineIndex);
        var killed = _text.ToString(lineStart, CursorCol - lineStart);
        if (killed.Length == 0)
        {
            return;
        }

        PushUndoSnapshot();
        _text.Remove(lineStart, CursorCol - lineStart);
        CursorCol = lineStart;
        KillRing.Push(killed, prepend: true);
    }

    /// <summary>剪切到当前逻辑行行尾（Ctrl+K）— 删除光标后行内文本（不含换行符），append 入 kill ring（单行 = 全文行尾）。</summary>
    public void KillToLineEnd()
    {
        var line = CursorLineIndex;
        var lineEnd = LineStartOffset(line) + LineLength(line);
        var killed = _text.ToString(CursorCol, lineEnd - CursorCol);
        if (killed.Length == 0)
        {
            return;
        }

        PushUndoSnapshot();
        _text.Remove(CursorCol, killed.Length);
        KillRing.Push(killed, prepend: false);
    }

    /// <summary>剪切光标前一个词（Ctrl+W / Alt+Backspace）— 词内剪到词首，prepend 入 kill ring。</summary>
    public void KillWordBefore()
    {
        var target = PrevWordStart(CursorCol);
        var killed = _text.ToString(target, CursorCol - target);
        if (killed.Length == 0)
        {
            return;
        }

        PushUndoSnapshot();
        _text.Remove(target, CursorCol - target);
        CursorCol = target;
        KillRing.Push(killed, prepend: true);
    }

    /// <summary>删除光标后一个词（Alt+D）— 不进 kill ring（对齐基准 deleteWordBefore 直删语义）。</summary>
    public void KillWordAfter()
    {
        BeginEditText();
        var target = NextWordStart(CursorCol);
        if (target == CursorCol)
        {
            return;
        }

        PushUndoSnapshot();
        _text.Remove(CursorCol, target - CursorCol);
    }

    /// <summary>yank（Ctrl+Y）— 在光标处插入 kill ring 头条；空环无操作。</summary>
    public void Yank()
    {
        KillRing.ResetKillAccumulation();
        var text = KillRing.Last;
        if (text.Length == 0)
        {
            return;
        }

        PushUndoSnapshot();
        var start = CursorCol;
        _text.Insert(CursorCol, text);
        CursorCol += text.Length;
        KillRing.RecordYank(start, text.Length);
    }

    /// <summary>yank-pop（Alt+Y）— 上次 yank 区域替换为环中下一条；无链可弹返回 false。</summary>
    public bool YankPop()
    {
        if (!KillRing.TryYankPop(out var text, out var start, out var length))
        {
            return false;
        }

        PushUndoSnapshot();
        _text.Remove(start, length);
        _text.Insert(start, text);
        CursorCol = start + text.Length;
        KillRing.UpdateYankLength(text.Length);
        return true;
    }

    /// <summary>undo（ctrl+_/ctrl+shift+-）— 防抖分组回退（8.20 — 基准 useInputBuffer 防抖
    /// 快照形态：弹出当前组全部快照恢复组前文本与光标）；栈空返回 false。
    /// TASK407 — 开启撤销重做时先记录当前状态到重做栈，并按开关恢复附件快照。</summary>
    public bool Undo()
    {
        if (_undoStack.Count == 0)
        {
            return false;
        }

        var group = _undoStack[^1].GroupBucket;
        UndoSnapshot? restore = null;
        while (_undoStack.Count > 0 && _undoStack[^1].GroupBucket == group)
        {
            restore = _undoStack[^1];
            _undoStack.RemoveAt(_undoStack.Count - 1);
        }

        if (restore is not { } snapshot)
        {
            return false;
        }

        if (_undoRedoEnabled)
        {
            PushRedoSnapshot(CaptureSnapshot(groupBucket: 0));
        }

        ApplyUndoSnapshot(snapshot);
        return true;
    }

    /// <summary>
    /// redo（TASK407 — Ctrl+Shift+Z / Vim Ctrl+R）— 重做最近一次 undo；栈空或未开启返回 false。
    /// 重做前把当前状态压回 undo 栈（强制新组），使连续 undo/redo 可来回切换。
    /// </summary>
    /// <returns>是否发生重做。</returns>
    public bool Redo()
    {
        if (!_undoRedoEnabled || _redoStack.Count == 0)
        {
            return false;
        }

        var snapshot = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        _forceNewUndoGroup = true;
        PushUndoSnapshotCore(clearRedo: false);
        ApplyUndoSnapshot(snapshot);
        return true;
    }

    /// <summary>清空 undo/redo 栈（不动画布 — 提交后由 Clear 联动，外部补收口用）。</summary>
    public void ClearUndo()
    {
        _undoStack.Clear();
        _redoStack.Clear();
    }

    /// <summary>拍摄当前编辑状态快照（undo 转 redo 用）。</summary>
    private UndoSnapshot CaptureSnapshot(long groupBucket) =>
        new(Text, CursorCol, groupBucket, _pasteTracker.Snapshot, CaptureAttachmentState());

    /// <summary>附件快照采集（仅总开关 + 附件子开关开启且注入委托时）。</summary>
    private AttachmentListState? CaptureAttachmentState() =>
        _undoRedoEnabled && _undoRestoreAttachments && _captureAttachments is not null
            ? _captureAttachments()
            : null;

    /// <summary>压入重做栈（容量与 undo 栈一致，超容量淘汰最旧）。</summary>
    private void PushRedoSnapshot(UndoSnapshot snapshot)
    {
        _redoStack.Add(snapshot);
        if (_redoStack.Count > UndoCapacity)
        {
            _redoStack.RemoveAt(0);
        }
    }

    /// <summary>应用历史快照（文本/光标/粘贴登记/可选附件快照恢复）。</summary>
    private void ApplyUndoSnapshot(UndoSnapshot snapshot)
    {
        BeginEditText();
        _text.Clear();
        _text.Append(snapshot.Text);
        CursorCol = Math.Min(snapshot.CursorCol, snapshot.Text.Length);
        _pasteTracker.LoadPasted(snapshot.PastedContents);
        if (_undoRestoreAttachments && snapshot.Attachments is { } attachments && _restoreAttachments is not null)
        {
            _restoreAttachments(attachments);
        }
    }

    /// <summary>打断 kill 累积链（对齐基准非 kill 键 resetKillAccumulation）。</summary>
    public void ResetKillAccumulation() => KillRing.ResetKillAccumulation();

    /// <summary>打断 yank 链（对齐基准非 yank 键 resetYankState）。</summary>
    public void ResetYankState() => KillRing.ResetYankState();

    /// <summary>光标所在行索引（0 起；偏移钳制到 [0, 文本长度]）。</summary>
    public int LineOf(int offset)
    {
        var clamped = Math.Clamp(offset, 0, _text.Length);
        var line = 0;
        for (var i = 0; i < clamped; i++)
        {
            if (_text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    /// <summary>偏移在所在行内的列（0 起；偏移钳制到 [0, 文本长度]）。</summary>
    public int ColumnOf(int offset)
    {
        var clamped = Math.Clamp(offset, 0, _text.Length);
        var column = 0;
        for (var i = 0; i < clamped; i++)
        {
            if (_text[i] == '\n')
            {
                column = 0;
            }
            else
            {
                column++;
            }
        }

        return column;
    }

    /// <summary>指定逻辑行行首的文本偏移（行索引钳制到 [0, LineCount-1]）。</summary>
    public int LineStartOffset(int lineIndex)
    {
        var clamped = Math.Clamp(lineIndex, 0, LineCount - 1);
        var offset = 0;
        var line = 0;
        while (line < clamped)
        {
            if (_text[offset] == '\n')
            {
                line++;
            }

            offset++;
        }

        return offset;
    }

    /// <summary>指定逻辑行的文本（不含换行符；行索引钳制）。</summary>
    public string LineText(int lineIndex)
    {
        var start = LineStartOffset(lineIndex);
        var length = LineLength(Math.Clamp(lineIndex, 0, LineCount - 1));
        return _text.ToString(start, length);
    }

    /// <summary>指定逻辑行长度（不含换行符；行索引钳制）。</summary>
    internal int LineLength(int lineIndex)
    {
        var start = LineStartOffset(lineIndex);
        var length = 0;
        for (var i = start; i < _text.Length && _text[i] != '\n'; i++)
        {
            length++;
        }

        return length;
    }

    /// <summary>在光标处插入文本（粘贴/折叠引用/完整代理对统一入口）— 空文本无操作。</summary>
    public void InsertText(string text)
    {
        BeginEditText();
        if (text.Length == 0)
        {
            return;
        }

        PushUndoSnapshot();
        _text.Insert(CursorCol, text);
        CursorCol += text.Length;
    }

    /// <summary>undo 快照 — 编辑前文本与光标 + 防抖分组桶（8.20 — 基准 useInputBuffer
    /// debounceMs=1000：1s 内连续编辑归同组，Undo 一次回退整组）+ 粘贴登记快照
    ///（DSG045 批2 — 基准 useInputBuffer 快照含 pastedContents：undo 回退登记同步回退）
    /// + 可选图片附件列表快照（TASK407 — 撤销/重做恢复附件）。</summary>
    private readonly record struct UndoSnapshot(
        string Text,
        int CursorCol,
        long GroupBucket,
        IReadOnlyDictionary<int, string> PastedContents,
        AttachmentListState? Attachments = null);

    /// <summary>undo 防抖分组窗口（ms — 基准 useInputBuffer debounceMs）。</summary>
    private static readonly long UndoDebounceMs = TuiParams.GetLong("InputBuffer.UndoDebounceMs"); // yaml默认 1000

    /// <summary>undo 时钟源（internal — 测试注入可控时间戳；默认墙钟）。</summary>
    internal Func<long> UndoClock { get; set; } = static () => Environment.TickCount64;

    /// <summary>vim 编辑强制开新 undo 组（E3 — vim u 撤单步编辑语义：vim 引擎的文本替换
    /// 与此前打字组强制断开，undo 一次只撤 vim 步骤；时间窗合并不再吞并）。</summary>
    internal void ForceNewUndoGroup() => _forceNewUndoGroup = true;

    /// <summary>强制断组标志（ForceNewUndoGroup 置位 — 下一个快照开新桶后复位）。</summary>
    private bool _forceNewUndoGroup;

    private void PushUndoSnapshot() => PushUndoSnapshotCore(clearRedo: true);

    private void PushUndoSnapshotCore(bool clearRedo, bool forcePush = false)
    {
        var text = Text;
        if (!forcePush && _undoStack.Count > 0 && _undoStack[^1].Text == text)
        {
            return;
        }

        var bucket = UndoClock() / UndoDebounceMs;
        // 组断点：新桶或距上一快照 > 1 个桶（中途暂停后恢复编辑开新组）；
        // E3 — vim 强制断组（ForceNewUndoGroup：无条件开新桶，覆盖时间窗合并）
        if (_undoStack.Count > 0 && (_forceNewUndoGroup || bucket - _undoStack[^1].GroupBucket > 1))
        {
            bucket = _undoStack[^1].GroupBucket + 1;
        }

        _forceNewUndoGroup = false;

        _undoStack.Add(new UndoSnapshot(text, CursorCol, bucket, _pasteTracker.Snapshot, CaptureAttachmentState()));
        if (_undoStack.Count > UndoCapacity)
        {
            _undoStack.RemoveAt(0);
        }

        if (clearRedo)
        {
            _redoStack.Clear();
        }
    }

    /// <summary>普通编辑前奏 — 打断 kill/yank 两条链（kill/yank 方法自身不走这里）。</summary>
    private void BeginEditText()
    {
        KillRing.ResetKillAccumulation();
        KillRing.ResetYankState();
    }

    /// <summary>词字符判定 — 字母/数字（对齐 Intl.Segmenter word-like 近似）。</summary>
    /// <summary>词字符判定（8.14 — 基准 Intl.Segmenter word 粒度近似）：字母数字 +
    /// 下划线/连字符/撇号（snake_case/kebab-case/don't 整词 — IDE 惯例并词）。</summary>
    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or '\'';

    /// <summary>CJK 宽词字符 — 单字自成一词（对齐 Intl.Segmenter 对 CJK 的逐字切分）。</summary>
    private static bool IsWideWordChar(char c) =>
        char.IsLetterOrDigit(c) && RuneWidth.Of(new Rune(c)) == 2;

    /// <summary>prevWord 起点 — 光标前最近的词首（跳过非词；词内回到词首；CJK 前一宽字即词首）。</summary>
    private int PrevWordStart(int from)
    {
        var pos = from;
        while (pos > 0 && !IsWordChar(_text[pos - 1]))
        {
            pos--;
        }

        if (pos > 0 && IsWideWordChar(_text[pos - 1]))
        {
            return pos - 1;
        }

        while (pos > 0 && IsWordChar(_text[pos - 1]))
        {
            pos--;
        }

        return pos;
    }

    /// <summary>nextWord 起点 — 光标后最近的词首（越过本词剩余部分与非词字符；CJK 宽字单字成词，下一宽字即词首）。</summary>
    private int NextWordStart(int from)
    {
        var pos = from;
        if (pos < _text.Length && IsWordChar(_text[pos]))
        {
            if (IsWideWordChar(_text[pos]))
            {
                return pos + 1;
            }

            while (pos < _text.Length && IsWordChar(_text[pos]))
            {
                pos++;
            }
        }

        while (pos < _text.Length && !IsWordChar(_text[pos]))
        {
            pos++;
        }

        return pos;
    }
}
