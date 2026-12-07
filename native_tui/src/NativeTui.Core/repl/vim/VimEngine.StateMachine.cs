namespace NativeTui.Core.Repl.Vim;

public sealed partial class VimEngine {
    /// <summary>
    /// Esc 处理 — 基准 useVimInput.ts:192-201：
    /// INSERT → switchToNormalMode（记 dot-repeat insert + 光标左移一格 + 切模式）；
    /// NORMAL → 取消任何 pending 命令回 idle。
    /// </summary>
    private void HandleEscape(List<VimEffect> effects)
    {
        if (_mode == VimMode.Insert)
        {
            SwitchToNormal(effects);
            return;
        }

        _command = VimCommand.Idle();
    }

    /// <summary>
    /// INSERT → NORMAL — 基准 useVimInput.ts:61-80 switchToNormalMode：
    /// 键入文本非空时记 dot-repeat insert；光标左移一格（char 级 -1，行首/偏移 0 例外 —
    /// 基准 offset-1 语义）；模式切换并重置命令状态。
    /// </summary>
    private void SwitchToNormal(List<VimEffect> effects)
    {
        if (_insertedText.Length > 0)
        {
            _lastChange = new VimRecordedChange { Kind = VimRecordedChangeKind.Insert, Text = _insertedText };
        }

        if (_offset > 0 && _text[_offset - 1] != '\n')
        {
            _offset--;
            effects.Add(VimEffect.Move(_offset));
        }

        _mode = VimMode.Normal;
        _command = VimCommand.Idle();
        _insertedText = string.Empty;
    }

    /// <summary>
    /// INSERT 键入跟踪 — 基准 useVimInput.ts:211-228：
    /// Backspace/Delete 剥末尾 grapheme；其余累计 input（功能键 input 空 → 不变）。
    /// </summary>
    private void TrackInsertedText(KeyPress key)
    {
        if (key.Kind is KeyKind.Backspace or KeyKind.Delete)
        {
            if (_insertedText.Length > 0)
            {
                _insertedText = _insertedText[..^VimMotions.LastGraphemeLength(_insertedText)];
            }
        }
        else
        {
            _insertedText += key.Input;
        }
    }

    /// <summary>
    /// NORMAL 键映射 — 基准 useVimInput.ts:257-271：
    /// 方向键映射 h/l/k/j；Backspace 在 motion 等待态（idle/count/operator/operatorCount）映射 h；
    /// Delete 在 motion 等待态且非 count 态映射 x（count 态 Delete 不执行破坏性 Nx）；
    /// literal-char 态（find/replace/operatorFind 等）收到空 input 由各状态自行取消/吞掉。
    /// </summary>
    private string MapNormalInput(KeyPress key)
    {
        var expectsMotion = _command.Kind is VimCommandKind.Idle or VimCommandKind.Count
            or VimCommandKind.Operator or VimCommandKind.OperatorCount;
        return key.Kind switch
        {
            KeyKind.LeftArrow => "h",
            KeyKind.RightArrow => "l",
            KeyKind.UpArrow => "k",
            KeyKind.DownArrow => "j",
            KeyKind.Backspace when expectsMotion => "h",
            KeyKind.Delete when expectsMotion && _command.Kind != VimCommandKind.Count => "x",
            _ => key.Input,
        };
    }

    /// <summary>
    /// 命令状态机分发 — 基准 transitions.ts:59-88 transition（按状态种类查转移函数）。
    /// 返回 (next?, executed)：next 非空 → 转移到该状态；executed → 已执行命令（无 next 时回 idle）；
    /// 双空 → 无效键吞掉（保持当前状态 — 基准返回 {} 的分支）。
    /// </summary>
    private (VimCommand? Next, bool Executed) Transition(VimCommand state, string input, List<VimEffect> effects) =>
        state.Kind switch
        {
            VimCommandKind.Idle => FromIdle(input, effects),
            VimCommandKind.Count => FromCount(state, input, effects),
            VimCommandKind.Operator => FromOperator(state, input, effects),
            VimCommandKind.OperatorCount => FromOperatorCount(state, input, effects),
            VimCommandKind.OperatorFind => FromOperatorFind(state, input, effects),
            VimCommandKind.OperatorTextObj => FromOperatorTextObj(state, input, effects),
            VimCommandKind.Find => FromFind(state, input, effects),
            VimCommandKind.G => FromG(state, input, effects),
            VimCommandKind.OperatorG => FromOperatorG(state, input, effects),
            VimCommandKind.Replace => FromReplace(state, input, effects),
            VimCommandKind.Indent => FromIndent(state, input, effects),
            _ => (null, false),
        };

    /// <summary>
    /// idle 态转移 — 基准 transitions.ts:248-263 fromIdle：
    /// [1-9] 进 count 收集；'0' 是行首 motion（非 count 前缀）；其余按 count=1 走 handleNormalInput。
    /// </summary>
    private (VimCommand? Next, bool Executed) FromIdle(string input, List<VimEffect> effects)
    {
        if (input.Length == 1 && input[0] is >= '1' and <= '9')
        {
            return (VimCommand.OfCount(input), false);
        }

        if (input == "0")
        {
            MoveCursorTo(VimMotions.LineStart(_text, _offset), effects);
            return (null, true);
        }

        return HandleNormalInput(input, count: 1, effects);
    }

    /// <summary>
    /// count 态转移 — 基准 transitions.ts:265-281 fromCount：
    /// 数字继续累计（MAX_VIM_COUNT 钳制）；否则按解析后的 count 执行命令；无效键回 idle。
    /// </summary>
    private (VimCommand? Next, bool Executed) FromCount(VimCommand state, string input, List<VimEffect> effects)
    {
        if (input.Length == 1 && input[0] is >= '0' and <= '9')
        {
            var digits = state.Digits + input;
            var count = Math.Min(int.Parse(digits), VimLimits.MaxCount);
            return (VimCommand.OfCount(count.ToString()), false);
        }

        var result = HandleNormalInput(input, int.Parse(state.Digits), effects);
        return result.Next is null && !result.Executed
            ? (VimCommand.Idle(), false)
            : result;
    }

    /// <summary>
    /// operator 态转移 — 基准 transitions.ts:283-308 fromOperator：
    /// 同算子首字符（dd/cc/yy）执行行级算子；数字进 operatorCount；motion/find/text-object 前缀继续；无效键回 idle。
    /// </summary>
    private (VimCommand? Next, bool Executed) FromOperator(VimCommand state, string input, List<VimEffect> effects)
    {
        if (input.Length == 1 && input[0] == OperatorKey(state.Op))
        {
            ExecuteLineOp(state.Op, state.Count, effects);
            return (null, true);
        }

        if (input.Length == 1 && input[0] is >= '0' and <= '9')
        {
            return (VimCommand.OfOperatorCount(state.Op, state.Count, input), false);
        }

        var result = HandleOperatorInput(state.Op, state.Count, input, effects);
        return result.Next is null && !result.Executed
            ? (VimCommand.Idle(), false)
            : result;
    }

    /// <summary>
    /// operatorCount 态转移 — 基准 transitions.ts:310-332 fromOperatorCount：
    /// 数字继续累计；motion 时有效 count = 前缀 count × motion count（2d3w = 6 词）。
    /// </summary>
    private (VimCommand? Next, bool Executed) FromOperatorCount(VimCommand state, string input, List<VimEffect> effects)
    {
        if (input.Length == 1 && input[0] is >= '0' and <= '9')
        {
            var digits = state.Digits + input;
            var count = Math.Min(int.Parse(digits), VimLimits.MaxCount);
            return (VimCommand.OfOperatorCount(state.Op, state.Count, count.ToString()), false);
        }

        var effectiveCount = state.Count * int.Parse(state.Digits);
        var result = HandleOperatorInput(state.Op, effectiveCount, input, effects);
        return result.Next is null && !result.Executed
            ? (VimCommand.Idle(), false)
            : result;
    }

    /// <summary>
    /// operatorFind 态转移 — 基准 transitions.ts:334-348 fromOperatorFind：
    /// 任意输入字符即为目标字符执行查找算子（空目标不命中 → 无操作，仍算已执行回 idle）。
    /// </summary>
    private (VimCommand? Next, bool Executed) FromOperatorFind(VimCommand state, string input, List<VimEffect> effects)
    {
        ExecuteOperatorFind(state.Op, state.Find, input, state.Count, effects);
        return (null, true);
    }

    /// <summary>
    /// operatorTextObj 态转移 — 基准 transitions.ts:350-367 fromOperatorTextObj：
    /// 对象类型键执行算子+对象；无效键回 idle。
    /// </summary>
    private (VimCommand? Next, bool Executed) FromOperatorTextObj(VimCommand state, string input, List<VimEffect> effects)
    {
        if (input.Length == 1 && VimTextObject.IsObjectKey(input[0]))
        {
            ExecuteOperatorTextObj(state.Op, state.Scope, input[0], state.Count, effects);
            return (null, true);
        }

        return (VimCommand.Idle(), false);
    }

    /// <summary>
    /// find 态转移 — 基准 transitions.ts:369-383 fromFind：
    /// 任意输入字符为目标执行查找；命中移光标并记 lastFind。
    /// </summary>
    private (VimCommand? Next, bool Executed) FromFind(VimCommand state, string input, List<VimEffect> effects)
    {
        var result = VimMotions.FindCharacter(_text, _offset, input, state.Find, state.Count);
        if (result is { } target)
        {
            MoveCursorTo(target, effects);
            _lastFind = new VimLastFind(state.Find, input);
        }

        return (null, true);
    }

    /// <summary>
    /// g 态转移 — 基准 transitions.ts:385-418 fromG：
    /// j/k 视觉行移动（gj/gk）；gg 到首行（count&gt;1 到第 N 行）；无效键回 idle。
    /// </summary>
    private (VimCommand? Next, bool Executed) FromG(VimCommand state, string input, List<VimEffect> effects)
    {
        if (input == "j" || input == "k")
        {
            var motion = input == "j" ? VimMotion.VisualLineDown : VimMotion.VisualLineUp;
            MoveCursorTo(VimMotions.Resolve(_text, _offset, motion, state.Count, WrapWidth), effects);
            return (null, true);
        }

        if (input == "g")
        {
            MoveCursorTo(
                state.Count > 1 ? VimMotions.GoToLine(_text, state.Count) : 0,
                effects);
            return (null, true);
        }

        return (VimCommand.Idle(), false);
    }

    /// <summary>
    /// operatorG 态转移 — 基准 transitions.ts:420-436 fromOperatorG：
    /// j/k 算子+视觉行 motion；g 算子+gg；其余取消算子回 idle。
    /// </summary>
    private (VimCommand? Next, bool Executed) FromOperatorG(VimCommand state, string input, List<VimEffect> effects)
    {
        if (input == "j" || input == "k")
        {
            var motion = input == "j" ? VimMotion.VisualLineDown : VimMotion.VisualLineUp;
            ExecuteOperatorMotion(state.Op, motion, state.Count, effects);
            return (null, true);
        }

        if (input == "g")
        {
            ExecuteOperatorGg(state.Op, state.Count, effects);
            return (null, true);
        }

        return (VimCommand.Idle(), false);
    }

    /// <summary>
    /// replace 态转移 — 基准 transitions.ts:438-448 fromReplace：
    /// 空输入（Backspace/Delete 空载荷）取消替换回 idle；否则以输入字符为替换目标执行。
    /// </summary>
    private (VimCommand? Next, bool Executed) FromReplace(VimCommand state, string input, List<VimEffect> effects)
    {
        if (input.Length == 0)
        {
            return (VimCommand.Idle(), false);
        }

        ExecuteReplace(input, state.Count, effects);
        return (null, true);
    }

    /// <summary>
    /// indent 态转移 — 基准 transitions.ts:450-459 fromIndent：
    /// 同方向重复（&gt;&gt;/&lt;&lt;）执行缩进；其余回 idle。
    /// </summary>
    private (VimCommand? Next, bool Executed) FromIndent(VimCommand state, string input, List<VimEffect> effects)
    {
        if (input.Length == 1 && input[0] == IndentKey(state.IndentDirection))
        {
            ExecuteIndent(state.IndentDirection, state.Count, effects);
            return (null, true);
        }

        return (VimCommand.Idle(), false);
    }

    /// <summary>
    /// idle/count 共用的命令入口 — 基准 transitions.ts:98-200 handleNormalInput 全集：
    /// 算子/motion/find/g/r/indent 前缀进入子状态；~ x J p P D C Y G . ; , u i I a A o O 直接执行。
    /// </summary>
    private (VimCommand? Next, bool Executed) HandleNormalInput(string input, int count, List<VimEffect> effects)
    {
        if (TryOperatorKey(input, out var op))
        {
            return (VimCommand.OfOperator(op, count), false);
        }

        if (input.Length == 1 && VimMotions.TryResolveSimpleKey(input[0], out var motion))
        {
            MoveCursorTo(VimMotions.Resolve(_text, _offset, motion, count, WrapWidth), effects);
            return (null, true);
        }

        if (TryFindKey(input, out var findKind))
        {
            return (VimCommand.OfFind(findKind, count), false);
        }

        if (input == "g")
        {
            return (VimCommand.OfG(count), false);
        }

        if (input == "r")
        {
            return (VimCommand.OfReplace(count), false);
        }

        if (input == ">" || input == "<")
        {
            return (VimCommand.OfIndent(ParseIndentDirection(input), count), false);
        }

        if (input == "~")
        {
            ExecuteToggleCase(count, effects);
            return (null, true);
        }

        if (input == "x")
        {
            ExecuteX(count, effects);
            return (null, true);
        }

        if (input == "J")
        {
            ExecuteJoin(count, effects);
            return (null, true);
        }

        if (input is "p" or "P")
        {
            ExecutePaste(after: input == "p", count, effects);
            return (null, true);
        }

        if (input == "D")
        {
            ExecuteOperatorMotion(VimOperator.Delete, VimMotion.LineEnd, 1, effects); // 基准 138：count 固定 1
            return (null, true);
        }

        if (input == "C")
        {
            ExecuteOperatorMotion(VimOperator.Change, VimMotion.LineEnd, 1, effects); // 基准 141：count 固定 1
            return (null, true);
        }

        if (input == "Y")
        {
            ExecuteLineOp(VimOperator.Yank, count, effects); // 基准 144：Y = yy 语义（非 vim 原生 y$）
            return (null, true);
        }

        if (input == "G")
        {
            // 基准 146-158：count=1 语义为无 count → 末行首；否则第 N 行首
            MoveCursorTo(
                count == 1 ? VimMotions.LastLineStart(_text) : VimMotions.GoToLine(_text, count),
                effects);
            return (null, true);
        }

        if (input == ".")
        {
            ReplayLastChange(effects);
            return (null, true);
        }

        if (input is ";" or ",")
        {
            RepeatFind(reverse: input == ",", count, effects);
            return (null, true);
        }

        if (input == "u")
        {
            effects.Add(VimEffect.Undo()); // 基准 165-167：undo 委托宿主（props.onUndo）
            return (null, true);
        }

        if (input == "i")
        {
            EnterInsertAt(_offset, effects);
            return (null, true);
        }

        if (input == "I")
        {
            EnterInsertAt(VimMotions.FirstNonBlank(_text, _offset), effects);
            return (null, true);
        }

        if (input == "a")
        {
            // 基准 177-186：光标在末尾不动，否则右移一 grapheme 后进 INSERT
            var target = _offset >= _text.Length ? _offset : VimMotions.NextGraphemeStart(_text, _offset);
            EnterInsertAt(target, effects);
            return (null, true);
        }

        if (input == "A")
        {
            EnterInsertAt(VimMotions.LineEnd(_text, _offset), effects);
            return (null, true);
        }

        if (input == "o")
        {
            ExecuteOpenLine(below: true, effects);
            return (null, true);
        }

        if (input == "O")
        {
            ExecuteOpenLine(below: false, effects);
            return (null, true);
        }

        return (null, false);
    }

}
