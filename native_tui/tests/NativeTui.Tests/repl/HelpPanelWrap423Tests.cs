namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK423 — HelpPanel 长键位说明按宽度折行与动态高度：
/// - HelpPanel.WrapLongLines=1（默认）：Lines 每行按面板可用显示列宽（扣除左右内缩/右界，宽字符 2 列）经
///   TranscriptLines.Wrap 软折，Render 与 HeightFor 严格同源；窄屏（40 列）完整显示长说明、不溢出不压叠；
/// - =0：回退旧静态 Lines.Length+1=12 行、单行右缘裁剪；
/// - 标题/边框/TASK422 DialogPaddingX 内缩保持不变；ReplView TailHeightOf 与 HelpHeight 按主列宽同步。
/// </summary>
public sealed class HelpPanelWrap423Tests
{
    /// <summary>折行开关环境变量覆盖作用域（退出还原原值）。</summary>
    private static IDisposable WrapSwitch(int value)
    {
        var name = TuiParams.EnvNameOf("HelpPanel.WrapLongLines");
        var previous = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value.ToString());
        return new EnvScope(name, previous);
    }

    /// <summary>环境变量还原作用域。</summary>
    private sealed class EnvScope(string name, string? previous) : IDisposable
    {
        /// <summary>退出作用域还原环境变量。</summary>
        public void Dispose() => Environment.SetEnvironmentVariable(name, previous);
    }

    /// <summary>40/60/80 列下 HeightFor 与 Render 实际写入行数一致（测高与渲染同源不漂移）。</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    [InlineData(80)]
    public void HeightFor_MatchesRenderedBodyRows(int cols)
    {
        var height = HelpPanel.HeightFor(cols);
        using var screen = new Screen(cols, height);
        new HelpPanel().Render(screen, new Rect(0, 0, cols, height), Theme.Dark);

        var nonEmptyRows = 0;
        for (var row = 1; row < height; row++)
        {
            if (RowText.Of(screen, row, 0, cols).TrimEnd().Length > 0)
            {
                nonEmptyRows++;
            }
        }

        // 边框 1 行不计入循环；标题行 + 全部正文折行 = 非空行。
        Assert.Equal(height - 1, nonEmptyRows);
    }

    /// <summary>窄屏（40 列）：折行后长键位说明完整可达，拼装文本不丢字；无内容越过右界。</summary>
    [Fact]
    public void NarrowScreen_LongLine_CompleteText_NoOverflow()
    {
        var cols = 40;
        var height = HelpPanel.HeightFor(cols);
        using var screen = new Screen(cols, height);
        new HelpPanel().Render(screen, new Rect(0, 0, cols, height), Theme.Dark);

        var assembled = new StringBuilder();
        for (var row = 2; row < height; row++)
        {
            assembled.Append(RowText.Of(screen, row, 0, cols).TrimEnd());
        }

        var assembledTrim = assembled.ToString().Replace(" ", string.Empty, StringComparison.Ordinal);
        for (var i = 1; i < HelpPanel.Lines.Length; i++)
        {
            var source = HelpPanel.Lines[i].Replace(" ", string.Empty, StringComparison.Ordinal);
            Assert.Contains(source, assembledTrim);
        }

        // 右界 = cols - DialogPaddingX（exclusive）：末列不得落任何正文内容。
        var rightBound = cols - TuiSpacing.DialogPaddingX;
        for (var row = 2; row < height; row++)
        {
            for (var col = rightBound; col < cols; col++)
            {
                Assert.Equal(Cell.Blank, screen[row, col]);
            }
        }
    }

    /// <summary>各宽度下每个折行段的显示列宽不超可用列宽（宽字符按 2 列计量，不被腰斩）。</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    [InlineData(80)]
    public void WrappedSegments_RespectDisplayWidth(int cols)
    {
        var available = Math.Max(1, cols - 2 - 2 * TuiSpacing.DialogPaddingX);
        for (var i = 1; i < HelpPanel.Lines.Length; i++)
        {
            foreach (var segment in TranscriptLines.Wrap(HelpPanel.Lines[i], available))
            {
                Assert.True(RuneWidth.OfText(segment) <= available, $"段 '{segment}' 超出可用 {available} 列");
            }
        }
    }

    /// <summary>开关 0：回退旧静态 12 行（Height/HeightFor 均不随宽度变），正文单行右缘裁剪、长行尾部不可达。</summary>
    [Fact]
    public void SwitchOff_FallsBackToOldStaticHeight_AndRightClip()
    {
        using var wrapOff = WrapSwitch(0);

        Assert.Equal(HelpPanel.Lines.Length + 1, HelpPanel.Height);
        Assert.Equal(HelpPanel.Lines.Length + 1, HelpPanel.HeightFor(40));
        Assert.Equal(12, HelpPanel.Height);

        var cols = 40;
        using var screen = new Screen(cols, HelpPanel.Height);
        new HelpPanel().Render(screen, new Rect(0, 0, cols, HelpPanel.Height), Theme.Dark);

        // 最长行（鼠标/滚轮…）位于旧布局第 7 行；旧裁剪下其尾部「拖拽复制」不出现在窄屏。
        var mouseRow = RowText.Of(screen, 7, 0, cols);
        Assert.DoesNotContain("拖拽复制", mouseRow);
    }

    /// <summary>折行开启时标题行/顶边框/padding 内缩与 TASK418/TASK422 形态保持一致。</summary>
    [Fact]
    public void TitleBorderAndPadding_Preserved()
    {
        var cols = 80;
        var height = HelpPanel.HeightFor(cols);
        using var screen = new Screen(cols, height);
        new HelpPanel().Render(screen, new Rect(0, 0, cols, height), Theme.Dark);

        Assert.Equal(new string('─', cols), RowText.Of(screen, 0, 0, cols));

        var titleStyle = screen.Styles.Get(screen[1, 2].StyleId);
        Assert.True(titleStyle.Bold);
        Assert.Equal(Theme.Dark.Permission, titleStyle.Foreground);
        Assert.Contains("快捷键与交互", RowText.Of(screen, 1, 2, 20));

        // 正文首行起于列 2 + DialogPaddingX（pad=1 → 3），首列留空。
        Assert.Equal(new Rune(' '), screen[2, 0].Value);
    }

    /// <summary>ReplView TailHeightOf 与 HelpHeight 按主列宽同步：打开面板的尾高差 = HelpPanel.HeightFor(列宽)。</summary>
    [Fact]
    public void ReplView_TailHeightOf_HelpHeightSynchronized()
    {
        var closed40 = new ReplView { Footer = new FooterState { Mode = PermissionMode.Auto } }.TailHeightOf(40);
        var open40 = new ReplView { HelpOpen = true, Footer = new FooterState { Mode = PermissionMode.Auto } }.TailHeightOf(40);
        var width40 = ConversationColumnLayout.Resolve(40, hasWorkspacePane: false).Width;
        Assert.Equal(HelpPanel.HeightFor(width40), open40 - closed40);

        var closed80 = new ReplView { Footer = new FooterState { Mode = PermissionMode.Auto } }.TailHeightOf(80);
        var open80 = new ReplView { HelpOpen = true, Footer = new FooterState { Mode = PermissionMode.Auto } }.TailHeightOf(80);
        var width80 = ConversationColumnLayout.Resolve(80, hasWorkspacePane: false).Width;
        Assert.Equal(HelpPanel.HeightFor(width80), open80 - closed80);
    }
}
