namespace NativeTui.Tests.Repl;

/// <summary>
/// 用户消息换行符渲染测试（TASK069 B-3 → TASK423 折行语义）：正文含 \n / \r\n 时不得被 WriteText 零宽吞并
/// （"a\nb" 曾渲染为 "ab" 无分隔）；默认折行开启下显式换行拆成独立正文行且续行对齐正文列
/// （旧单行折叠空格语义由 TASK423 开关 = 0 回退路径守护）。
/// </summary>
public sealed class UserMessageNewlineRenderTests
{
    /// <summary>换行符拆成独立正文行 — "a\nb" 首行 "❯ a"，第二行缩进对齐 "b"。</summary>
    [Fact]
    public void NewlineInText_RendersAsSpaceSeparator()
    {
        using var screen = new Screen(cols: 30, rows: 5);
        var item = new UserMessageItem("a\nb");
        item.Render(screen, new Rect(0, 1, 30, 3), Theme.Dark);

        Assert.Equal(new Rune('a'), screen[2, 2].Value);
        Assert.Equal(new Rune('b'), screen[3, 2].Value);
    }

    /// <summary>CRLF 归一 — "a\r\nb" 同样拆为两行（不保留 \r，不吞并）。</summary>
    [Fact]
    public void CrlfInText_RendersAsSingleSpaceSeparator()
    {
        using var screen = new Screen(cols: 30, rows: 5);
        var item = new UserMessageItem("a\r\nb");
        item.Render(screen, new Rect(0, 1, 30, 3), Theme.Dark);

        Assert.Equal(new Rune('a'), screen[2, 2].Value);
        Assert.Equal(new Rune('b'), screen[3, 2].Value);
    }
}
