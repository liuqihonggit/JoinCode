namespace NativeTui.Core.Repl;

/// <summary>按职责从 KeyPressParser.cs 提取。</summary>
internal static class KeyPressMouseParser {
    /// <summary>
    /// SGR 鼠标解码（DECSET 1006）：ESC[&lt;b;x;y M/m — 终点 M=按下 m=释放。
    /// b 位掩码（基准 parse-keypress.ts:573-575 ParsedMouse.button 注释 + :678-684 滚轮分支）：
    /// bit0-1 按钮（0=左 1=中 2=右 3=无按钮）、bit2(0x04)=Shift、bit3(0x08)=Meta、bit4(0x10)=Ctrl、
    /// bit5(0x20)=移动/拖拽、bit6(0x40)=滚轮（低 2 位定方向 — 0x43 掩码判定忽略修饰位：
    /// 64=上 65=下基准 :683-684，66/67 横滚为 SGR 规范扩展显式建模）。
    /// 坐标 1-based → 0-based（基准 events/click-event.ts:11-12 0-indexed 消费语义）。
    /// 不完整前缀（final 未到）false 不消耗（跨 chunk 攒齐，现有契约）；
    /// 非法形态（分号数≠2/空段/非数字/溢出/坐标&lt;1）整体含 final 吞 Unknown 防泄漏。
    /// </summary>
    internal static bool ParseSgrMouse(ref ReadOnlySpan<char> buffer, out KeyPress key)
    {
        var rest = buffer[3..];
        var i = 0;
        var semicolons = 0;
        while (i < rest.Length && (char.IsDigit(rest[i]) || rest[i] == ';'))
        {
            if (rest[i] == ';')
            {
                semicolons++;
            }

            i++;
        }

        var finalIndex = i;
        while (finalIndex < rest.Length && rest[finalIndex] is >= '\u0020' and <= '\u003f')
        {
            finalIndex++;
        }

        if (finalIndex == rest.Length)
        {
            // 参数/intermediate 区未闭合（final 未到）— 不完整前缀，等待更多输入
            key = KeyPressParser.NamedUnknown();
            return false;
        }

        var final = rest[finalIndex];
        // 合法 CSI final 属于序列整体吞掉；控制字符不消费，保留其后的 ESC 供下一轮恢复解析。
        var consumeFinal = final is >= '\u0040' and <= '\u007e';
        var consumed = 3 + finalIndex + (consumeFinal ? 1 : 0);
        key = finalIndex == i && final is 'M' or 'm' && semicolons == 2
            ? DecodeSgrParams(rest[..i], final)
            : KeyPressParser.NamedUnknown();
        buffer = buffer[consumed..];
        return true;
    }
    /// <summary>SGR 参数区（"b;x;y"）+ 终点 → 鼠标 KeyPress；段非法（空/非数字/溢出→-1）或坐标&lt;1（SGR 1-based 最小 1，0 为畸形）吞 Unknown — 外部畸形输入不可击穿读线程。</summary>
    internal static KeyPress DecodeSgrParams(ReadOnlySpan<char> @params, char final)
    {
        var firstSemi = @params.IndexOf(';');
        var secondSemi = @params.LastIndexOf(';');
        var b = KeyPressKittyParser.ParseSegment(@params[..firstSemi]);
        var x = KeyPressKittyParser.ParseSegment(@params[(firstSemi + 1)..secondSemi]);
        var y = KeyPressKittyParser.ParseSegment(@params[(secondSemi + 1)..]);

        if (b < 0 || x < 1 || y < 1)
        {
            return KeyPressParser.NamedUnknown();
        }

        var mouse = new MouseEvent(
            SgrMouseKind(b, final),
            SgrButton(b),
            x - 1,
            y - 1,
            (b & 0x04) != 0,
            (b & 0x08) != 0,
            (b & 0x10) != 0);
        return new KeyPress(KeyKind.Mouse, string.Empty, Mouse: mouse);
    }
    /// <summary>SGR b 码 → 事件种类：滚轮优先（0x43 掩码判方向忽略修饰位，基准 :683-684 — 修饰滚轮 button=80 仍识别）；
    /// 次终点 Release；motion 位 0x20 区分 Drag（按钮位 0-2）/Move（按钮位 3）；其余 Press。</summary>
    internal static MouseKind SgrMouseKind(int b, char final) =>
        (b & 0x40) != 0
            ? (b & 0x43) switch
            {
                0x40 => MouseKind.WheelUp,
                0x41 => MouseKind.WheelDown,
                0x42 => MouseKind.WheelLeft,
                _ => MouseKind.WheelRight,
            }
            : final == 'm'
                ? MouseKind.Release
                : (b & 0x20) != 0
                    ? (b & 3) == 3 ? MouseKind.Move : MouseKind.Drag
                    : MouseKind.Press;
    /// <summary>SGR b 码 → 按钮（低 2 位映射；3=无按钮占位 Left — 滚轮/Move 事件无按钮语义）。</summary>
    internal static MouseButton SgrButton(int b) =>
        (b & 3) switch
        {
            1 => MouseButton.Middle,
            2 => MouseButton.Right,
            _ => MouseButton.Left,
        };
}
