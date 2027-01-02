namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK428 补全建议浮层化测试（P0-2/P0-5 ReplView 侧）：建议列表改为 overlay 叠加，
/// 不参与布局测高 — 打开/关闭建议前后 MeasureContentHeight / TailHeightOf / 输入框顶底边行 /
/// 页脚行基线不变；建议文案浮于消息区底部、输入框上方安全区域，不覆盖输入框/页脚边框。
/// 直渲染 harness 形态对齐 ScrollIndicatorTests / ReplViewTests。
/// </summary>
public sealed class SuggestionOverlayTests
{
    private const int Cols = 40;
    private const int Rows = 12;

    private static ReplView TallView()
    {
        var view = new ReplView
        {
            Input = "/he",
            CursorCol = 3,
            Footer = new FooterState { Mode = PermissionMode.Auto },
        };
        for (var i = 0; i < 10; i++)
        {
            view.Messages.Add(new UserMessageItem($"消息{i}"));
        }

        return view;
    }

    private static IReadOnlyList<CommandSuggestion> SampleSuggestions() =>
    [
        new CommandSuggestion("help", "显示帮助", [], IsHidden: false),
        new CommandSuggestion("hello", "问候", [], IsHidden: false),
    ];

    /// <summary>收集主列内含有输入框边框横线（─）的屏幕行（输入框顶/底边线定位）。</summary>
    private static List<int> InputBorderRows(Screen screen)
    {
        var layout = ConversationColumnLayout.Resolve(Cols, hasWorkspacePane: false);
        var rows = new List<int>();
        for (var row = 0; row < screen.Rows; row++)
        {
            for (var col = layout.XOffset; col < layout.XOffset + layout.Width; col++)
            {
                if (screen[row, col].Value == new Rune('─'))
                {
                    rows.Add(row);
                    break;
                }
            }
        }

        return rows;
    }

    private static int? FindSuggestionRow(Screen screen, string text)
    {
        for (var row = 0; row < screen.Rows; row++)
        {
            var line = RowText.Of(screen, row, 0, screen.Cols);
            if (line.Contains(text, StringComparison.Ordinal))
            {
                return row;
            }
        }

        return null;
    }

    [Fact]
    public void SuggestionsActive_DoesNotChangeChromeHeight_OrInputBaseline()
    {
        var view = TallView();
        var heightClosed = view.MeasureContentHeight(Cols);
        var tailClosed = view.TailHeightOf(Cols);

        using var closedScreen = new Screen(Cols, Rows);
        view.Render(closedScreen, Theme.Dark);
        var bordersClosed = InputBorderRows(closedScreen);

        view.Suggestions = SampleSuggestions();
        view.SuggestionIndex = 0;
        view.SuggestionNameColumnWidth = 11;

        // 浮层不参与测高：chrome 高度链（MeasureContentHeight / TailHeightOf）逐字节不变
        Assert.Equal(heightClosed, view.MeasureContentHeight(Cols));
        Assert.Equal(tailClosed, view.TailHeightOf(Cols));

        using var openScreen = new Screen(Cols, Rows);
        view.Render(openScreen, Theme.Dark);

        // 输入框顶/底边线行与页脚基线不变
        Assert.Equal(bordersClosed, InputBorderRows(openScreen));

        // 建议文案浮于消息区（输入框顶边线之上），不覆盖输入框边框
        var suggestionRow = FindSuggestionRow(openScreen, "/help");
        Assert.NotNull(suggestionRow);
        Assert.True(suggestionRow.Value < bordersClosed.Min());
    }

    [Fact]
    public void SuggestionsInactive_NoOverlayText()
    {
        var view = TallView();
        using var screen = new Screen(Cols, Rows);
        view.Render(screen, Theme.Dark);

        Assert.Null(FindSuggestionRow(screen, "/help"));
        Assert.Null(FindSuggestionRow(screen, "/hello"));
    }

    [Fact]
    public void SuggestionsActive_SixtyColumns_NoBreakout()
    {
        var view = TallView();
        view.Suggestions = SampleSuggestions();
        view.SuggestionIndex = 0;
        view.SuggestionNameColumnWidth = 11;

        using var screen = new Screen(60, Rows);
        view.Render(screen, Theme.Dark);

        var layout = ConversationColumnLayout.Resolve(60, hasWorkspacePane: false);
        var suggestionRow = FindSuggestionRow(screen, "/help");
        Assert.NotNull(suggestionRow);
        // 建议名称/描述均落在主列宽度内（60 列窄宽不破版）
        var rowText = RowText.Of(screen, suggestionRow.Value, layout.XOffset, layout.Width);
        Assert.Contains("help", rowText);
    }
}
