namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK418 — 选择器命中加粗高亮 + 焦点行背景条 + HelpPanel 描边测试：
/// FuzzyMatcher.MatchPositions 与 Match 打分同源（有序子序列 / 无匹配空集 / 大小写不敏感 / 空查询）；
/// QuickOpen / SessionPicker / GlobalSearch / ModelPicker 行渲染命中字符 Bold=true 且文本不变；
/// 开关关时回退旧样式；焦点行整行 SelectionBg 背景覆盖首列到 frame.Right-1；HelpPanel 顶边框 + 标题行。
/// </summary>
public sealed class PickerHighlight418Tests
{
    // ---- FuzzyMatcher.MatchPositions ----

    /// <summary>有序子序列 — 位置升序、逐字符折叠匹配，且与 Match 正分同源。</summary>
    [Fact]
    public void MatchPositions_OrderedSubsequence_MatchesScore()
    {
        const string query = "acs";
        const string path = "src/App.cs";

        var positions = FuzzyMatcher.MatchPositions(query, path);

        Assert.Equal(query.Length, positions.Count);
        Assert.Equal(FuzzyMatcher.Match(query, path) > FuzzyMatcher.ScoreNoMatch, positions.Count > 0);
        for (var i = 1; i < positions.Count; i++)
        {
            Assert.True(positions[i] > positions[i - 1]);
        }

        for (var i = 0; i < query.Length; i++)
        {
            Assert.Equal(char.ToLowerInvariant(query[i]), char.ToLowerInvariant(path[positions[i]]));
        }
    }

    /// <summary>子序列不满足 — 空集（字符缺失或顺序颠倒）。</summary>
    [Fact]
    public void MatchPositions_NoMatch_ReturnsEmpty()
    {
        Assert.Empty(FuzzyMatcher.MatchPositions("xyz", "src/App.cs"));
        Assert.Empty(FuzzyMatcher.MatchPositions("ba", "ab"));
    }

    /// <summary>大小写不敏感 — 折叠比较，同构查询非空命中。</summary>
    [Fact]
    public void MatchPositions_IsCaseInsensitive()
    {
        Assert.Equal(3, FuzzyMatcher.MatchPositions("ABC", "abc").Count);
        Assert.Equal(2, FuzzyMatcher.MatchPositions("Sh", "ReplShell.cs").Count);
    }

    /// <summary>空查询 / 空路径 — 空集（空查询全匹配语义不产生位置高亮）。</summary>
    [Fact]
    public void MatchPositions_EmptyQueryOrPath_ReturnsEmpty()
    {
        Assert.Empty(FuzzyMatcher.MatchPositions(string.Empty, "src/App.cs"));
        Assert.Empty(FuzzyMatcher.MatchPositions("a", string.Empty));
    }

    /// <summary>中文路径 — 跨目录子序列有序命中。</summary>
    [Fact]
    public void MatchPositions_ChinesePath_SubsequenceOrdered()
    {
        var path = "src/服务/配置.json";
        var positions = FuzzyMatcher.MatchPositions("配置", path);
        Assert.Equal(2, positions.Count);
        Assert.True(positions[1] > positions[0]);
        Assert.Equal("配", path[positions[0]].ToString());
        Assert.Equal("置", path[positions[1]].ToString());
    }

    // ---- QuickOpen 命中高亮 + 焦点行背景 ----

    /// <summary>命中字符逐段 Bold；未命中段不加粗；写出文本与路径原文一致。</summary>
    [Fact]
    public void QuickOpen_MatchedChars_BoldHighlighted()
    {
        using var screen = new Screen(cols: 40, rows: 10);
        var dialog = new QuickOpenDialog(["src/App.cs"]);
        foreach (var ch in "app")
        {
            dialog.TryHandleKey(KeyPress.Char(ch.ToString()));
        }

        dialog.Render(screen, new Rect(0, 0, 40, 10), Theme.Dark);

        var positions = FuzzyMatcher.MatchPositions("app", "src/App.cs");
        Assert.Equal(new[] { 4, 5, 6 }, positions);
        // TASK422 pad=1：名称列整体 +1（col3）。
        var nameCol = 3;
        foreach (var pos in positions)
        {
            Assert.True(screen.Styles.Get(screen[5, nameCol + pos].StyleId).Bold);
        }

        Assert.False(screen.Styles.Get(screen[5, nameCol].StyleId).Bold);
        Assert.Equal("src/App.cs", RowText.Of(screen, 5, nameCol, 10));
    }

    /// <summary>开关关 — 整行回退旧样式（无 Bold 叠加）。</summary>
    [Fact]
    public void QuickOpen_HighlightSwitchOff_FallsBackPlain()
    {
        using var highlightOff = ParamSwitch("Picker.MatchBoldHighlight", 0);
        using var screen = new Screen(cols: 40, rows: 10);
        var dialog = new QuickOpenDialog(["src/App.cs"]);
        foreach (var ch in "app")
        {
            dialog.TryHandleKey(KeyPress.Char(ch.ToString()));
        }

        dialog.Render(screen, new Rect(0, 0, 40, 10), Theme.Dark);

        var positions = FuzzyMatcher.MatchPositions("app", "src/App.cs");
        foreach (var pos in positions)
        {
            Assert.False(screen.Styles.Get(screen[5, 3 + pos].StyleId).Bold);
        }

        Assert.Equal("src/App.cs", RowText.Of(screen, 5, 3, 10));
    }

    /// <summary>焦点行整行铺 SelectionBg（首列到 frame.Right-1 空白单元同底色）；非焦点行背景默认；文本不变。</summary>
    [Fact]
    public void QuickOpen_FocusRowBackground_FillsWholeRow()
    {
        using var screen = new Screen(cols: 40, rows: 10);
        var dialog = new QuickOpenDialog(["README.md", "src/Program.cs"]);

        dialog.Render(screen, new Rect(0, 0, 40, 10), Theme.Dark);

        for (var col = 0; col < 40; col++)
        {
            Assert.Equal(Theme.Dark.SelectionBg, screen.Styles.Get(screen[5, col].StyleId).Background);
            Assert.Equal(Color.Default, screen.Styles.Get(screen[6, col].StyleId).Background);
        }

        Assert.Equal(" ❯ README.md", RowText.Of(screen, 5, 0, 40).TrimEnd());
        Assert.Equal("   src/Program.cs", RowText.Of(screen, 6, 0, 40).TrimEnd());
    }

    /// <summary>背景开关关 — 焦点行不铺底色（仅前景色）。</summary>
    [Fact]
    public void QuickOpen_FocusRowBackgroundSwitchOff_NoBackground()
    {
        using var backgroundOff = ParamSwitch("Picker.FocusRowBackground", 0);
        using var screen = new Screen(cols: 40, rows: 10);
        var dialog = new QuickOpenDialog(["README.md"]);

        dialog.Render(screen, new Rect(0, 0, 40, 10), Theme.Dark);

        for (var col = 0; col < 40; col++)
        {
            Assert.Equal(Color.Default, screen.Styles.Get(screen[5, col].StyleId).Background);
        }
    }

    // ---- SessionPicker 命中高亮 ----

    /// <summary>标题命中字符 Bold；标题原文不变；副行元数据 dim 不受影响。</summary>
    [Fact]
    public void SessionPicker_MatchedTitleChars_BoldHighlighted()
    {
        var items = new[]
        {
            new SessionPickerItem("8f2a1c9d", "fix login redirect", "3 分钟前 · main · 12 条消息"),
        };
        using var screen = new Screen(cols: 60, rows: 20);
        var dialog = new SessionPickerDialog(items, "选择会话", terminalRows: 20);
        foreach (var ch in "login")
        {
            dialog.TryHandleKey(KeyPress.Char(ch.ToString()));
        }

        dialog.Render(screen, new Rect(0, 0, 60, 20), Theme.Dark);

        var positions = FuzzyMatcher.MatchPositions("login", "fix login redirect");
        Assert.Equal(new[] { 4, 5, 6, 7, 8 }, positions);
        // TASK422 pad=1：标题列整体 +1（col3）。
        var titleCol = 3;
        foreach (var pos in positions)
        {
            Assert.True(screen.Styles.Get(screen[5, titleCol + pos].StyleId).Bold);
        }

        Assert.Equal("fix login redirect", RowText.Of(screen, 5, titleCol, 18));
        Assert.False(screen.Styles.Get(screen[6, titleCol].StyleId).Bold);
    }

    // ---- GlobalSearch 子串高亮 + 焦点行背景 ----

    /// <summary>行文本子串命中区间 Bold；文件:行号 dim；整行文本不变。</summary>
    [Fact]
    public async Task GlobalSearch_SubstringMatchedText_BoldHighlighted()
    {
        var match = new SearchMatch("a.ts", 7, "const apple pie");
        var dialog = new GlobalSearchDialog(Path.GetTempPath(), new FakeSearchSource([match]));
        await dialog.BeginSearchAsync("apple");

        using var screen = new Screen(cols: 40, rows: 8);
        dialog.Render(screen, new Rect(0, 0, 40, 8), Theme.Dark);

        const string text = "const apple pie";
        var needle = "apple";
        var textCol = RowText.Of(screen, 5, 0, 40).IndexOf(text, StringComparison.Ordinal);
        var start = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(textCol >= 0);
        for (var i = 0; i < needle.Length; i++)
        {
            Assert.True(screen.Styles.Get(screen[5, textCol + start + i].StyleId).Bold);
        }

        Assert.False(screen.Styles.Get(screen[5, textCol].StyleId).Bold);
        Assert.EndsWith(text, RowText.Of(screen, 5, 0, 40).TrimEnd());
    }

    /// <summary>选中行整行 SelectionBg 背景；非选中行背景默认。</summary>
    [Fact]
    public async Task GlobalSearch_FocusRowBackground_FillsWholeRow()
    {
        var dialog = new GlobalSearchDialog(Path.GetTempPath(), new FakeSearchSource([new SearchMatch("a.ts", 1, "first"), new SearchMatch("b.ts", 2, "second")]));
        await dialog.BeginSearchAsync("q");

        using var screen = new Screen(cols: 40, rows: 9);
        dialog.Render(screen, new Rect(0, 0, 40, 9), Theme.Dark);

        for (var col = 0; col < 40; col++)
        {
            Assert.Equal(Theme.Dark.SelectionBg, screen.Styles.Get(screen[5, col].StyleId).Background);
            Assert.Equal(Color.Default, screen.Styles.Get(screen[6, col].StyleId).Background);
        }

        Assert.Equal(" ❯ a.ts:1 first", RowText.Of(screen, 5, 0, 40).TrimEnd());
        Assert.Equal("   b.ts:2 second", RowText.Of(screen, 6, 0, 40).TrimEnd());
    }

    // ---- ModelPicker 行渲染（协调器无查询 — 直接传位置验证分段加粗 + 背景条） ----

    /// <summary>名称命中字符 Bold；未命中段不加粗；名称文本不变；焦点行整行背景。</summary>
    [Fact]
    public void ModelPicker_MatchedNameChars_BoldHighlighted()
    {
        using var screen = new Screen(cols: 60, rows: 4);
        MessageRenderer.RenderModelListRow(
            screen, new Rect(0, 0, 60, 1), Theme.Dark, 0, "GPT Mini",
            isCurrent: false, focused: true, matchPositions: [4, 5]);

        // TASK422 pad=1：名称列整体 +1（col6）；背景条仍铺满整行。
        var nameCol = 6;
        Assert.True(screen.Styles.Get(screen[0, nameCol + 4].StyleId).Bold);
        Assert.True(screen.Styles.Get(screen[0, nameCol + 5].StyleId).Bold);
        Assert.False(screen.Styles.Get(screen[0, nameCol].StyleId).Bold);
        Assert.Equal("GPT Mini", RowText.Of(screen, 0, nameCol, 8));

        for (var col = 0; col < 60; col++)
        {
            Assert.Equal(Theme.Dark.SelectionBg, screen.Styles.Get(screen[0, col].StyleId).Background);
        }
    }

    // ---- HelpPanel 描边 + 标题 ----

    /// <summary>顶边框 ─ 全宽 permission 色；标题行 bold permission；副行 dim 键位清单；高度 = 边框 1 + Lines。</summary>
    [Fact]
    public void HelpPanel_RendersBorderTitleAndBody()
    {
        Assert.Equal(HelpPanel.Lines.Length + 1, HelpPanel.Height);
        using var screen = new Screen(cols: 80, rows: HelpPanel.Height);
        new HelpPanel().Render(screen, new Rect(0, 0, 80, HelpPanel.Height), Theme.Dark);

        Assert.Equal(new string('─', 80), RowText.Of(screen, 0, 0, 80));
        // TASK422 pad=1：标题字符起于 col2，键位行起于 col3。
        var titleStyle = screen.Styles.Get(screen[1, 2].StyleId);
        Assert.True(titleStyle.Bold);
        Assert.Equal(Theme.Dark.Permission, titleStyle.Foreground);
        Assert.Contains("快捷键与交互", RowText.Of(screen, 1, 2, 20));
        Assert.Contains("enter  发送", RowText.Of(screen, 3, 3, 40));
    }

    /// <summary>TASK418 — TuiParam 环境变量覆盖作用域（退出还原原值）。</summary>
    private static IDisposable ParamSwitch(string key, int value)
    {
        var name = TuiParams.EnvNameOf(key);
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
    private sealed class FakeSearchSource : ISearchSource
    {
        private readonly SearchMatch[] _matches;

        /// <summary>创建假源 — matches 预设流。</summary>
        public FakeSearchSource(SearchMatch[] matches) => _matches = matches;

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
