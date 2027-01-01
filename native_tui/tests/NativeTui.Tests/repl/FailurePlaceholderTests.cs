namespace NativeTui.Tests.Repl;

/// <summary>
/// 回合失败后空输入框上下文提示测试（子项 B — 对齐 Claude Code 2.1.326）：
/// - 开关关闭（默认 0）：上一回合失败标记置位时占位文案保持既有默认值，逐字不变；
/// - 开关开启：失败标记置位且输入为空时占位文案改为可行动失败提示；失败标记清零后恢复默认；
/// - 输入非空时失败提示不渲染（既有文本/光标路径零破坏）；
/// - PromptInputBox 层：placeholderOverride 非空覆盖默认占位，null 回退默认。
/// </summary>
public sealed class FailurePlaceholderTests
{
    private const int Cols = 120;
    private const int Rows = 12;

    private const string LegacyPlaceholder = "输入消息，Enter 发送 · / 命令 · ? 快捷键";
    private const string FailureLabel = "上次请求失败";

    /// <summary>输入文本行行号（footer 1 + 输入 3：顶线 Rows-4、文本 Rows-3、底线 Rows-2，
    /// 与 HitTestWiringTests inputFrame.Y = Rows − 1 − 3 同口径，文本行 = frame.Y + 1）。</summary>
    private const int InputTextRow = Rows - 3;

    private static ReplView EmptyReplView() => new() { Input = "" };

    private static string RowTextOf(Screen screen, int row) => RowText.Of(screen, row, 0, Cols);

    /// <summary>开关关闭：失败标记置位时占位文案仍是既有默认值。</summary>
    [Fact]
    public void Disabled_TurnFailed_KeepsLegacyPlaceholder()
    {
        using var screen = new Screen(Cols, Rows);
        var view = EmptyReplView();
        view.FailureHint = false;
        view.TurnFailed = true;

        view.Render(screen, Theme.Dark);

        Assert.Contains(LegacyPlaceholder, RowTextOf(screen, InputTextRow));
        Assert.DoesNotContain(FailureLabel, RowTextOf(screen, InputTextRow));
    }

    /// <summary>开关开启 + 失败标记 + 空输入：占位文案改为失败可行动提示。</summary>
    [Fact]
    public void Enabled_TurnFailed_EmptyInput_ShowsFailurePlaceholder()
    {
        using var screen = new Screen(Cols, Rows);
        var view = EmptyReplView();
        view.FailureHint = true;
        view.TurnFailed = true;

        view.Render(screen, Theme.Dark);

        Assert.Contains(ReplView.FailurePlaceholderText, RowTextOf(screen, InputTextRow));
        Assert.DoesNotContain(LegacyPlaceholder, RowTextOf(screen, InputTextRow));
    }

    /// <summary>失败标记清零：占位文案恢复既有默认值。</summary>
    [Fact]
    public void Enabled_TurnCleared_ReturnsLegacyPlaceholder()
    {
        using var screen = new Screen(Cols, Rows);
        var view = EmptyReplView();
        view.FailureHint = true;
        view.TurnFailed = false;

        view.Render(screen, Theme.Dark);

        Assert.Contains(LegacyPlaceholder, RowTextOf(screen, InputTextRow));
        Assert.DoesNotContain(FailureLabel, RowTextOf(screen, InputTextRow));
    }

    /// <summary>输入非空：失败提示不渲染（文本/光标路径零破坏）。</summary>
    [Fact]
    public void Enabled_NonEmptyInput_NoFailurePlaceholder()
    {
        using var screen = new Screen(Cols, Rows);
        var view = EmptyReplView();
        view.FailureHint = true;
        view.TurnFailed = true;
        view.Input = "继续修改后的描述";

        view.Render(screen, Theme.Dark);

        Assert.DoesNotContain(FailureLabel, RowTextOf(screen, InputTextRow));
    }

    /// <summary>Box 层：placeholderOverride 非空时覆盖默认占位文案。</summary>
    [Fact]
    public void Box_PlaceholderOverride_RendersOverride()
    {
        using var screen = new Screen(140, 10);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(0, 5, 140, 3), Theme.Dark, "", cursorCol: 0, placeholderOverride: ReplView.FailurePlaceholderText);

        Assert.Contains(FailureLabel, RowText.Of(screen, 6, 0, 140));
    }

    /// <summary>Box 层：placeholderOverride 为 null 时回退既有默认占位。</summary>
    [Fact]
    public void Box_NullOverride_RendersLegacyPlaceholder()
    {
        using var screen = new Screen(140, 10);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(0, 5, 140, 3), Theme.Dark, "", cursorCol: 0, placeholderOverride: null);

        Assert.Contains(LegacyPlaceholder, RowText.Of(screen, 6, 0, 140));
    }
}
