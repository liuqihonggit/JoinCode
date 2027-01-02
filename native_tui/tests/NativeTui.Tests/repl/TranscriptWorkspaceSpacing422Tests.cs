namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK422 — transcript 全屏视图与工作区分栏留白门禁：
/// ① TranscriptRenderer 首行提示、行文本、卡片底色、选区铺底收敛到主列 gutter 内区，两侧 gutter 不着色；
/// ② gutter=0 时逐字节回退旧全出血布局；③ footer 起始列 max(gutter,2)，搜索光标位与 footer 对齐；
/// ④ WorkspaceRenderer 右侧面板文本右界在 PageGutterX>0 时内收 1 列，0 时回退 Cols-1。
/// 环境变量 JCC_TUI_PARAM_SPACING_PAGEGUTTERX 覆盖，try/finally 还原。
/// </summary>
public sealed class TranscriptWorkspaceSpacing422Tests
{
    private static readonly int WideCols = 80;
    private static readonly int WideRows = 6;

    /// <summary>在指定 PageGutterX 取值下执行动作（try/finally 还原环境变量，避免测试间污染）。</summary>
    private static void WithPageGutter(int gutter, Action action)
    {
        var envName = TuiParams.EnvNameOf("Spacing.PageGutterX");
        var previous = Environment.GetEnvironmentVariable(envName);
        Environment.SetEnvironmentVariable(envName, gutter.ToString());
        try
        {
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, previous);
        }
    }

    /// <summary>首行提示从 gutter 列起、右缘提示落在内区之内（默认 gutter=2，80 列不触发窄屏退化）。</summary>
    [Fact]
    public void Header_StartsAtGutter_AndHintsStayInsideInnerArea()
    {
        WithPageGutter(2, () =>
        {
            using var screen = new Screen(WideCols, WideRows);
            var data = new TranscriptScreenData(["● 正文"], 0, 4, new TranscriptFooterState());

            TranscriptRenderer.Render(screen, Theme.Dark, data);

            var gutter = TuiSpacing.EffectivePageGutterX(screen.Cols);
            Assert.Equal(2, gutter);
            Assert.Equal(new Rune(' '), screen[0, 0].Value);
            Assert.Equal("按", screen[0, gutter].Value.ToString());
            Assert.Equal(new Rune(' '), screen[0, screen.Cols - 1].Value);
        });
    }

    /// <summary>卡片底色只铺 gutter..Cols-gutter：两侧 gutter 不着色，内区左右两端都有底色。</summary>
    [Fact]
    public void CardBackground_PaintsOnlyInnerArea()
    {
        WithPageGutter(2, () =>
        {
            using var screen = new Screen(WideCols, WideRows);
            var data = new TranscriptScreenData(
                ["❯ 你好", "  ⎿  结果"],
                0,
                4,
                new TranscriptFooterState(),
                [TranscriptLineKind.User, TranscriptLineKind.ToolResult]);

            TranscriptRenderer.Render(screen, Theme.Dark, data);

            var gutter = TuiSpacing.EffectivePageGutterX(screen.Cols);
            Assert.Equal(Color.Default, BackgroundAt(screen, 1, 0));
            Assert.Equal(Color.Default, BackgroundAt(screen, 1, screen.Cols - 1));
            Assert.Equal(Theme.Dark.UserMessageBackground, BackgroundAt(screen, 1, gutter));
            Assert.Equal(Theme.Dark.UserMessageBackground, BackgroundAt(screen, 1, screen.Cols - gutter - 1));
            Assert.Equal(Color.Default, BackgroundAt(screen, 2, 0));
            Assert.Equal(Color.Default, BackgroundAt(screen, 2, screen.Cols - 1));
            Assert.Equal(Theme.Dark.ExpandedBlockBackground, BackgroundAt(screen, 2, gutter));
            Assert.Equal(Theme.Dark.ExpandedBlockBackground, BackgroundAt(screen, 2, screen.Cols - gutter - 1));
        });
    }

    /// <summary>gutter=0 回退旧全出血：首列/末列都铺底色，首行提示从 col 0 起。</summary>
    [Fact]
    public void GutterZero_FallsBackToFullBleed()
    {
        WithPageGutter(0, () =>
        {
            using var screen = new Screen(WideCols, WideRows);
            var data = new TranscriptScreenData(
                ["❯ 你好", "  ⎿  结果"],
                0,
                4,
                new TranscriptFooterState(),
                [TranscriptLineKind.User, TranscriptLineKind.ToolResult]);

            TranscriptRenderer.Render(screen, Theme.Dark, data);

            Assert.Equal(0, TuiSpacing.EffectivePageGutterX(screen.Cols));
            Assert.Equal(Theme.Dark.UserMessageBackground, BackgroundAt(screen, 1, 0));
            Assert.Equal(Theme.Dark.UserMessageBackground, BackgroundAt(screen, 1, screen.Cols - 1));
            Assert.Equal(Theme.Dark.ExpandedBlockBackground, BackgroundAt(screen, 2, 0));
            Assert.Equal(Theme.Dark.ExpandedBlockBackground, BackgroundAt(screen, 2, screen.Cols - 1));
            Assert.Equal("按", screen[0, 0].Value.ToString());
        });
    }

    /// <summary>footer 起始列 = max(gutter,2)：gutter=2 时落在 col 2，左缘 gutter 留空。</summary>
    [Fact]
    public void Footer_StartsAtMaxGutterTwo()
    {
        WithPageGutter(2, () =>
        {
            using var screen = new Screen(WideCols, WideRows);
            var data = new TranscriptScreenData(["● 正文"], 0, 4, new TranscriptFooterState());

            TranscriptRenderer.Render(screen, Theme.Dark, data);

            var footerRow = screen.Rows - 1;
            Assert.Equal(new Rune(' '), screen[footerRow, 0].Value);
            Assert.Equal("详", screen[footerRow, 2].Value.ToString());
        });
    }

    /// <summary>搜索栏光标位对齐 footer 起始列：col = 起始列 2 + 1（`/`）+ 查询显示宽。</summary>
    [Fact]
    public void CursorPos_SearchQuery_AlignsFooterStart()
    {
        var data = new TranscriptScreenData(
            [],
            0,
            4,
            new TranscriptFooterState { SearchQuery = "abc" });

        var pos = TranscriptRenderer.CursorPos(data, screenRows: 6);

        Assert.Equal(6, pos.Col);
        Assert.Equal(5, pos.Row);
    }

    /// <summary>工作区面板：PageGutterX>0 时长行文本不得写到内区右缘（右界内收 1 列，bound 为排他列）。</summary>
    [Fact]
    public void Workspace_RightEdgeInset_WhenGutterEnabled()
    {
        WithPageGutter(2, () =>
        {
            using var screen = new Screen(100, 12);
            var data = LongLineWorkspace();

            WorkspaceRenderer.Render(screen, Theme.Dark, 60, data);

            // right = Cols-2，排他 bound=98：col 98 不得写文本；末列 col 99 两侧场景都留空。
            Assert.Equal(new Rune(' '), screen[2, 98].Value);
            Assert.Equal(new Rune(' '), screen[2, 99].Value);
        });
    }

    /// <summary>工作区面板：PageGutterX=0 回退旧右界 Cols-1，长行可写到 col 98。</summary>
    [Fact]
    public void Workspace_RightEdgeFallsBack_WhenGutterZero()
    {
        WithPageGutter(0, () =>
        {
            using var screen = new Screen(100, 12);
            var data = LongLineWorkspace();

            WorkspaceRenderer.Render(screen, Theme.Dark, 60, data);

            // right = Cols-1，排他 bound=99：col 98 可被长行写到。
            Assert.NotEqual(new Rune(' '), screen[2, 98].Value);
        });
    }

    /// <summary>构造单行超长文档工作区投影（面板宽度折行由控制器负责，渲染层只受 rightBound 裁剪）。</summary>
    private static WorkspaceScreenData LongLineWorkspace() =>
        new(
            ["f.txt"],
            0,
            "f.txt",
            WorkspaceTabKind.Document,
            [string.Concat(Enumerable.Repeat("0123456789", 10))],
            null,
            null,
            0,
            0);

    private static Color BackgroundAt(Screen screen, int row, int col) =>
        screen.Styles.Get(screen[row, col].StyleId).Background;
}
