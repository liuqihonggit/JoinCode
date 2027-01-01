namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK407 撤销重做（Codex 0.171）与 TUI 专注模式（Codex 0.179）测试：
/// InputBuffer 重做栈、编辑后重做栈失效、附件快照随撤销/重做恢复（子开关门控）、
/// ReplView 专注模式隐藏辅助面板、ReplShell Ctrl+X o 与 Ctrl+Shift+Z 键位门控。
/// </summary>
public sealed class ComposerUndoRedoAndFocusTests
{
    /// <summary>开启撤销重做并接入附件委托的缓冲。</summary>
    private static (InputBuffer Buffer, AttachmentList Attachments, long Clock) CreateEnhanced(string text, int cursor)
    {
        var attachments = new AttachmentList();
        var clock = 10_000L;
        var buffer = InputBuffer.Of(text, cursor);
        buffer.UndoClock = () => clock;
        buffer.ConfigureUndoRedo(
            enabled: true,
            restoreAttachments: true,
            captureAttachments: () => attachments.CaptureState(),
            restoreAttachmentsAction: state => attachments.RestoreState(state));
        return (buffer, attachments, clock);
    }

    [Fact]
    public void Redo_RestoresUndoneTextAndCursor()
    {
        var (buffer, _, _) = CreateEnhanced("ab", 1);
        buffer.Insert('X');
        Assert.Equal("aXb", buffer.Text);
        Assert.True(buffer.Undo());
        Assert.Equal("ab", buffer.Text);
        Assert.True(buffer.CanRedo);

        Assert.True(buffer.Redo());
        Assert.Equal("aXb", buffer.Text);
        Assert.Equal(2, buffer.CursorCol);
        Assert.False(buffer.CanRedo);
    }

    [Fact]
    public void NewEdit_AfterUndo_ClearsRedoStack()
    {
        var (buffer, _, _) = CreateEnhanced("ab", 1);
        buffer.Insert('X');
        buffer.Undo();
        Assert.True(buffer.CanRedo);

        buffer.Insert('Y');

        Assert.False(buffer.CanRedo);
        Assert.False(buffer.Redo());
        Assert.Equal("aYb", buffer.Text);
    }

    [Fact]
    public void Redo_Disabled_KeepsLegacyBehavior()
    {
        var buffer = InputBuffer.Of("ab", 1);
        buffer.Insert('X');
        buffer.Undo();

        Assert.False(buffer.CanRedo);
        Assert.False(buffer.Redo());
    }

    [Fact]
    public void UndoRedo_RestoresAttachmentSnapshots()
    {
        var (buffer, attachments, _) = CreateEnhanced(string.Empty, 0);
        buffer.MarkUndoCheckpoint();
        var (first, placeholder) = attachments.Add(ImageAttachment.Of("AAA"));
        buffer.Insert(placeholder);
        Assert.Equal(1, attachments.Count);
        buffer.Insert(' ');
        Assert.Equal("[Image #1] ", buffer.Text);

        Assert.True(buffer.Undo());
        Assert.Equal(0, attachments.Count);

        Assert.True(buffer.Redo());
        Assert.Equal("[Image #1] ", buffer.Text);
        Assert.Equal(1, attachments.Count);
        Assert.Equal(first.Id, attachments.Items[0].Id);
    }

    [Fact]
    public void Undo_WithAttachmentChildDisabled_DoesNotRestoreAttachments()
    {
        var attachments = new AttachmentList();
        var buffer = InputBuffer.Of(string.Empty, 0);
        buffer.ConfigureUndoRedo(true, false, () => attachments.CaptureState(), state => attachments.RestoreState(state));
        var (_, placeholder) = attachments.Add(ImageAttachment.Of("AAA"));
        buffer.Insert(placeholder);
        attachments.Clear();

        Assert.True(buffer.Undo());
        Assert.Equal(string.Empty, buffer.Text);
        Assert.Equal(0, attachments.Count);
    }

    [Fact]
    public void FocusMode_HidesAuxiliaryPanelsInView()
    {
        var view = new ReplView { HelpOpen = true, QueuedInputs = ["queued"] };
        var normal = view.MeasureContentHeight(80);

        view.FocusMode = true;

        Assert.True(view.MeasureContentHeight(80) < normal);
        Assert.Equal("", view.Input);
    }

    private static (ReplShell Shell, FakeReplEngine Engine) CreateShell(
        bool composerUndoRedo = false,
        bool vimExtra = false,
        bool focus = false,
        bool focusHide = true)
    {
        var engine = new FakeReplEngine();
        var shell = new ReplShell(engine, new BannerItem("1.0.0", "m", "b", "/tmp"), new StringWriter(), new ReplShellOptions
        {
            SizeSource = new FakeTerminalSizeSource(80, 24),
            ComposerUndoRedo = composerUndoRedo,
            VimExtraBindings = vimExtra,
            TuiFocusMode = focus,
            TuiFocusHidePanels = focusHide,
        });
        shell.SeedContent();
        return (shell, engine);
    }

    [Fact]
    public void CtrlXThenPlainO_WhenFocusEnabled_TogglesFocusAndKeepsDraft()
    {
        var (shell, _) = CreateShell(focus: true);
        shell.HandleKey(new ConsoleKeyInfo('a', ConsoleKey.A, false, false, false));

        shell.HandleKey(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, true));
        shell.HandleKey(new ConsoleKeyInfo('o', ConsoleKey.O, false, false, false));

        Assert.True(shell.FocusActive);
        Assert.Equal("a", shell.DraftText);

        shell.HandleKey(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, true));
        shell.HandleKey(new ConsoleKeyInfo('o', ConsoleKey.O, false, false, false));
        Assert.False(shell.FocusActive);
    }

    [Fact]
    public void CtrlXThenO_WhenFocusDisabled_DoesNotToggleAndPlainOReachesEditor()
    {
        var (shell, _) = CreateShell(focus: false);

        shell.HandleKey(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, true));
        shell.HandleKey(new ConsoleKeyInfo('o', ConsoleKey.O, false, false, false));

        Assert.False(shell.FocusActive);
        Assert.Equal("o", shell.DraftText);
    }

    [Fact]
    public void CtrlXThenO_WithHideChildDisabled_TogglesWithoutChangingView()
    {
        var (shell, _) = CreateShell(focus: true, focusHide: false);

        shell.HandleKey(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, true));
        shell.HandleKey(new ConsoleKeyInfo('o', ConsoleKey.O, false, false, false));

        Assert.True(shell.FocusActive);
        Assert.False(shell.FocusLayoutHidden);
    }

    [Fact]
    public void CtrlShiftZ_RedoesInNonVimComposerWhenEnabled()
    {
        var (shell, _) = CreateShell(composerUndoRedo: true);
        shell.HandleKey(new ConsoleKeyInfo('a', ConsoleKey.A, false, false, false));
        shell.HandleKey(new ConsoleKeyInfo('b', ConsoleKey.B, false, false, false));
        Assert.Equal("ab", shell.DraftText);

        Assert.True(shell.Input.Undo());
        Assert.Equal("", shell.DraftText);

        shell.HandleKey(new ConsoleKeyInfo('z', ConsoleKey.Z, true, false, true));
        Assert.Equal("ab", shell.DraftText);
    }

    [Fact]
    public void LateAttachEngineServices_VimMode_PreservesExtraBindingsAndRedoKey() {
        var engine = new FakeReplEngine();
        var shell = new ReplShell(engine, new BannerItem("1.0.0", "m", "b", "/tmp"), new StringWriter(), new ReplShellOptions
        {
            SizeSource = new FakeTerminalSizeSource(80, 24),
            VimMode = false,
            VimExtraBindings = true,
            VimRedoKey = true,
        });
        shell.SeedContent();
        shell.AttachEngineServices(null, null, null, null, vimMode: true);

        foreach (var c in "abc")
        {
            shell.HandleKey(new ConsoleKeyInfo(c, ConsoleKey.None, false, false, false));
        }

        shell.HandleKey(new ConsoleKeyInfo('\0', ConsoleKey.Escape, false, false, false));
        shell.HandleKey(new ConsoleKeyInfo('X', ConsoleKey.None, false, false, false));
        Assert.Equal("ac", shell.DraftText);

        shell.HandleKey(new ConsoleKeyInfo('u', ConsoleKey.None, false, false, false));
        Assert.Equal("abc", shell.DraftText);
        shell.HandleKey(new ConsoleKeyInfo('r', ConsoleKey.R, false, false, true));
        // 后启用 vim 也必须带出 Ctrl+R 重做门控
        Assert.Equal("ac", shell.DraftText);
    }

    [Fact]
    public void VimExtraBindings_XThenS_WiredThroughShell()
    {
        var engine = new FakeReplEngine();
        var shell = new ReplShell(engine, new BannerItem("1.0.0", "m", "b", "/tmp"), new StringWriter(), new ReplShellOptions
        {
            SizeSource = new FakeTerminalSizeSource(80, 24),
            VimMode = true,
            VimExtraBindings = true,
            VimRedoKey = true,
        });
        shell.SeedContent();
        foreach (var c in "abc")
        {
            shell.HandleKey(new ConsoleKeyInfo(c, ConsoleKey.None, false, false, false));
        }

        shell.HandleKey(new ConsoleKeyInfo('\0', ConsoleKey.Escape, false, false, false));
        shell.HandleKey(new ConsoleKeyInfo('X', ConsoleKey.None, false, false, false));
        Assert.Equal("ac", shell.DraftText);

        shell.HandleKey(new ConsoleKeyInfo('S', ConsoleKey.None, false, false, false));
        Assert.Equal("", shell.DraftText);
        Assert.Equal(InputMode.Prompt, shell.InputMode);
    }

    [Fact]
    public void VimRedo_CtrlR_RestoresUndoneTextWhenEnabled()
    {
        var engine = new FakeReplEngine();
        var shell = new ReplShell(engine, new BannerItem("1.0.0", "m", "b", "/tmp"), new StringWriter(), new ReplShellOptions
        {
            SizeSource = new FakeTerminalSizeSource(80, 24),
            VimMode = true,
            VimExtraBindings = true,
            VimRedoKey = true,
        });
        shell.SeedContent();
        shell.HandleKey(new ConsoleKeyInfo('a', ConsoleKey.None, false, false, false));
        shell.HandleKey(new ConsoleKeyInfo('\0', ConsoleKey.Escape, false, false, false));
        shell.HandleKey(new ConsoleKeyInfo('u', ConsoleKey.None, false, false, false));
        Assert.Equal("", shell.DraftText);

        shell.HandleKey(new ConsoleKeyInfo('r', ConsoleKey.R, false, false, true));
        Assert.Equal("a", shell.DraftText);
    }
}
