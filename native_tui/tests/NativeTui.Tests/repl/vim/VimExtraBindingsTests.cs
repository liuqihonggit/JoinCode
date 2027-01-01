namespace NativeTui.Tests.Repl.Vim;

/// <summary>
/// TASK407 Vim 扩展键测试（Codex 0.177 — P/X/S + 重做）：X 删除光标前字符（含计数/寄存器/dot-repeat）、
/// S 替换整行进入 INSERT（含多行/计数）、NORMAL Ctrl+R 重做效果（需 ExtraBindings + RedoEnabled 门控）。
/// </summary>
public sealed class VimExtraBindingsTests
{
    private static VimEngine Normal(string text, int offset, bool extra = true, bool redo = true) =>
        new(text, offset, VimMode.Normal) { ExtraBindings = extra, RedoEnabled = redo };

    private static KeyPress Key(string input) => KeyPress.Char(input);

    private static void Type(VimEngine engine, params string[] keys)
    {
        foreach (var key in keys)
        {
            engine.HandleKey(Key(key));
        }
    }

    [Fact]
    public void X_DeletesCharBeforeCursorAndYanks()
    {
        var engine = Normal("abc", 2);

        Type(engine, "X");

        Assert.Equal("ac", engine.Text);
        Assert.Equal(1, engine.Cursor);
        Assert.Equal("b", engine.Register.Content);
        Assert.Equal(VimRecordedChangeKind.DeleteBefore, engine.LastChange?.Kind);
    }

    [Fact]
    public void X_WithCount_DeletesMultipleGraphemesBeforeCursor()
    {
        var engine = Normal("hello", 4);

        Type(engine, "3", "X");

        Assert.Equal("ho", engine.Text);
        Assert.Equal(1, engine.Cursor);
        Assert.Equal("ell", engine.Register.Content);
    }

    [Fact]
    public void X_AtStart_IsNoOp()
    {
        var engine = Normal("abc", 0);

        Type(engine, "X");

        Assert.Equal("abc", engine.Text);
        Assert.Equal(0, engine.Cursor);
    }

    [Fact]
    public void X_Disabled_DoesNotEditText()
    {
        var engine = Normal("abc", 2, extra: false);

        Type(engine, "X");

        Assert.Equal("abc", engine.Text);
        Assert.Equal(2, engine.Cursor);
    }

    [Fact]
    public void S_ClearsLineAndEntersInsertAtLineStart()
    {
        var engine = Normal("hello", 3);

        Type(engine, "S");

        Assert.Equal(string.Empty, engine.Text);
        Assert.Equal(VimMode.Insert, engine.Mode);
        Assert.Equal(0, engine.Cursor);
    }

    [Fact]
    public void S_OnMiddleLine_PreservesSurroundingLines()
    {
        var engine = Normal("top\nmiddle\nbottom", 6);

        Type(engine, "S");

        Assert.Equal("top\n\nbottom", engine.Text);
        Assert.Equal(VimMode.Insert, engine.Mode);
        Assert.Equal(4, engine.Cursor);
    }

    [Fact]
    public void S_WithCount_ClearsMultipleLines()
    {
        var engine = Normal("a\nb\nc\nd", 1);

        Type(engine, "2", "S");

        Assert.Equal("\nc\nd", engine.Text);
        Assert.Equal(VimMode.Insert, engine.Mode);
        Assert.Equal(0, engine.Cursor);
    }

    [Fact]
    public void S_Disabled_DoesNotEditText()
    {
        var engine = Normal("hello", 3, extra: false);

        Type(engine, "S");

        Assert.Equal("hello", engine.Text);
        Assert.Equal(VimMode.Normal, engine.Mode);
    }

    [Fact]
    public void CtrlR_WithRedoEnabled_EmitsRedoRequested()
    {
        var engine = Normal("abc", 0);
        var key = KeyPress.Char("r") with { Ctrl = true };

        var effects = engine.HandleKey(key);

        var effect = Assert.Single(effects);
        Assert.Equal(VimEffectKind.RedoRequested, effect.Kind);
    }

    [Fact]
    public void CtrlR_WhenDisabledOrInsert_PassesThrough()
    {
        var normal = Normal("abc", 0, extra: true, redo: false);
        var key = KeyPress.Char("r") with { Ctrl = true };
        Assert.Equal(VimEffectKind.PassThrough, Assert.Single(normal.HandleKey(key)).Kind);

        var insert = new VimEngine("abc", 0, VimMode.Insert) { ExtraBindings = true, RedoEnabled = true };
        Assert.Equal(VimEffectKind.PassThrough, Assert.Single(insert.HandleKey(key)).Kind);
    }
}
