namespace NativeTui.Core.Repl;

/// <summary>transcript 视觉选区类型（Vim 语义：v 字符选、V 行选）。</summary>
public enum TranscriptSelectionKind {
    /// <summary>无选区。</summary>
    None,
    /// <summary>字符选区（包含首尾锚点字符）。</summary>
    Character,
    /// <summary>行选区（整行包含换行）。</summary>
    Line,
}

/// <summary>transcript 快照中的字符位置（行号/行内字符下标，0-based）。</summary>
public readonly record struct TranscriptTextPos(int Line, int Column) : IComparable<TranscriptTextPos> {
    /// <inheritdoc />
    public int CompareTo(TranscriptTextPos other) {
        var byLine = Line.CompareTo(other.Line);
        return byLine != 0 ? byLine : Column.CompareTo(other.Column);
    }

    /// <summary>按字符序比较（0-based 行列）。</summary>
    public static bool operator <(TranscriptTextPos left, TranscriptTextPos right) => left.CompareTo(right) < 0;
    /// <summary>按字符序比较。</summary>
    public static bool operator <=(TranscriptTextPos left, TranscriptTextPos right) => left.CompareTo(right) <= 0;
    /// <summary>按字符序比较。</summary>
    public static bool operator >(TranscriptTextPos left, TranscriptTextPos right) => left.CompareTo(right) > 0;
    /// <summary>按字符序比较。</summary>
    public static bool operator >=(TranscriptTextPos left, TranscriptTextPos right) => left.CompareTo(right) >= 0;
}

/// <summary>transcript 选择模式单键处理结果。</summary>
/// <param name="Consumed">是否消费该按键。</param>
/// <param name="YankedText">本次复制文本（null = 未复制）。</param>
/// <param name="Status">给 footer 的状态提示（可空）。</param>
/// <param name="CaretMoved">光标是否移动（宿主据此确保光标可见）。</param>
/// <param name="ExitSelectMode">是否退出选择模式。</param>
public sealed record TranscriptSelectOutcome(
    bool Consumed,
    string? YankedText = null,
    string? Status = null,
    bool CaretMoved = false,
    bool ExitSelectMode = false);

/// <summary>
/// transcript 选择模式纯逻辑状态机（TASK407 — 对齐 Codex 0.179 transcript select mode）：
/// Ctrl+X [ 进入；hjkl/方向键移动；v/V 字符/行选区；y 配合选区或 motion（yy/yw/ye/yb/yl/yh/y0/y$/yj/yk/yG）yank，
/// Y 按整行复制；Esc 取消选区/退出，q 退出选择模式。
/// </summary>
public sealed class TranscriptSelection {
    private enum PendingState { None, Yank, GotoG, YankGotoG }

    private PendingState _pending;

    /// <summary>当前是否处于 transcript 选择模式。</summary>
    public bool IsSelectModeActive { get; private set; }

    /// <summary>当前选区类型。</summary>
    public TranscriptSelectionKind Kind { get; private set; }

    /// <summary>选区锚点（无选区为 null）。</summary>
    public TranscriptTextPos? Anchor { get; private set; }

    /// <summary>当前光标位置。</summary>
    public TranscriptTextPos Caret { get; private set; }

    /// <summary>是否存在活动选区。</summary>
    public bool HasSelection => Kind != TranscriptSelectionKind.None && Anchor is not null;

    /// <summary>是否有待完成的 yank/g 组合键。</summary>
    public bool HasPending => _pending != PendingState.None;

    /// <summary>是否正在等待 yank 动作（渲染 footer 提示用）。</summary>
    public bool PendingYank => _pending is PendingState.Yank or PendingState.YankGotoG;

    /// <summary>最近一次操作状态（footer 展示）。</summary>
    public string? LastStatus { get; private set; }

    /// <summary>进入选择模式并把光标放在当前可见首行行首。</summary>
    public void Enter(IReadOnlyList<string> lines, int visibleTopLine) {
        IsSelectModeActive = true;
        _pending = PendingState.None;
        Kind = TranscriptSelectionKind.None;
        Anchor = null;
        LastStatus = null;
        var line = lines.Count == 0 ? 0 : Math.Clamp(visibleTopLine, 0, lines.Count - 1);
        Caret = new TranscriptTextPos(line, 0);
    }

    /// <summary>退出选择模式并清理选区/待定操作。</summary>
    public void Exit() {
        IsSelectModeActive = false;
        _pending = PendingState.None;
        Kind = TranscriptSelectionKind.None;
        Anchor = null;
        LastStatus = null;
    }

    /// <summary>折行/快照变更后重置选区与光标到可见首行（保持选择模式激活态不变）。</summary>
    public void ResetForRewrap() {
        _pending = PendingState.None;
        Kind = TranscriptSelectionKind.None;
        Anchor = null;
        LastStatus = null;
        Caret = new TranscriptTextPos(0, 0);
    }

    /// <summary>重折后把光标重新锚定到可见首行行首（保持选择模式激活）。</summary>
    public void Reanchor(int visibleTopLine) {
        Caret = new TranscriptTextPos(Math.Max(0, visibleTopLine), 0);
    }

    /// <summary>处理按键 — 非选择模式或未启用时返回 Consumed=false。</summary>
    public TranscriptSelectOutcome HandleKey(KeyPress key, IReadOnlyList<string> lines, bool canYank) {
        if (!IsSelectModeActive) {
            return new TranscriptSelectOutcome(false);
        }

        // transcript 模态切换/全局复制键必须穿透回宿主。
        if (key.Ctrl && key.Kind == KeyKind.Char && key.Input is "o" or "c") {
            return new TranscriptSelectOutcome(false);
        }

        if (lines.Count == 0) {
            return new TranscriptSelectOutcome(true);
        }

        if (key.Kind == KeyKind.Char && !key.Ctrl && !key.Meta && key.Input.Length > 1 && IsPlainRun(key.Input)) {
            var yanked = (string?)null;
            string? status = null;
            var moved = false;
            var exit = false;
            foreach (var c in key.Input) {
                var step = HandleSingle(new KeyPress(KeyKind.Char, c.ToString(), Shift: c is >= 'A' and <= 'Z'), lines, canYank);
                if (step.YankedText is not null) yanked = step.YankedText;
                if (step.Status is not null) status = step.Status;
                moved |= step.CaretMoved;
                if (step.ExitSelectMode) { exit = true; break; }
            }
            if (status is not null) LastStatus = status;
            return new TranscriptSelectOutcome(true, yanked, status, moved, exit);
        }

        var result = HandleSingle(key, lines, canYank);
        if (result.Status is not null) LastStatus = result.Status;
        return result;
    }

    private TranscriptSelectOutcome HandleSingle(KeyPress key, IReadOnlyList<string> lines, bool canYank) {
        // 待定组合键优先处理。
        if (_pending != PendingState.None) {
            return HandlePending(key, lines, canYank);
        }

        if (key.Kind == KeyKind.Escape) {
            if (HasSelection) {
                ClearSelection();
                return new TranscriptSelectOutcome(true, Status: "已取消选区");
            }
            Exit();
            return new TranscriptSelectOutcome(true, ExitSelectMode: true);
        }

        if (IsPlainChar(key, out var c)) {
            switch (c) {
                case 'q':
                    Exit();
                    return new TranscriptSelectOutcome(true, ExitSelectMode: true);
                case 'v':
                    return ToggleVisual(TranscriptSelectionKind.Character);
                case 'V':
                    return ToggleVisual(TranscriptSelectionKind.Line);
                case 'y':
                    if (HasSelection) {
                        return CopySelected(lines, canYank, linewise: false);
                    }
                    _pending = PendingState.Yank;
                    LastStatus = "等待 y 动作：y 当前行 · w/e/b/0/$/j/k/G · Esc 取消";
                    return new TranscriptSelectOutcome(true);
                case 'Y':
                    if (HasSelection) {
                        return CopySelected(lines, canYank, linewise: true);
                    }
                    return CopyLineRange(lines, Caret.Line, Caret.Line, canYank);
                case 'g':
                    _pending = PendingState.GotoG;
                    return new TranscriptSelectOutcome(true);
            }
        }

        // 选区/光标移动。
        if (TryResolveMotion(key, lines, out var target)) {
            Caret = target;
            return new TranscriptSelectOutcome(true, CaretMoved: true);
        }

        return new TranscriptSelectOutcome(true);
    }

    private TranscriptSelectOutcome HandlePending(KeyPress key, IReadOnlyList<string> lines, bool canYank) {
        var pending = _pending;
        _pending = PendingState.None;

        if (key.Kind == KeyKind.Escape) {
            return new TranscriptSelectOutcome(true, Status: "已取消");
        }

        if (pending == PendingState.GotoG) {
            if (IsPlainChar(key, out var gc) && gc == 'g') {
                Caret = Clamp(lines, new TranscriptTextPos(0, 0));
                return new TranscriptSelectOutcome(true, CaretMoved: true);
            }
            return new TranscriptSelectOutcome(true);
        }

        if (pending == PendingState.YankGotoG) {
            if (IsPlainChar(key, out var ygc) && ygc == 'g') {
                return CopyLineRange(lines, 0, Caret.Line, canYank);
            }
            return new TranscriptSelectOutcome(true, Status: "已取消复制");
        }

        // PendingState.Yank
        if (IsPlainChar(key, out var yc)) {
            switch (yc) {
                case 'y':
                case 'Y':
                    return CopyLineRange(lines, Caret.Line, Caret.Line, canYank);
                case 'g':
                    _pending = PendingState.YankGotoG;
                    return new TranscriptSelectOutcome(true);
                case 'j':
                case 'k':
                case 'G': {
                    var targetLine = yc switch {
                        'j' => Math.Min(lines.Count - 1, Caret.Line + 1),
                        'k' => Math.Max(0, Caret.Line - 1),
                        _ => lines.Count - 1,
                    };
                    return CopyLineRange(lines, Caret.Line, targetLine, canYank);
                }
                case 'w':
                case 'b':
                case 'e':
                case '0':
                case '$':
                case '^':
                case 'h':
                case 'l': {
                    if (!TryResolveMotion(new KeyPress(KeyKind.Char, yc.ToString()), lines, out var target)) {
                        return new TranscriptSelectOutcome(true, Status: "已取消复制");
                    }
                    return CopyCharMotion(yc, target, lines, canYank);
                }
            }
        }

        // 选区存在时 y 后接未知键：忽略本次待定动作。
        return new TranscriptSelectOutcome(true, Status: "已取消复制");
    }

    private TranscriptSelectOutcome ToggleVisual(TranscriptSelectionKind kind) {
        if (!HasSelection) {
            Kind = kind;
            Anchor = Caret;
            return new TranscriptSelectOutcome(true, Status: kind == TranscriptSelectionKind.Line ? "-- 行选择 --" : "-- 字符选择 --");
        }

        if (Kind == kind) {
            ClearSelection();
            return new TranscriptSelectOutcome(true, Status: "已取消选区");
        }

        Kind = kind;
        return new TranscriptSelectOutcome(true, Status: kind == TranscriptSelectionKind.Line ? "-- 行选择 --" : "-- 字符选择 --");
    }

    private TranscriptSelectOutcome CopySelected(IReadOnlyList<string> lines, bool canYank, bool linewise) {
        if (Anchor is not { } anchor) {
            return new TranscriptSelectOutcome(true);
        }

        var kind = linewise ? TranscriptSelectionKind.Line : Kind;
        var text = kind == TranscriptSelectionKind.Line
            ? BuildLinewiseText(lines, anchor.Line, Caret.Line)
            : BuildCharwiseText(lines, anchor, Caret);
        ClearSelection();
        if (!canYank) {
            return new TranscriptSelectOutcome(true, Status: "复制已关闭（JCC_TUI_TRANSCRIPT_YANK=0）");
        }
        return new TranscriptSelectOutcome(true, text, DescribeCopy(text));
    }

    private TranscriptSelectOutcome CopyLineRange(IReadOnlyList<string> lines, int lineA, int lineB, bool canYank) {
        if (!canYank) {
            return new TranscriptSelectOutcome(true, Status: "复制已关闭（JCC_TUI_TRANSCRIPT_YANK=0）");
        }
        var text = BuildLinewiseText(lines, lineA, lineB);
        ClearSelection();
        return new TranscriptSelectOutcome(true, text, DescribeCopy(text));
    }

    private TranscriptSelectOutcome CopyCharMotion(char motion, TranscriptTextPos target, IReadOnlyList<string> lines, bool canYank) {
        if (!canYank) {
            return new TranscriptSelectOutcome(true, Status: "复制已关闭（JCC_TUI_TRANSCRIPT_YANK=0）");
        }

        var start = Caret;
        string text;
        switch (motion) {
            case 'w':
                text = target > start ? BuildCharwiseText(lines, start, new TranscriptTextPos(target.Line, Math.Max(0, target.Column - 1))) : string.Empty;
                break;
            case 'b':
                text = target < start ? BuildCharwiseText(lines, target, new TranscriptTextPos(start.Line, Math.Max(0, start.Column - 1))) : string.Empty;
                break;
            case 'e':
            case '$':
                text = BuildCharwiseText(lines, start, target);
                break;
            case '0':
            case '^':
                text = target < start ? BuildCharwiseText(lines, target, new TranscriptTextPos(start.Line, Math.Max(0, start.Column - 1))) : string.Empty;
                break;
            case 'h':
                text = new TranscriptTextPos(target.Line, target.Column) <= start && start.Column > 0
                    ? BuildCharwiseText(lines, new TranscriptTextPos(start.Line, Math.Max(0, start.Column - 1)), new TranscriptTextPos(start.Line, Math.Max(0, start.Column - 1)))
                    : string.Empty;
                break;
            case 'l':
                text = start.Column < LineLength(lines, start.Line)
                    ? BuildCharwiseText(lines, start, start)
                    : string.Empty;
                break;
            default:
                text = string.Empty;
                break;
        }

        ClearSelection();
        return new TranscriptSelectOutcome(true, text, DescribeCopy(text));
    }

    private static string DescribeCopy(string text) {
        if (string.IsNullOrEmpty(text)) {
            return "已复制 0 字符";
        }
        var lines = text.Count(c => c == '\n') + (text.EndsWith('\n') ? 0 : 1);
        var chars = text.Count(c => c != '\n');
        return lines > 1 || text.EndsWith('\n') ? $"已复制 {lines} 行" : $"已复制 {chars} 字符";
    }

    private void ClearSelection() {
        Kind = TranscriptSelectionKind.None;
        Anchor = null;
    }

    private bool TryResolveMotion(KeyPress key, IReadOnlyList<string> lines, out TranscriptTextPos target) {
        switch (key.Kind) {
            case KeyKind.LeftArrow: target = MoveLeft(lines, Caret); return true;
            case KeyKind.RightArrow: target = MoveRight(lines, Caret); return true;
            case KeyKind.UpArrow: target = MoveVertical(lines, Caret, -1); return true;
            case KeyKind.DownArrow: target = MoveVertical(lines, Caret, 1); return true;
            case KeyKind.Home: target = new TranscriptTextPos(Caret.Line, 0); return true;
            case KeyKind.End: target = new TranscriptTextPos(Caret.Line, Math.Max(0, LineLength(lines, Caret.Line) - 1)); return true;
        }

        if (!IsPlainChar(key, out var c)) {
            target = Caret;
            return false;
        }

        switch (c) {
            case 'h': target = MoveLeft(lines, Caret); return true;
            case 'l': target = MoveRight(lines, Caret); return true;
            case 'k': target = MoveVertical(lines, Caret, -1); return true;
            case 'j': target = MoveVertical(lines, Caret, 1); return true;
            case '0': target = new TranscriptTextPos(Caret.Line, 0); return true;
            case '$': target = new TranscriptTextPos(Caret.Line, Math.Max(0, LineLength(lines, Caret.Line) - 1)); return true;
            case '^': target = new TranscriptTextPos(Caret.Line, FirstNonSpace(lines[Caret.Line])); return true;
            case 'w': target = MoveWordForward(lines, Caret); return true;
            case 'b': target = MoveWordBackward(lines, Caret); return true;
            case 'e': target = MoveWordEnd(lines, Caret); return true;
            case 'G': target = new TranscriptTextPos(lines.Count - 1, 0); return true;
            default:
                target = Caret;
                return false;
        }
    }

    private static TranscriptTextPos MoveLeft(IReadOnlyList<string> lines, TranscriptTextPos pos) {
        if (pos.Column > 0) return new TranscriptTextPos(pos.Line, pos.Column - 1);
        if (pos.Line > 0) return new TranscriptTextPos(pos.Line - 1, Math.Max(0, LineLength(lines, pos.Line - 1) - 1));
        return pos;
    }

    private static TranscriptTextPos MoveRight(IReadOnlyList<string> lines, TranscriptTextPos pos) {
        var len = LineLength(lines, pos.Line);
        if (pos.Column + 1 < len) return new TranscriptTextPos(pos.Line, pos.Column + 1);
        if (pos.Line + 1 < lines.Count) return new TranscriptTextPos(pos.Line + 1, 0);
        return new TranscriptTextPos(pos.Line, Math.Max(0, len - 1));
    }

    private static TranscriptTextPos MoveVertical(IReadOnlyList<string> lines, TranscriptTextPos pos, int delta) {
        var line = Math.Clamp(pos.Line + delta, 0, lines.Count - 1);
        var col = Math.Clamp(pos.Column, 0, Math.Max(0, LineLength(lines, line) - 1));
        return new TranscriptTextPos(line, col);
    }

    private static TranscriptTextPos MoveWordForward(IReadOnlyList<string> lines, TranscriptTextPos pos) {
        var line = pos.Line;
        var col = pos.Column;
        var text = lines[line];
        if (col < text.Length && !char.IsWhiteSpace(text[col])) {
            var cls = WordClass(text[col]);
            while (col < text.Length && !char.IsWhiteSpace(text[col]) && WordClass(text[col]) == cls) col++;
        }
        while (true) {
            while (col < text.Length && char.IsWhiteSpace(text[col])) col++;
            if (col < text.Length) return new TranscriptTextPos(line, col);
            if (line + 1 >= lines.Count) return new TranscriptTextPos(line, Math.Max(0, text.Length - 1));
            line++;
            text = lines[line];
            col = 0;
            if (text.Length == 0) continue;
        }
    }

    private static TranscriptTextPos MoveWordBackward(IReadOnlyList<string> lines, TranscriptTextPos pos) {
        var line = pos.Line;
        var col = pos.Column;
        while (true) {
            var text = lines[line];
            if (col > 0) {
                col--;
                if (!char.IsWhiteSpace(text[col])) {
                    var cls = WordClass(text[col]);
                    while (col > 0 && !char.IsWhiteSpace(text[col - 1]) && WordClass(text[col - 1]) == cls) col--;
                    return new TranscriptTextPos(line, col);
                }
            } else if (line > 0) {
                line--;
                col = lines[line].Length;
                continue;
            } else {
                return new TranscriptTextPos(0, 0);
            }

            // 跳过当前位置之前跨行的空白
            while (line > 0 && col == 0) {
                line--;
                col = lines[line].Length;
                if (col > 0) break;
            }
            if (line == 0 && col == 0) return new TranscriptTextPos(0, 0);
        }
    }

    private static TranscriptTextPos MoveWordEnd(IReadOnlyList<string> lines, TranscriptTextPos pos) {
        var line = pos.Line;
        var col = pos.Column;
        var text = lines[line];
        // 若已在词尾，先前进一格进入下一词。
        if (col >= text.Length - 1 || char.IsWhiteSpace(text[col + 1]) || WordClass(text[col + 1]) != (col < text.Length && !char.IsWhiteSpace(text[col]) ? WordClass(text[col]) : '\0')) {
            col++;
        }
        while (true) {
            if (line >= lines.Count) return new TranscriptTextPos(lines.Count - 1, Math.Max(0, LineLength(lines, lines.Count - 1) - 1));
            text = lines[line];
            if (col >= text.Length) {
                if (line + 1 >= lines.Count) return new TranscriptTextPos(line, Math.Max(0, text.Length - 1));
                line++;
                col = 0;
                continue;
            }
            if (char.IsWhiteSpace(text[col])) { col++; continue; }
            var cls = WordClass(text[col]);
            while (col + 1 < text.Length && !char.IsWhiteSpace(text[col + 1]) && WordClass(text[col + 1]) == cls) col++;
            return new TranscriptTextPos(line, col);
        }
    }

    private static int FirstNonSpace(string text) {
        for (var i = 0; i < text.Length; i++) {
            if (!char.IsWhiteSpace(text[i])) return i;
        }
        return 0;
    }

    private static char WordClass(char c) => char.IsLetterOrDigit(c) || c == '_' ? 'w' : 'p';

    private static int LineLength(IReadOnlyList<string> lines, int line)
        => line >= 0 && line < lines.Count ? lines[line].Length : 0;

    private static TranscriptTextPos Clamp(IReadOnlyList<string> lines, TranscriptTextPos pos) {
        if (lines.Count == 0) return new TranscriptTextPos(0, 0);
        var line = Math.Clamp(pos.Line, 0, lines.Count - 1);
        return new TranscriptTextPos(line, Math.Clamp(pos.Column, 0, Math.Max(0, LineLength(lines, line) - 1)));
    }

    private static string BuildLinewiseText(IReadOnlyList<string> lines, int lineA, int lineB) {
        var start = Math.Clamp(Math.Min(lineA, lineB), 0, lines.Count - 1);
        var end = Math.Clamp(Math.Max(lineA, lineB), 0, lines.Count - 1);
        var builder = new System.Text.StringBuilder();
        for (var line = start; line <= end; line++) {
            builder.Append(lines[line]).Append('\n');
        }
        return builder.ToString();
    }

    private static string BuildCharwiseText(IReadOnlyList<string> lines, TranscriptTextPos a, TranscriptTextPos b) {
        if (a > b) (a, b) = (b, a);
        if (a.Line == b.Line) {
            var text = lines[a.Line];
            var start = Math.Clamp(a.Column, 0, text.Length);
            var end = Math.Clamp(b.Column + 1, start, text.Length);
            return text[start..end];
        }

        var builder = new System.Text.StringBuilder();
        var first = lines[a.Line];
        builder.Append(first, Math.Clamp(a.Column, 0, first.Length), first.Length - Math.Clamp(a.Column, 0, first.Length));
        for (var line = a.Line + 1; line < b.Line; line++) {
            builder.Append('\n').Append(lines[line]);
        }
        builder.Append('\n');
        var last = lines[b.Line];
        builder.Append(last, 0, Math.Clamp(b.Column + 1, 0, last.Length));
        return builder.ToString();
    }

    /// <summary>某行当前字符选区范围（起始列含、结束列不含）；无选中返回 null。</summary>
    public (int Start, int EndExclusive)? GetCharSelectionOnLine(int lineIndex, int lineLength) {
        if (!HasSelection || Kind != TranscriptSelectionKind.Character || Anchor is not { } anchor) {
            return null;
        }
        var a = anchor <= Caret ? anchor : Caret;
        var b = anchor <= Caret ? Caret : anchor;
        if (lineIndex < a.Line || lineIndex > b.Line) return null;
        var start = lineIndex == a.Line ? a.Column : 0;
        var end = lineIndex == b.Line ? b.Column + 1 : lineLength;
        start = Math.Clamp(start, 0, lineLength);
        end = Math.Clamp(end, start, lineLength);
        return (start, end);
    }

    /// <summary>某行是否被行选区整行选中。</summary>
    public bool IsLineSelected(int lineIndex) {
        if (!HasSelection || Kind != TranscriptSelectionKind.Line || Anchor is not { } anchor) {
            return false;
        }
        var start = Math.Min(anchor.Line, Caret.Line);
        var end = Math.Max(anchor.Line, Caret.Line);
        return lineIndex >= start && lineIndex <= end;
    }

    private static bool IsPlainChar(KeyPress key, out char c) {
        if (key.Kind == KeyKind.Char && !key.Ctrl && !key.Meta && key.Input.Length == 1) {
            c = key.Input[0];
            return true;
        }
        c = '\0';
        return false;
    }

    private static bool IsPlainRun(string input) {
        foreach (var c in input) {
            if (char.IsControl(c)) return false;
        }
        return true;
    }
}
