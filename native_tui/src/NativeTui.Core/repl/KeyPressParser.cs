namespace NativeTui.Core.Repl;

/// <summary>
/// 按键序列解码器 — 对齐基准 ink/parse-keypress + useTextInput 的序列语义。
/// 契约：TryParseNext 把 buffer 视为当前全部可用输入 —
/// 不完整前缀（包括 chunk 末尾的孤立 ESC）返回 false 且不消耗，由调用方攒够后重试；
/// 孤立 ESC 由调用方按 50ms 超时策略 force flush（对齐基准 ESC_TIMEOUT）。
/// 无法识别的序列整体吞掉为 Unknown（Input 空），防止转义序列泄漏成文本（对齐基准 suppress 语义）。
/// bracketed paste：\x1b[200~ 内容 \x1b[201~ 整块产出 Paste 事件（Input=粘贴原文），
/// 终止标记未到达视为不完整前缀不消耗（粘贴块可跨 chunk 攒齐）。
/// kitty keyboard protocol（CSI u：ESC[codepoint[;mod[;text]]u）与 xterm modifyOtherKeys（ESC[27;mod;code~）：
/// 码点+mod-1 位掩码形式解析（对齐基准 ink/parse-keypress.ts 的 CSI_U_RE / MODIFY_OTHER_KEYS_RE 分支），
/// 双修饰组合（ctrl+shift 等）完整保留 — 传统 \x01 控制码路径丢失 shift 的补全。
/// SGR 鼠标（DECSET 1006）：\x1b[&lt;b;x;y M/m 解码为 KeyKind.Mouse + 结构化 MouseEvent
/// （位序/滚轮掩码对齐基准 SGR_MOUSE_RE + parseMouseEvent + wheel 分支，详见 ParseSgrMouse；板块C基建C1）。
/// </summary>
public static class KeyPressParser
{
    /// <summary>bracketed paste 起始标记（DEC 2004 模式开启后终端包裹粘贴内容）。</summary>
    private const string PasteStart = "\u001b[200~";

    /// <summary>bracketed paste 终止标记。</summary>
    private const string PasteEnd = "\u001b[201~";

    /// <summary>从 buffer 头部解析一个按键；成功则消耗并推进 buffer，前缀不完整返回 false。</summary>
    public static bool TryParseNext(ref ReadOnlySpan<char> buffer, out KeyPress key) =>
        TryParseNext(ref buffer, out key, force: false);

    /// <summary>超时 flush 入口（基准 App.tsx:309-333 flushIncomplete — 50ms NORMAL_TIMEOUT /
    /// :121,356 PASTE_TIMEOUT 500ms）：序列后半段永不到达时强制产出 —
    /// 孤立 ESC 产出 Escape；其余不完整序列整体吞 Unknown，防残缺参数泄漏成文本；
    /// 不完整粘贴产出已有部分内容 Paste 事件（终止标记丢失释放通道 — 基准 emit pasteBuffer）。</summary>
    public static bool TryParseNext(ref ReadOnlySpan<char> buffer, out KeyPress key, bool force)
    {
        var pasteSearchOffset = 0;
        return TryParseNext(ref buffer, ref pasteSearchOffset, out key, force);
    }

    /// <summary>跨 feed 解析入口；pasteSearchOffset 保存上次未命中的扫描位置，避免重扫整段粘贴正文。</summary>
    internal static bool TryParseNext(
        ref ReadOnlySpan<char> buffer,
        ref int pasteSearchOffset,
        out KeyPress key,
        bool force = false)
    {
        if (!buffer.StartsWith(PasteStart))
        {
            pasteSearchOffset = 0;
        }

        if (TryParseNormal(ref buffer, ref pasteSearchOffset, out key))
        {
            return true;
        }

        if (force && buffer.Length > 0 && buffer[0] == '\u001b')
        {
            pasteSearchOffset = 0;
            if (buffer.StartsWith(PasteStart))
            {
                key = new KeyPress(KeyKind.Paste, buffer[PasteStart.Length..].ToString());
                buffer = buffer[buffer.Length..];
            }
            else if (buffer.Length == 1)
            {
                key = KeyPress.Named(KeyKind.Escape);
                buffer = buffer[1..];
            }
            else
            {
                key = NamedUnknown();
                buffer = buffer[buffer.Length..];
            }

            return true;
        }

        return false;
    }

    private static bool TryParseNormal(
        ref ReadOnlySpan<char> buffer,
        ref int pasteSearchOffset,
        out KeyPress key)
    {
        if (buffer.IsEmpty)
        {
            key = NamedUnknown();
            return false;
        }
        if (buffer.StartsWith(PasteStart))
        {
            return ParseBracketedPaste(ref buffer, ref pasteSearchOffset, out key);
        }

        var first = buffer[0];
        // ESC 单独分派：不完整前缀时 ParseEscape 返回 false，必须原样透传（不消耗）。
        // 不能落入下方控制字母兜底 — 那会把 ESC 当 Ctrl 字母吞掉并返回 true，
        // 转义序列跨块到达时剩余部分（如 "[97;5u"）会作为普通字符泄漏进输入框。
        if (first == '\u001b')
        {
            return ParseEscape(ref buffer, out key);
        }
        if (TryParseControlCase(ref buffer, first, out key)) return true;
        if (first < ' ')
        {
            key = ParseControlLetter(first);
            buffer = buffer[1..];
            return true;
        }
        return ParseRegularChar(ref buffer, first, out key);
    }

    private static bool TryParseControlCase(ref ReadOnlySpan<char> buffer, char first, out KeyPress key) {
        switch (first)
        {
            case '\r':
            case '\n':
                key = KeyPress.Named(KeyKind.Return);
                buffer = buffer[1..];
                return true;
            case '\t':
                key = KeyPress.Named(KeyKind.Tab);
                buffer = buffer[1..];
                return true;
            case '\u007f':
            case '\u0008':
                key = KeyPress.Named(KeyKind.Backspace);
                buffer = buffer[1..];
                return true;
            case '\u001f':
                // Ctrl+_（= ctrl+shift+- 同码）— 基准 chat:undo 键位，归一为 Ctrl+"_" 名
                key = new KeyPress(KeyKind.Char, "_", Ctrl: true);
                buffer = buffer[1..];
                return true;
            case '\u001b':
                return ParseEscape(ref buffer, out key);
            default:
                key = NamedUnknown();
                return false;
        }
    }

    private static KeyPress ParseControlLetter(char first) {
        // \x01-\x1a 中的控制字母 → Ctrl+字母（\b \t \n \r 已在上方捕获）
        if (first is >= '\u0001' and <= '\u001a')
        {
            var letter = (char)('a' + first - 1);
            return new KeyPress(KeyKind.Char, letter.ToString(), Ctrl: true);
        }
        return NamedUnknown();
    }

    private static bool ParseRegularChar(ref ReadOnlySpan<char> buffer, char first, out KeyPress key) {
        if (char.IsHighSurrogate(first))
        {
            if (buffer.Length == 1)
            {
                key = NamedUnknown();
                return false;
            }
            if (!char.IsLowSurrogate(buffer[1]))
            {
                key = NamedUnknown();
                buffer = buffer[1..];
                return true;
            }
            key = KeyPress.Char(buffer[..2].ToString());
            buffer = buffer[2..];
            return true;
        }
        if (char.IsLowSurrogate(first))
        {
            key = NamedUnknown();
            buffer = buffer[1..];
            return true;
        }
        key = KeyPress.Char(first.ToString());
        buffer = buffer[1..];
        return true;
    }

    /// <summary>bracketed paste 块：\x1b[200~ 内容 \x1b[201~ — 整块消费产出 Paste 事件；终止标记缺失返回 false 不消耗（跨 chunk 攒齐）。</summary>
    private static bool ParseBracketedPaste(
        ref ReadOnlySpan<char> buffer,
        ref int pasteSearchOffset,
        out KeyPress key)
    {
        var content = buffer[PasteStart.Length..];
        var searchStart = Math.Min(pasteSearchOffset, content.Length);
        var relativeEnd = content[searchStart..].IndexOf(PasteEnd);
        if (relativeEnd < 0)
        {
            // 保留终止标记最长前缀，下一块只需扫描新增区域与这 5 个重叠字符。
            pasteSearchOffset = Math.Max(0, content.Length - PasteEnd.Length + 1);
            key = NamedUnknown();
            return false;
        }

        var endOffset = searchStart + relativeEnd;
        key = new KeyPress(KeyKind.Paste, content[..endOffset].ToString());
        buffer = content[(endOffset + PasteEnd.Length)..];
        pasteSearchOffset = 0;
        return true;
    }

    /// <summary>ESC 前缀：CSI（[）/ SS3（O）/ Meta 后缀 / 孤立 Esc。</summary>
    private static bool ParseEscape(ref ReadOnlySpan<char> buffer, out KeyPress key)
    {
        if (buffer.Length == 1)
        {
            key = NamedUnknown();
            return false;
        }

        var second = buffer[1];
        if (char.IsHighSurrogate(second))
        {
            if (buffer.Length == 2)
            {
                key = NamedUnknown();
                return false;
            }

            return char.IsLowSurrogate(buffer[2])
                ? Consume(ref buffer, 3, KeyPress.Char(buffer[1..3].ToString()) with { Meta = true }, out key)
                : Consume(ref buffer, 2, NamedUnknown(), out key);
        }

        if (char.IsLowSurrogate(second))
        {
            return Consume(ref buffer, 2, NamedUnknown(), out key);
        }

        return second switch
        {
            '[' => ParseCsi(ref buffer, out key),
            'O' => ParseSs3(ref buffer, out key),
            ']' => ParseOsc(ref buffer, out key),
            '\u001b' => Consume(ref buffer, 2, KeyPress.Named(KeyKind.Escape, meta: true), out key),
            '\r' or '\n' => Consume(ref buffer, 2, KeyPress.Named(KeyKind.Return, meta: true), out key),
            '\t' => Consume(ref buffer, 2, KeyPress.Named(KeyKind.Tab, meta: true), out key),
            '\u007f' => Consume(ref buffer, 2, KeyPress.Named(KeyKind.Backspace, meta: true), out key),
            >= ' ' => Consume(ref buffer, 2, KeyPress.Char(second.ToString()) with { Meta = true }, out key),
            _ => Consume(ref buffer, 2, NamedUnknown(), out key),
        };
    }

    /// <summary>OSC 控制序列：BEL 或 ST 终结后整体吞 Unknown；未终结返回 false 等待后续块。</summary>
    private static bool ParseOsc(ref ReadOnlySpan<char> buffer, out KeyPress key)
    {
        for (var i = 2; i < buffer.Length; i++)
        {
            var terminatorLength = buffer[i] switch
            {
                '\u0007' => 1,
                '\u001b' when i + 1 < buffer.Length && buffer[i + 1] == '\\' => 2,
                _ => 0,
            };
            if (terminatorLength == 0)
            {
                continue;
            }

            key = NamedUnknown();
            buffer = buffer[(i + terminatorLength)..];
            return true;
        }

        key = NamedUnknown();
        return false;
    }

    /// <summary>CSI 序列：ESC [ params {;mod} final — 方向键/Home/End/Delete/Page + 修饰符 + SGR 鼠标解码
    /// + kitty CSI u / xterm modifyOtherKeys 分派（B1 融合 — final 'u' 进 kitty 完整版、三段 ~ 进 modifyOtherKeys）。
    /// 序列边界 = 参数区（0x30-0x3F 数字/;/…）+ intermediate（0x20-0x2F）扫描至 final（0x40-0x7E）；
    /// 非「数字{;数字}」两段形态（私有参数 ESC[?…、intermediate ESC[…$…、超长数字）
    /// 整体吞 Unknown（防泄漏契约）；数字解析全部 TryParse — 空第一段按 xterm 默认 1、
    /// 超长数字 -1 无匹配（对齐基准 parseInt 永不抛，外部畸形输入不可击穿读线程）。</summary>（板块B基建） | 决策: 主代理debug修复AOT反序列化Type重载/F键全链打通/全被拒条目保留默认非解绑,子代理只写码主代理统一编译修复)
    private static bool ParseCsi(ref ReadOnlySpan<char> buffer, out KeyPress key)
    {
        var rest = buffer[2..];
        if (rest.IsEmpty)
        {
            key = NamedUnknown();
            return false;
        }

        // SGR 鼠标（ESC[<b;x;y M/m）解码为结构化鼠标事件（板块C基建C1）
        if (rest[0] == '<')
        {
            return KeyPressMouseParser.ParseSgrMouse(ref buffer, out key);
        }

        // linux console 功能键变体（ESC[[A-E = F1-F5 — 基准 parse-keypress.ts:310-312）
        if (rest[0] == '[' && rest.Length == 1)
        {
            key = NamedUnknown();
            return false;
        }

        if (TryParseLinuxFunctionKey(ref buffer, out key))
        {
            return true;
        }

        var scan = rest.IndexOfAnyExceptInRange('\u0020', '\u003f');
        if (scan < 0)
        {
            scan = rest.Length;
        }

        if (scan == rest.Length)
        {
            // 参数区未闭合（final 未到）— 不完整前缀，等待更多输入
            key = NamedUnknown();
            return false;
        }

        var final = rest[scan];

        // B1 融合 — kitty CSI u（终点 'u' + 首段正数码点；含 97u 单段 / 97;5u 双段 / 97;5;120u 三段形态）：
        // 完整版含修饰位解码与防御（代理区/越界吞 Unknown），取代 main 侧 BuildSimple 的 'u' 简版分支
        if (final == 'u' && HasLeadingNumber(rest, scan))
        {
            return KeyPressKittyParser.ParseKittyCsiU(ref buffer, rest[..scan], out key);
        }

        // B1 融合 — xterm modifyOtherKeys（27;mod;code~ 三段形态，参数顺序与 CSI u 相反）
        if (final == '~' && KeyPressKittyParser.IsModifyOtherKeys(rest[..scan]))
        {
            return KeyPressKittyParser.ParseModifyOtherKeys(ref buffer, rest[..scan], out key);
        }

        key = ParseTwoSegmentForm(rest, scan, final) ?? NamedUnknown();
        // 非法 final（控制字节等）不属于 CSI；保留它，使后续 ESC 能从正确边界恢复。
        var consumed = 2 + scan + (final is >= '\u0040' and <= '\u007e' ? 1 : 0);
        buffer = buffer[consumed..];
        return true;
    }

    private static bool TryParseLinuxFunctionKey(ref ReadOnlySpan<char> buffer, out KeyPress key)
    {
        var rest = buffer[2..];
        if (rest[0] != '[' || rest.Length < 2 || rest[1] is < 'A' or > 'E')
        {
            key = NamedUnknown();
            return false;
        }

        key = KeyPress.Named(rest[1] switch
        {
            'A' => KeyKind.F1,
            'B' => KeyKind.F2,
            'C' => KeyKind.F3,
            'D' => KeyKind.F4,
            _ => KeyKind.F5,
        });
        buffer = buffer[4..];
        return true;
    }

    /// <summary>首段为正数数字判定（kitty CSI u 的形态门槛 — '?' 私有参数/空段形态不误入）。</summary>
    private static bool HasLeadingNumber(ReadOnlySpan<char> rest, int scan)
    {
        var numEnd = 0;
        while (numEnd < scan && char.IsDigit(rest[numEnd]))
        {
            numEnd++;
        }

        return numEnd > 0;
    }

    /// <summary>「数字{;数字}」两段形态语义解析：单段=简单键、双段=修饰键；空第一段=xterm 默认 1；畸形/超长=null（整体吞 Unknown）。</summary>
    private static KeyPress? ParseTwoSegmentForm(ReadOnlySpan<char> rest, int scan, char final)
    {
        var numEnd = 0;
        while (numEnd < scan && char.IsDigit(rest[numEnd]))
        {
            numEnd++;
        }

        if (numEnd == scan)
        {
            var number = numEnd == 0 ? 1 : int.TryParse(rest[..numEnd], out var plain) ? plain : -1;
            return BuildSimple(final, number);
        }

        if (rest[numEnd] != ';')
        {
            return null;
        }

        var modStart = numEnd + 1;
        var modEnd = modStart;
        while (modEnd < scan && char.IsDigit(rest[modEnd]))
        {
            modEnd++;
        }

        if (modEnd != scan || modEnd == modStart)
        {
            return null;
        }

        var number2 = int.TryParse(rest[..numEnd], out var head) ? head : -1;
        if (!int.TryParse(rest[modStart..modEnd], out var mod))
        {
            return null;
        }

        var simple = BuildSimple(final, number2);
        if (simple is null)
        {
            return null;
        }

        var bits = Math.Max(0, mod - 1);
        return simple with
        {
            Shift = simple.Shift || (bits & 1) != 0,
            Meta = simple.Meta || (bits & 2) != 0,
            Ctrl = simple.Ctrl || (bits & 4) != 0,
        };
    }








    /// <summary>SS3 应用模式（ESC O final）：方向键/Home/End/Clear/F1-F4，其余单字符吞掉。</summary>
    private static bool ParseSs3(ref ReadOnlySpan<char> buffer, out KeyPress key)
    {
        if (buffer.Length == 2)
        {
            key = NamedUnknown();
            return false;
        }

        var final = buffer[2];
        key = final switch
        {
            'A' => KeyPress.Named(KeyKind.UpArrow),
            'B' => KeyPress.Named(KeyKind.DownArrow),
            'C' => KeyPress.Named(KeyKind.RightArrow),
            'D' => KeyPress.Named(KeyKind.LeftArrow),
            'E' => KeyPress.Named(KeyKind.Clear),
            'H' => KeyPress.Named(KeyKind.Home),
            'F' => KeyPress.Named(KeyKind.End),
            'P' => KeyPress.Named(KeyKind.F1),
            'Q' => KeyPress.Named(KeyKind.F2),
            'R' => KeyPress.Named(KeyKind.F3),
            'S' => KeyPress.Named(KeyKind.F4),
            _ => NamedUnknown(),
        };
        buffer = buffer[3..];
        return true;
    }





    /// <summary>简单序列 → 按键（final + 可选数字）：字母终点 / ~ 终点数字表
    ///（F1-F12/Insert/Clear/rxvt Home/End — 对齐基准 parse-keypress.ts:304-406 keyName 表）/
    /// u 终点 kitty 键位码（CSI codepoint;mods u — Windows Terminal 等 kitty 协议终端的
    /// ctrl+shift+字母唯一可区分形态：标准 xterm 下该组合与 ctrl+字母同码不可区分）。</summary>
    private static KeyPress? BuildSimple(char final, int number) =>
        final switch
        {
            'A' => KeyPress.Named(KeyKind.UpArrow),
            'B' => KeyPress.Named(KeyKind.DownArrow),
            'C' => KeyPress.Named(KeyKind.RightArrow),
            'D' => KeyPress.Named(KeyKind.LeftArrow),
            'E' => KeyPress.Named(KeyKind.Clear),
            'H' => KeyPress.Named(KeyKind.Home),
            'F' => KeyPress.Named(KeyKind.End),
            'I' => KeyPress.Named(KeyKind.FocusIn),
            'O' => KeyPress.Named(KeyKind.FocusOut),
            'Z' => KeyPress.Named(KeyKind.BackTab, shift: true),
            '~' => number switch
            {
                1 => KeyPress.Named(KeyKind.Home),
                2 => KeyPress.Named(KeyKind.Insert),
                3 => KeyPress.Named(KeyKind.Delete),
                4 => KeyPress.Named(KeyKind.End),
                5 => KeyPress.Named(KeyKind.PageUp),
                6 => KeyPress.Named(KeyKind.PageDown),
                7 => KeyPress.Named(KeyKind.Home),
                8 => KeyPress.Named(KeyKind.End),
                11 => KeyPress.Named(KeyKind.F1),
                12 => KeyPress.Named(KeyKind.F2),
                13 => KeyPress.Named(KeyKind.F3),
                14 => KeyPress.Named(KeyKind.F4),
                15 => KeyPress.Named(KeyKind.F5),
                17 => KeyPress.Named(KeyKind.F6),
                18 => KeyPress.Named(KeyKind.F7),
                19 => KeyPress.Named(KeyKind.F8),
                20 => KeyPress.Named(KeyKind.F9),
                21 => KeyPress.Named(KeyKind.F10),
                23 => KeyPress.Named(KeyKind.F11),
                24 => KeyPress.Named(KeyKind.F12),
                _ => null,
            },
            // kitty 'u' 终点不在此处理 — ParseCsi 已拦截（HasLeadingNumber 门槛）全部进 ParseKittyCsiU
            // 完整版（含修饰位解码/防御），简版 'u' 分支（裸码点直接 ConvertFromUtf32）被取代
            _ => null,
        };

    /// <summary>消耗前 n 个字符并返回指定按键。</summary>
    private static bool Consume(ref ReadOnlySpan<char> buffer, int count, KeyPress key, out KeyPress result)
    {
        result = key;
        buffer = buffer[Math.Min(count, buffer.Length)..];
        return true;
    }

    internal static KeyPress NamedUnknown() => KeyPress.Named(KeyKind.Unknown);
}
