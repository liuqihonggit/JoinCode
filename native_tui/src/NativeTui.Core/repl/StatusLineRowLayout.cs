namespace NativeTui.Core.Repl;

/// <summary>
/// 状态栏行对齐布局 — 纯函数：按 <see cref="StatusLineAlign"/> 把自定义状态行文本（或 spread 分段）
/// 落到帧内列位。宽字符按 <see cref="RuneWidth"/> 显示列宽计；spread 在窄屏/单段/段间空隙为 0
/// 时降级原顺序紧凑拼接（不截断、不越界）。
/// <para>消费点：FooterBar 行 2 起自定义状态行；测试直接覆盖布局算法。</para>
/// </summary>
public static class StatusLineRowLayout
{
    /// <summary>spread 分段分隔符（模板内 `|` 仅在 spread 模式下作为段边界，其余模式原样保留）。</summary>
    public const char SpreadSeparator = '|';

    /// <summary>解析对齐取值；null/空/非法值回退 <see cref="StatusLineAlign.Right"/>（旧行为）。</summary>
    public static StatusLineAlign Parse(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "left" => StatusLineAlign.Left,
        "center" => StatusLineAlign.Center,
        "spread" => StatusLineAlign.Spread,
        _ => StatusLineAlign.Right,
    };

    /// <summary>
    /// 按对齐方式布局状态行；返回 (文本段, 起始列) 列表（非 spread 恒为单段；spread 为各段列位）。
    /// </summary>
    /// <param name="text">状态行文本（非空 — 调用方已过滤空段）。</param>
    /// <param name="align">对齐方式。</param>
    /// <param name="frameX">帧左缘列（含）。</param>
    /// <param name="frameRight">帧右缘列（不含）。</param>
    public static IReadOnlyList<(string Text, int Col)> Layout(string text, StatusLineAlign align, int frameX, int frameRight)
    {
        var frameWidth = frameRight - frameX;
        switch (align)
        {
            case StatusLineAlign.Left:
                return [(text, frameX)];
            case StatusLineAlign.Center:
                var width = RuneWidth.OfText(text);
                return [(text, frameX + Math.Max(0, (frameWidth - width) / 2))];
            case StatusLineAlign.Spread:
                return LayoutSpread(text, frameX, frameRight, frameWidth);
            default:
                var rightWidth = RuneWidth.OfText(text);
                return [(text, Math.Max(frameX, frameRight - rightWidth))];
        }
    }

    /// <summary>spread 均布：`|` 分段（去空白、去空段）后把剩余宽度摊到段间空隙；不可均布时紧凑拼接右对齐。</summary>
    private static IReadOnlyList<(string Text, int Col)> LayoutSpread(string text, int frameX, int frameRight, int frameWidth)
    {
        var segments = text.Split(SpreadSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static segment => segment.Trim())
            .Where(static segment => segment.Length > 0)
            .ToArray();
        if (segments.Length < 2)
        {
            return FallbackCompact(text, segments, frameX, frameRight);
        }

        var widths = segments.Select(static segment => RuneWidth.OfText(segment)).ToArray();
        var totalWidth = widths.Sum();
        if (totalWidth >= frameWidth)
        {
            return FallbackCompact(text, segments, frameX, frameRight);
        }

        var gaps = segments.Length - 1;
        var free = frameWidth - totalWidth;
        var gap = free / gaps;
        if (gap <= 0)
        {
            return FallbackCompact(text, segments, frameX, frameRight);
        }

        // 余数摊到前几个间隔：首段贴帧左缘、末段贴帧右缘，不产生越界列
        var remainder = free % gaps;
        var result = new List<(string Text, int Col)>(segments.Length);
        var col = frameX;
        for (var i = 0; i < segments.Length; i++)
        {
            result.Add((segments[i], col));
            col += widths[i] + gap + (i < remainder ? 1 : 0);
        }

        return result;
    }

    /// <summary>窄屏降级：段间无空隙可摊时优先按原顺序单空格紧凑拼接；连单空格也放不下时
    /// 去掉段间空格再试（尽量保留全部段不截断），仍越界交给渲染层右对齐裁剪；段全空时回退原文。</summary>
    private static IReadOnlyList<(string Text, int Col)> FallbackCompact(string text, string[] segments, int frameX, int frameRight)
    {
        var frameWidth = frameRight - frameX;
        var compact = segments.Length > 0 ? string.Join(' ', segments) : text;
        var width = RuneWidth.OfText(compact);
        if (segments.Length > 1 && width > frameWidth)
        {
            var dense = string.Concat(segments);
            if (RuneWidth.OfText(dense) < width)
            {
                compact = dense;
                width = RuneWidth.OfText(compact);
            }
        }

        return [(compact, Math.Max(frameX, frameRight - width))];
    }
}
