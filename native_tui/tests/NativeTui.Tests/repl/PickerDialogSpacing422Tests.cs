namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK422 C 组 — 选择器/对话框留白专项测试（QuickOpen / SessionPicker / GlobalSearch / ModelPicker / HelpPanel）：
/// 默认 pad=1 时标题/副标题/查询行/列表行/溢出行/effort 行/快捷键行/空态提示整体内缩 1 列、右界同步收窄；
/// 焦点行背景条仍铺满整帧；环境变量把 Spacing.DialogPaddingX 置 0 时逐字节回退旧列位旧右界。
/// 覆盖：左缘起列位、焦点 ❯ 列位、名称/元数据列位、背景条覆盖、右缘不贴末列、pad=0 回退。
/// </summary>
public sealed class PickerDialogSpacing422Tests
{
    // ---- QuickOpenDialog ----

    /// <summary>默认 pad=1：标题/焦点行内缩 1 列，首列留空；焦点行背景条仍铺满整帧。</summary>
    [Fact]
    public void QuickOpen_DefaultPad_ContentInset_BarStillFullFrame()
    {
        using var screen = new Screen(cols: 40, rows: 10);
        var dialog = new QuickOpenDialog(["README.md", "src/Program.cs", "docs/adr/0137.md"]);
        dialog.Render(screen, new Rect(0, 0, 40, 10), Theme.Dark);

        // 标题行首列留空，文本内缩 1 列。
        Assert.Equal(new Rune(' '), screen[2, 0].Value);
        Assert.Equal("  快速打开", RowText.Of(screen, 2, 0, 40).TrimEnd());

        // 焦点行：❯ 起于 col1，首列空白；背景条铺满 col0..col39。
        Assert.Equal(new Rune(' '), screen[5, 0].Value);
        Assert.Equal(new Rune('❯'), screen[5, 1].Value);
        Assert.Equal(Theme.Dark.SelectionBg, screen.Styles.Get(screen[5, 0].StyleId).Background);
        Assert.Equal(Theme.Dark.SelectionBg, screen.Styles.Get(screen[5, 39].StyleId).Background);

        // 非焦点行同样内缩 1 列。
        Assert.Equal("   src/Program.cs", RowText.Of(screen, 6, 0, 40).TrimEnd());
    }

    /// <summary>pad=0：逐字节回退旧布局 — ❯ 贴 col0，标题/列表行无额外内缩。</summary>
    [Fact]
    public void QuickOpen_PadZero_FallsBackToOldLayout()
    {
        using var padOff = DialogPadScope(0);
        using var screen = new Screen(cols: 40, rows: 10);
        var dialog = new QuickOpenDialog(["README.md", "src/Program.cs"]);
        dialog.Render(screen, new Rect(0, 0, 40, 10), Theme.Dark);

        Assert.Equal(" 快速打开", RowText.Of(screen, 2, 0, 40).TrimEnd());
        Assert.Equal(new Rune('❯'), screen[5, 0].Value);
        Assert.Equal("❯ README.md", RowText.Of(screen, 5, 0, 40).TrimEnd());
        Assert.Equal("  src/Program.cs", RowText.Of(screen, 6, 0, 40).TrimEnd());
    }

    /// <summary>默认 pad=1：超宽路径截断后不贴右缘 — 末列保持空白。</summary>
    [Fact]
    public void QuickOpen_DefaultPad_LongPathDoesNotTouchLastColumn()
    {
        using var screen = new Screen(cols: 30, rows: 10);
        var longPath = "src/very/deeply/nested/directory/structure/LongFileName.cs";
        var dialog = new QuickOpenDialog([longPath]);
        dialog.Render(screen, new Rect(0, 0, 30, 10), Theme.Dark);

        Assert.Equal(new Rune(' '), screen[5, 29].Value);
    }

    // ---- ModelPickerDialog（直接走 RenderModelListRow helper）----

    /// <summary>默认 pad=1：焦点行 ❯ 起于 col1、名称起于 col6；背景条铺满整帧。</summary>
    [Fact]
    public void ModelPicker_DefaultPad_IndicatorAndNameInset_BarFullFrame()
    {
        using var screen = new Screen(cols: 60, rows: 4);
        MessageRenderer.RenderModelListRow(
            screen, new Rect(0, 0, 60, 1), Theme.Dark, 0, "GPT Mini",
            isCurrent: false, focused: true);

        Assert.Equal(new Rune(' '), screen[0, 0].Value);
        Assert.Equal(new Rune('❯'), screen[0, 1].Value);
        Assert.Equal("GPT Mini", RowText.Of(screen, 0, 6, 8));
        var selection = Theme.Dark.SelectionBg;
        Assert.Equal(selection, screen.Styles.Get(screen[0, 0].StyleId).Background);
        Assert.Equal(selection, screen.Styles.Get(screen[0, 59].StyleId).Background);
    }

    /// <summary>pad=0：旧列位 — ❯ 贴 col0、名称起于 col5；背景条仍铺满整帧。</summary>
    [Fact]
    public void ModelPicker_PadZero_OldIndicatorAndNameColumns()
    {
        using var padOff = DialogPadScope(0);
        using var screen = new Screen(cols: 60, rows: 4);
        MessageRenderer.RenderModelListRow(
            screen, new Rect(0, 0, 60, 1), Theme.Dark, 0, "GPT Mini",
            isCurrent: false, focused: true);

        Assert.Equal(new Rune('❯'), screen[0, 0].Value);
        Assert.Equal("GPT Mini", RowText.Of(screen, 0, 5, 8));
    }

    // ---- HelpPanel ----

    /// <summary>默认 pad=1：标题字符起于 col2，键位行起于 col3。</summary>
    [Fact]
    public void HelpPanel_DefaultPad_TitleAndBodyInset()
    {
        using var screen = new Screen(cols: 80, rows: HelpPanel.Height);
        new HelpPanel().Render(screen, new Rect(0, 0, 80, HelpPanel.Height), Theme.Dark);

        Assert.Contains("快捷键与交互", RowText.Of(screen, 1, 2, 20));
        Assert.Contains("enter  发送", RowText.Of(screen, 3, 3, 40));
    }

    /// <summary>pad=0：键位行回到旧列 col2。</summary>
    [Fact]
    public void HelpPanel_PadZero_BodyAtOldColumn()
    {
        using var padOff = DialogPadScope(0);
        using var screen = new Screen(cols: 80, rows: HelpPanel.Height);
        new HelpPanel().Render(screen, new Rect(0, 0, 80, HelpPanel.Height), Theme.Dark);

        Assert.Contains("enter  发送", RowText.Of(screen, 3, 2, 40));
    }

    // ---- GlobalSearchDialog ----

    /// <summary>默认 pad=1：结果行 ❯ 起于 col1，footer 行内缩 1 列。</summary>
    [Fact]
    public async Task GlobalSearch_DefaultPad_ResultAndFooterInset()
    {
        var dialog = new GlobalSearchDialog(Path.GetTempPath(), new FakeSource([new SearchMatch("a.ts", 7, "const x")]));
        await dialog.BeginSearchAsync("abc");

        using var screen = new Screen(cols: 40, rows: 8);
        dialog.Render(screen, new Rect(0, 0, 40, 8), Theme.Dark);

        Assert.Equal(new Rune(' '), screen[5, 0].Value);
        Assert.Equal(new Rune('❯'), screen[5, 1].Value);
        Assert.Equal($"  {GlobalSearchDialog.FooterText}", RowText.Of(screen, 7, 0, 40).TrimEnd());
    }

    /// <summary>pad=0：结果行 ❯ 贴 col0，footer 回退旧 1 缩进。</summary>
    [Fact]
    public async Task GlobalSearch_PadZero_OldColumns()
    {
        using var padOff = DialogPadScope(0);
        var dialog = new GlobalSearchDialog(Path.GetTempPath(), new FakeSource([new SearchMatch("a.ts", 7, "const x")]));
        await dialog.BeginSearchAsync("abc");

        using var screen = new Screen(cols: 40, rows: 8);
        dialog.Render(screen, new Rect(0, 0, 40, 8), Theme.Dark);

        Assert.Equal(new Rune('❯'), screen[5, 0].Value);
        Assert.Equal($" {GlobalSearchDialog.FooterText}", RowText.Of(screen, 7, 0, 40).TrimEnd());
    }

    // ---- SessionPickerDialog ----

    /// <summary>默认 pad=1：元数据副行前缀起于 col5（旧 col4 + pad）。</summary>
    [Fact]
    public void SessionPicker_DefaultPad_MetadataPrefixInset()
    {
        var items = new[]
        {
            new SessionPickerItem("8f2a1c9d", "fix login redirect", "3 分钟前 · main · 12 条消息"),
        };
        using var screen = new Screen(cols: 60, rows: 20);
        var dialog = new SessionPickerDialog(items, "选择会话", terminalRows: 20);
        dialog.Render(screen, new Rect(0, 0, 60, 20), Theme.Dark);

        Assert.Contains("[8f2a1c9d]", RowText.Of(screen, 6, 5, 20));
    }

    /// <summary>pad=0：元数据副行前缀回到旧列 col4。</summary>
    [Fact]
    public void SessionPicker_PadZero_MetadataPrefixOldColumn()
    {
        using var padOff = DialogPadScope(0);
        var items = new[]
        {
            new SessionPickerItem("8f2a1c9d", "fix login redirect", "3 分钟前 · main · 12 条消息"),
        };
        using var screen = new Screen(cols: 60, rows: 20);
        var dialog = new SessionPickerDialog(items, "选择会话", terminalRows: 20);
        dialog.Render(screen, new Rect(0, 0, 60, 20), Theme.Dark);

        Assert.Contains("[8f2a1c9d]", RowText.Of(screen, 6, 4, 20));
    }

    /// <summary>TASK422 — Spacing.DialogPaddingX 环境变量覆盖作用域（退出还原原值）。</summary>
    private static IDisposable DialogPadScope(int value)
    {
        var name = TuiParams.EnvNameOf("Spacing.DialogPaddingX");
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

    /// <summary>假搜索源 — 预设结果流注入（与 GlobalSearchDialogTests 同构）。</summary>
    private sealed class FakeSource : ISearchSource
    {
        private readonly SearchMatch[] _matches;

        /// <summary>创建假源 — matches 预设流。</summary>
        public FakeSource(SearchMatch[] matches) => _matches = matches;

        /// <summary>可用标记。</summary>
        public bool IsAvailable => true;

        /// <summary>流式产出预设结果。</summary>
        public async IAsyncEnumerable<SearchMatch> ExecuteAsync(
            string rootPath,
            string query,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var match in _matches)
            {
                yield return match;
            }

            await Task.CompletedTask;
        }
    }
}
