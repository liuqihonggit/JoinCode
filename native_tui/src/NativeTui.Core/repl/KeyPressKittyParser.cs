namespace NativeTui.Core.Repl;

/// <summary>按职责从 KeyPressParser.cs 提取。</summary>
internal static class KeyPressKittyParser {
    /// <summary>
    /// kitty keyboard protocol CSI u：ESC [ codepoint [; modifiers [; text-codepoints]] u —
    /// 对齐基准 ink/parse-keypress.ts 的 CSI_U_RE + decodeModifier + keycodeToName 分支。
    /// codepoint 为 Unicode 码点十进制（97='a'，13=Enter，27=Esc，127=Backspace，9=Tab）；
    /// modifiers 位掩码值 = 1 + 位（bit0=Shift bit1=Alt bit2=Ctrl bit3=Super…，与 ParseTwoSegmentForm 的 mod-1 语义一致），缺省 1=无修饰；
    /// 第三段 text-codepoints 仅是终端回显文本（如 shift 产生的字形），忽略不消费语义。
    /// params 已剔除 ESC [ 前缀与终点 'u'；非法段（空/非正数）整体吞为 Unknown 防泄漏。
    /// </summary>
    internal static bool ParseKittyCsiU(ref ReadOnlySpan<char> buffer, ReadOnlySpan<char> @params, out KeyPress key)
    {
        var firstSemi = @params.IndexOf(';');
        var codepoint = ParseSegment(firstSemi < 0 ? @params : @params[..firstSemi]);
        var mod = 1;
        if (firstSemi >= 0)
        {
            var second = @params[(firstSemi + 1)..];
            var secondSemi = second.IndexOf(';');
            // 第二分号后的第三段（text-codepoints）忽略 — 基准 CSI_U_RE 同样不消费该段
            mod = ParseSegment(secondSemi < 0 ? second : second[..secondSemi]);
        }

        key = codepoint > 0 && mod > 0
            ? BuildCodepointKey(codepoint, mod - 1)
            : KeyPressParser.NamedUnknown();
        buffer = buffer[(@params.Length + 3)..];
        return true;
    }
    /// <summary>
    /// xterm modifyOtherKeys：ESC [ 27 ; modifiers ; keycode ~ —
    /// 对齐基准 ink/parse-keypress.ts 的 MODIFY_OTHER_KEYS_RE 分支：
    /// Ghostty/tmux/xterm 在 modifyOtherKeys=2 激活或 SSH 下 TERM 嗅探失效时的修饰键通道，
    /// 参数顺序与 CSI u 相反（修饰在前、键码在后）。keycode 码点语义与 kitty 共用 BuildCodepointKey。
    /// params 已剔除 ESC [ 前缀与终点 '~'（形如 "27;5;97"）。
    /// </summary>
    internal static bool ParseModifyOtherKeys(ref ReadOnlySpan<char> buffer, ReadOnlySpan<char> @params, out KeyPress key)
    {
        var firstSemi = @params.IndexOf(';');
        var tail = @params[(firstSemi + 1)..];
        var secondSemi = tail.IndexOf(';');
        var mod = ParseSegment(tail[..secondSemi]);
        var codepoint = ParseSegment(tail[(secondSemi + 1)..]);

        key = mod > 0 && codepoint > 0
            ? BuildCodepointKey(codepoint, mod - 1)
            : KeyPressParser.NamedUnknown();
        buffer = buffer[(@params.Length + 3)..];
        return true;
    }
    /// <summary>modifyOtherKeys 形态判定（只读前瞻）：参数区恰为 27;数字;数字 三段（终点 '~' 由调用方保证）；两段（27;5~ 传统形态）不算。</summary>
    internal static bool IsModifyOtherKeys(ReadOnlySpan<char> @params)
    {
        if (!@params.StartsWith("27;"))
        {
            return false;
        }

        var tail = @params[3..];
        var semi = tail.IndexOf(';');
        return semi >= 0
            && IsDigits(tail[..semi])
            && IsDigits(tail[(semi + 1)..]);
    }
    /// <summary>非空纯数字段判定。</summary>
    internal static bool IsDigits(ReadOnlySpan<char> segment)
    {
        if (segment.IsEmpty)
        {
            return false;
        }

        foreach (var c in segment)
        {
            if (!char.IsDigit(c))
            {
                return false;
            }
        }

        return true;
    }
    /// <summary>
    /// 码点 + 修饰位掩码 → KeyPress（kitty CSI u 与 modifyOtherKeys 共用，对齐基准 keycodeToName + decodeModifier）。
    /// bits = mod-1：bit0=Shift bit1=Alt/Meta bit2=Ctrl；bit3 起的 Super/ShiftLock 等 KeyPress 未建模，丢弃。
    /// Tab(9)+Shift 归一到 KeyKind.BackTab（与 KeyPressParser 的 ESC[Z、ConsoleKeyAdapter 的 Tab+Shift
    /// 同一落点；TASK422 真机缺陷：WT 启用 kitty 后 Shift+Tab 发 CSI 9;2u / CSI 9;130u，若保留 Tab+Shift
    /// 会被补全列表按 Tab 接受或空闲态丢弃，权限循环永远不可达）。
    /// 可打印码点走 Char（大写自动 Shift 复用 KeyPress.Char 构造，mod 的 shift 位再 OR 上）。
    /// </summary>
    internal static KeyPress BuildCodepointKey(int codepoint, int bits)
    {
        var ctrl = (bits & 4) != 0;
        var meta = (bits & 2) != 0;
        var shift = (bits & 1) != 0;
        switch (codepoint)
        {
            case 13:
                return KeyPress.Named(KeyKind.Return, ctrl, meta, shift);
            case 27:
                return KeyPress.Named(KeyKind.Escape, ctrl, meta, shift);
            case 127:
                return KeyPress.Named(KeyKind.Backspace, ctrl, meta, shift);
            case 9:
                return shift
                    ? KeyPress.Named(KeyKind.BackTab, ctrl, meta, shift: true)
                    : KeyPress.Named(KeyKind.Tab, ctrl, meta);
            case >= 57399 and <= 57408:
                return WithCodepointModifiers(KeyPress.Char(((char)('0' + codepoint - 57399)).ToString()), bits);
            case 57409:
                return WithCodepointModifiers(KeyPress.Char("."), bits);
            case 57410:
                return WithCodepointModifiers(KeyPress.Char("/"), bits);
            case 57411:
                return WithCodepointModifiers(KeyPress.Char("*"), bits);
            case 57412:
                return WithCodepointModifiers(KeyPress.Char("-"), bits);
            case 57413:
                return WithCodepointModifiers(KeyPress.Char("+"), bits);
            case 57414:
                return KeyPress.Named(KeyKind.Return, ctrl, meta, shift);
            case 57415:
                return WithCodepointModifiers(KeyPress.Char("="), bits);
            default:
                // 控制码点与 kitty 功能键保留区（BMP PUA）不可打印 — 未映射项吞 Unknown
                if (codepoint is < 32 or > 0x10FFFF or (>= 0xD800 and <= 0xDFFF) or (>= 0xE000 and <= 0xF8FF))
                {
                    return KeyPressParser.NamedUnknown();
                }

                return WithCodepointModifiers(KeyPress.Char(char.ConvertFromUtf32(codepoint)), bits);
        }
    }
    /// <summary>应用 CSI u / modifyOtherKeys 修饰位；文本本身的 Shift 语义（如 '+'）保留。</summary>
    internal static KeyPress WithCodepointModifiers(KeyPress key, int bits)
    {
        var ctrl = (bits & 4) != 0;
        var meta = (bits & 2) != 0;
        var shift = (bits & 1) != 0;
        return key with { Ctrl = ctrl, Meta = meta, Shift = key.Shift || shift };
    }
    /// <summary>十进制数字段解析；空段/非数字/溢出返回 -1（调用方按非法吞为 Unknown）。</summary>
    internal static int ParseSegment(ReadOnlySpan<char> segment) =>
        int.TryParse(segment, out var value) ? value : -1;
}
