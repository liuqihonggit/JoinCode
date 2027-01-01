namespace NativeTui.Core.Repl.Vim;

public sealed partial class VimEngine {
    /// <summary>
    /// operator 态共用的输入入口 — 基准 transitions.ts:206-242 handleOperatorInput：
    /// i/a 进 text-object 前缀态；f/F/t/T 进 operatorFind；简单 motion/G/g 直接执行或进 operatorG。
    /// </summary>
    private (VimCommand? Next, bool Executed) HandleOperatorInput(
        VimOperator op,
        int count,
        string input,
        List<VimEffect> effects)
    {
        if (input is "i" or "a")
        {
            return (VimCommand.OfOperatorTextObj(op, count, ParseScope(input)), false);
        }

        if (TryFindKey(input, out var findKind))
        {
            return (VimCommand.OfOperatorFind(op, count, findKind), false);
        }

        if (input.Length == 1 && VimMotions.TryResolveSimpleKey(input[0], out var motion))
        {
            ExecuteOperatorMotion(op, motion, count, effects);
            return (null, true);
        }

        if (input == "G")
        {
            ExecuteOperatorG(op, count, effects);
            return (null, true);
        }

        if (input == "g")
        {
            return (VimCommand.OfOperatorG(op, count), false);
        }

        return (null, false);
    }

    /// <summary>
    /// dot-repeat 重放 — 基准 useVimInput.ts:109-173 replayLastChange：
    /// insert 整段重插；其余分发到对应算子（replay 会话不回写 lastChange — 基准 isReplay 短路）。
    /// </summary>
    private void ReplayLastChange(List<VimEffect> effects)
    {
        if (_lastChange is not { } change)
        {
            return;
        }

        if (change.Kind == VimRecordedChangeKind.Insert)
        {
            if (change.Text.Length > 0)
            {
                var insertSession = NewSession(record: false);
                insertSession.SetText(_text[.._offset] + change.Text + _text[_offset..]);
                insertSession.SetOffset(_offset + change.Text.Length);
                ApplySession(insertSession, effects);
            }

            return;
        }

        var session = NewSession(record: false);
        switch (change.Kind)
        {
            case VimRecordedChangeKind.DeleteChar:
                VimOperators.ExecuteX(session, change.Count);
                break;
            case VimRecordedChangeKind.DeleteBefore:
                VimOperators.ExecuteDeleteBefore(session, change.Count);
                break;
            case VimRecordedChangeKind.ReplaceChar:
                VimOperators.ExecuteReplace(session, change.Char, change.Count);
                break;
            case VimRecordedChangeKind.ToggleCase:
                VimOperators.ExecuteToggleCase(session, change.Count);
                break;
            case VimRecordedChangeKind.Indent:
                VimOperators.ExecuteIndent(session, change.IndentDirection, change.Count);
                break;
            case VimRecordedChangeKind.Join:
                VimOperators.ExecuteJoin(session, change.Count);
                break;
            case VimRecordedChangeKind.OpenLine:
                VimOperators.ExecuteOpenLine(session, change.Below);
                break;
            case VimRecordedChangeKind.Operator:
                VimOperators.ExecuteOperatorMotion(session, change.Op, change.Motion, change.Count);
                break;
            case VimRecordedChangeKind.OperatorFind:
                VimOperators.ExecuteOperatorFind(session, change.Op, change.Find, change.Char, change.Count);
                break;
            case VimRecordedChangeKind.OperatorTextObj:
                VimOperators.ExecuteOperatorTextObj(session, change.Op, change.Scope, change.ObjType, change.Count);
                break;
        }

        ApplySession(session, effects);
    }

    /// <summary>
    /// 重复最近查找（;/, 命令）— 基准 transitions.ts:465-490 executeRepeatFind：
    /// ',' 翻转方向（f↔F、t↔T）；命中移光标（不更新 lastFind — 翻转是临时的）。
    /// </summary>
    private void RepeatFind(bool reverse, int count, List<VimEffect> effects)
    {
        if (_lastFind is not { } lastFind)
        {
            return;
        }

        var kind = reverse ? FlipFind(lastFind.Kind) : lastFind.Kind;
        var result = VimMotions.FindCharacter(_text, _offset, lastFind.Char, kind, count);
        if (result is { } target)
        {
            MoveCursorTo(target, effects);
        }
    }

    /// <summary>查找方向翻转（f↔F、t↔T — 基准 flipMap，transitions.ts:477-484）。</summary>
    private static VimFindKind FlipFind(VimFindKind kind) => kind switch
    {
        VimFindKind.ToForward => VimFindKind.ToBackward,
        VimFindKind.ToBackward => VimFindKind.ToForward,
        VimFindKind.TillForward => VimFindKind.TillBackward,
        VimFindKind.TillBackward => VimFindKind.TillForward,
        _ => kind,
    };

    /// <summary>移动镜像光标（相同偏移无效果 — 基准 setOffset 同值无副作用）。</summary>
    private void MoveCursorTo(int offset, List<VimEffect> effects)
    {
        var clamped = Math.Clamp(offset, 0, _text.Length);
        if (clamped == _offset)
        {
            return;
        }

        _offset = clamped;
        effects.Add(VimEffect.Move(clamped));
    }

    /// <summary>切 INSERT 并定位光标（基准 switchToInsertMode — 重置命令状态与键入跟踪）。</summary>
    private void EnterInsertAt(int offset, List<VimEffect> effects)
    {
        _offset = Math.Clamp(offset, 0, _text.Length);
        _mode = VimMode.Insert;
        _insertedText = string.Empty;
        _command = VimCommand.Idle();
        effects.Add(VimEffect.Insert(_offset));
    }

    /// <summary>新建算子执行会话（record=false 为 dot-repeat 重放会话）。</summary>
    private VimEditSession NewSession(bool record) => new(_text, _offset, WrapWidth, record);

    /// <summary>
    /// 提交会话 — 寄存器/lastFind/lastChange 落账，镜像更新并产出接线效果：
    /// 文本变化 → ApplyText（宿主 ReplaceAt）；纯光标变化（yank 类）→ MoveCursor；
    /// enterInsert → 切 INSERT 形态（效果自带光标定位）。
    /// </summary>
    private void ApplySession(VimEditSession session, List<VimEffect> effects)
    {
        if (session.RegisterContent is { } registerContent)
        {
            _register.Write(registerContent, session.RegisterLinewise);
        }

        if (session.LastFind is { } lastFind)
        {
            _lastFind = lastFind;
        }

        if (session.Change is { } change)
        {
            _lastChange = change;
        }

        var textChanged = session.Text != _text;
        var previousOffset = _offset;
        _text = session.Text;
        _offset = Math.Clamp(session.Offset, 0, session.Text.Length);
        if (textChanged)
        {
            effects.Add(VimEffect.Apply(_text, _offset));
        }
        else if (session.Offset != previousOffset && !session.EnterInsert)
        {
            effects.Add(VimEffect.Move(_offset));
        }

        if (session.EnterInsert)
        {
            _mode = VimMode.Insert;
            _insertedText = string.Empty;
            _command = VimCommand.Idle();
            effects.Add(VimEffect.Insert(_offset));
        }
    }

    // ====================================================================
    // 算子执行包装 — NewSession → VimOperators → ApplySession 三段式
    // ====================================================================

    /// <summary>执行算子+motion（dw/de/d$ 类）。</summary>
    private void ExecuteOperatorMotion(VimOperator op, VimMotion motion, int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteOperatorMotion(session, op, motion, count);
        ApplySession(session, effects);
    }

    /// <summary>执行算子+查找（dfx 类）。</summary>
    private void ExecuteOperatorFind(VimOperator op, VimFindKind findKind, string ch, int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteOperatorFind(session, op, findKind, ch, count);
        ApplySession(session, effects);
    }

    /// <summary>执行算子+text-object（ciw/di( 类）。</summary>
    private void ExecuteOperatorTextObj(VimOperator op, VimTextObjectScope scope, char objectKey, int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteOperatorTextObj(session, op, scope, objectKey, count);
        ApplySession(session, effects);
    }

    /// <summary>执行行级算子（dd/cc/yy/Y）。</summary>
    private void ExecuteLineOp(VimOperator op, int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteLineOp(session, op, count);
        ApplySession(session, effects);
    }

    /// <summary>执行删除字符（x 类 — Delete 键在 motion 等待态的映射）。</summary>
    private void ExecuteX(int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteX(session, count);
        ApplySession(session, effects);
    }

    /// <summary>执行删除光标前字符（X — TASK407 Codex 0.177 键位）。</summary>
    private void ExecuteDeleteBefore(int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteDeleteBefore(session, count);
        ApplySession(session, effects);
    }

    /// <summary>执行替换字符（r{char}）。</summary>
    private void ExecuteReplace(string ch, int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteReplace(session, ch, count);
        ApplySession(session, effects);
    }

    /// <summary>执行翻转大小写（~）。</summary>
    private void ExecuteToggleCase(int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteToggleCase(session, count);
        ApplySession(session, effects);
    }

    /// <summary>执行合并行（J）。</summary>
    private void ExecuteJoin(int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteJoin(session, count);
        ApplySession(session, effects);
    }

    /// <summary>执行粘贴（p/P — 读无名寄存器）。</summary>
    private void ExecutePaste(bool after, int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecutePaste(session, after, count, _register.Content);
        ApplySession(session, effects);
    }

    /// <summary>执行缩进（&gt;&gt;/&lt;&lt;）。</summary>
    private void ExecuteIndent(VimIndentDirection direction, int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteIndent(session, direction, count);
        ApplySession(session, effects);
    }

    /// <summary>执行开新行（o/O — 插入空行并进 INSERT）。</summary>
    private void ExecuteOpenLine(bool below, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteOpenLine(session, below);
        ApplySession(session, effects);
    }

    /// <summary>执行算子+G（dG/yG 类）。</summary>
    private void ExecuteOperatorG(VimOperator op, int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteOperatorG(session, op, count);
        ApplySession(session, effects);
    }

    /// <summary>执行算子+gg（dgg/ygg 类）。</summary>
    private void ExecuteOperatorGg(VimOperator op, int count, List<VimEffect> effects)
    {
        var session = NewSession(record: true);
        VimOperators.ExecuteOperatorGg(session, op, count);
        ApplySession(session, effects);
    }

    // ====================================================================
    // 键字符解析辅助 — 基准 types.ts:125-180（OPERATORS/FIND_KEYS/TEXT_OBJ_SCOPES 常量表）
    // ====================================================================

    /// <summary>算子键判定（d/c/y — 基准 types.ts:125-133 OPERATORS）。</summary>
    private static bool TryOperatorKey(string input, out VimOperator op)
    {
        op = input switch
        {
            "d" => VimOperator.Delete,
            "c" => VimOperator.Change,
            "y" => VimOperator.Yank,
            _ => default,
        };
        return input is "d" or "c" or "y";
    }

    /// <summary>查找键判定（f/F/t/T — 基准 types.ts:151 FIND_KEYS）。</summary>
    private static bool TryFindKey(string input, out VimFindKind kind)
    {
        kind = input switch
        {
            "f" => VimFindKind.ToForward,
            "F" => VimFindKind.ToBackward,
            "t" => VimFindKind.TillForward,
            "T" => VimFindKind.TillBackward,
            _ => default,
        };
        return input is "f" or "F" or "t" or "T";
    }

    /// <summary>text-object 范围键解析（i=inner/a=around — 基准 types.ts:153-156 TEXT_OBJ_SCOPES）。</summary>
    private static VimTextObjectScope ParseScope(string input) =>
        input == "i" ? VimTextObjectScope.Inner : VimTextObjectScope.Around;

    /// <summary>缩进方向键解析（&gt;/&lt;）。</summary>
    private static VimIndentDirection ParseIndentDirection(string input) =>
        input == ">" ? VimIndentDirection.Increase : VimIndentDirection.Decrease;

    /// <summary>算子首字符（dd/cc/yy 判定 — 基准 state.op[0]，transitions.ts:289）。</summary>
    private static char OperatorKey(VimOperator op) => op switch
    {
        VimOperator.Delete => 'd',
        VimOperator.Change => 'c',
        VimOperator.Yank => 'y',
        _ => '\0',
    };

    /// <summary>缩进方向键（&gt;&gt;/&lt;&lt; 判定 — 基准 input === state.dir，transitions.ts:455）。</summary>
    private static char IndentKey(VimIndentDirection direction) =>
        direction == VimIndentDirection.Increase ? '>' : '<';
}
