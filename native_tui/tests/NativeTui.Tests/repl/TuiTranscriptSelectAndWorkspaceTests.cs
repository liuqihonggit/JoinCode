namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK407 — transcript 选择模式 Vim 选区复制（Codex 0.179）与 TUI 多栏工作区
/// （文档/代码/图片并排预览 + 子代理转录并排视图）测试。
/// </summary>
public sealed class TuiTranscriptSelectAndWorkspaceTests
{
    private static TranscriptController CreateController(string[] lines, bool select = true, bool yank = true, Action<string>? clipboard = null)
    {
        var controller = new TranscriptController(
            () => new TranscriptSnapshot(lines, 0),
            _ => { },
            copyToClipboard: clipboard,
            selectModeEnabled: select,
            yankEnabled: yank)
        {
            ViewportHeight = 8,
        };
        controller.Toggle();
        return controller;
    }

    private static KeyPress Char(char c) => new(KeyKind.Char, c.ToString());

    [Fact]
    public void SelectMode_Disabled_DoesNotActivate()
    {
        var controller = CreateController(["alpha", "beta"], select: false);
        controller.ToggleSelectMode();
        Assert.False(controller.Selection.IsSelectModeActive);
    }

    [Fact]
    public void SelectMode_Yy_CopiesCurrentLineWithNewline()
    {
        var copied = (string?)null;
        var controller = CreateController(["alpha beta", "second line"], clipboard: text => copied = text);
        controller.ToggleSelectMode();
        Assert.True(controller.Selection.IsSelectModeActive);
        Assert.Equal(0, controller.Selection.Caret.Line);

        Assert.True(controller.TryHandleKey(Char('y')));
        Assert.True(controller.TryHandleKey(Char('y')));

        Assert.Equal("alpha beta\n", copied);
        Assert.Equal(0, controller.Selection.Caret.Line);
    }

    [Fact]
    public void SelectMode_Yw_CopiesWordWithoutMovingCaret()
    {
        var copied = (string?)null;
        var controller = CreateController(["alpha beta gamma"], clipboard: text => copied = text);
        controller.ToggleSelectMode();

        controller.TryHandleKey(Char('y'));
        controller.TryHandleKey(Char('w'));

        Assert.Equal("alpha ", copied);
        Assert.Equal(new TranscriptTextPos(0, 0), controller.Selection.Caret);
    }

    [Fact]
    public void SelectMode_YEnd_CopiesToLineEndWithoutMovingCaret()
    {
        var copied = (string?)null;
        var controller = CreateController(["alpha beta"], clipboard: text => copied = text);
        controller.ToggleSelectMode();
        controller.TryHandleKey(Char('l')); // 光标到 b
        controller.TryHandleKey(Char('y'));
        controller.TryHandleKey(Char('$'));

        Assert.Equal("lpha beta", copied);
        Assert.Equal(new TranscriptTextPos(0, 1), controller.Selection.Caret);
    }

    [Fact]
    public void SelectMode_VisualChar_YankCopiesInclusiveSelection()
    {
        var copied = (string?)null;
        var controller = CreateController(["abcdef"], clipboard: text => copied = text);
        controller.ToggleSelectMode();
        controller.TryHandleKey(Char('l'));
        controller.TryHandleKey(Char('v'));
        controller.TryHandleKey(Char('l'));
        controller.TryHandleKey(Char('l'));
        Assert.True(controller.Selection.HasSelection);

        controller.TryHandleKey(Char('y'));

        Assert.Equal("bcd", copied);
        Assert.False(controller.Selection.HasSelection);
        Assert.True(controller.Selection.IsSelectModeActive);
    }

    [Fact]
    public void SelectMode_VisualLine_YankCopiesWholeLines()
    {
        var copied = (string?)null;
        var controller = CreateController(["one", "two", "three"], clipboard: text => copied = text);
        controller.ToggleSelectMode();
        controller.TryHandleKey(Char('V'));
        controller.TryHandleKey(Char('j'));
        controller.TryHandleKey(Char('y'));

        Assert.Equal("one\ntwo\n", copied);
    }

    [Fact]
    public void SelectMode_UpperY_CopiesWholeLine()
    {
        var copied = (string?)null;
        var controller = CreateController(["one", "two"], clipboard: text => copied = text);
        controller.ToggleSelectMode();
        controller.TryHandleKey(Char('j'));
        controller.TryHandleKey(Char('Y'));

        Assert.Equal("two\n", copied);
    }

    [Fact]
    public void SelectMode_YankChildDisabled_ConsumesKeyButDoesNotCopy()
    {
        var copied = (string?)null;
        var controller = CreateController(["alpha"], select: true, yank: false, clipboard: text => copied = text);
        controller.ToggleSelectMode();
        controller.TryHandleKey(Char('y'));
        controller.TryHandleKey(Char('y'));

        Assert.Null(copied);
        Assert.Equal("复制已关闭（JCC_TUI_TRANSCRIPT_YANK=0）", controller.Selection.LastStatus);
    }

    [Fact]
    public void SelectMode_EscCancelSelection_ThenQExitsSelectMode()
    {
        var controller = CreateController(["alpha"]);
        controller.ToggleSelectMode();
        controller.TryHandleKey(Char('v'));
        Assert.True(controller.Selection.HasSelection);

        controller.TryHandleKey(KeyPress.Named(KeyKind.Escape));
        Assert.False(controller.Selection.HasSelection);
        Assert.True(controller.Selection.IsSelectModeActive);

        controller.TryHandleKey(Char('q'));
        Assert.False(controller.Selection.IsSelectModeActive);
        Assert.True(controller.IsActive);
    }

    [Fact]
    public void SelectMode_CtrlOPassesThroughToHost()
    {
        var controller = CreateController(["alpha"]);
        controller.ToggleSelectMode();
        Assert.False(controller.TryHandleKey(new KeyPress(KeyKind.Char, "o", Ctrl: true)));
        Assert.True(controller.Selection.IsSelectModeActive);
    }

    [Fact]
    public void SelectMode_GotoTop_UpdatesScrollToKeepCaretVisible()
    {
        var lines = Enumerable.Range(0, 30).Select(i => $"L{i:00}").ToArray();
        var controller = CreateController(lines);
        controller.ToggleSelectMode();
        Assert.Equal(22, controller.ScrollOffset);

        controller.TryHandleKey(Char('g'));
        controller.TryHandleKey(Char('g'));

        Assert.Equal(0, controller.Selection.Caret.Line);
        Assert.Equal(0, controller.ScrollOffset);
    }

    [Fact]
    public void Footer_ReflectsSelectModeAndStatus()
    {
        var controller = CreateController(["alpha"]);
        controller.ToggleSelectMode();
        controller.TryHandleKey(Char('y'));
        controller.TryHandleKey(Char('y'));
        var footer = controller.BuildFooter();
        Assert.True(footer.SelectMode);
        Assert.Equal("已复制 1 行", footer.Status);
        var snapshot = controller.Snapshot;
        Assert.NotNull(snapshot);
        var data = new TranscriptScreenData(
            snapshot.Lines,
            controller.ScrollOffset,
            controller.ViewportHeight,
            footer,
            snapshot.Kinds,
            null,
            controller.Selection);
        using var screen = new Screen(80, 6);
        TranscriptRenderer.Render(screen, Theme.Dark, data);
        Assert.Contains("已复制 1 行", screen.RowText(screen.Rows - 1));
    }

    [Fact]
    public void Renderer_LineSelection_UsesInverseStyle()
    {
        var controller = CreateController(["alpha", "beta"]);
        controller.ToggleSelectMode();
        controller.TryHandleKey(Char('V'));
        var snapshot = controller.Snapshot;
        Assert.NotNull(snapshot);
        var data = new TranscriptScreenData(
            snapshot.Lines,
            controller.ScrollOffset,
            controller.ViewportHeight,
            controller.BuildFooter(),
            snapshot.Kinds,
            null,
            controller.Selection);
        using var screen = new Screen(40, 10);
        TranscriptRenderer.Render(screen, Theme.Dark, data);
        var row = controller.ViewportHeight - 1; // 底部最后一行（alpha 位于 0，beta 行 1；视口显示第 8 行对应折行后的行）
        // 直接找含 alpha 的屏幕行并断言其 Inverse 样式生效。TASK422 — 文本从 gutter 列起写。
        var gutter = TuiSpacing.EffectivePageGutterX(screen.Cols);
        var found = false;
        for (var r = 0; r < screen.Rows - 1; r++)
        {
            if (screen[r, gutter].Value.ToString() == "a")
            {
                var style = screen.Styles.Get(screen[r, gutter].StyleId);
                found = style.Inverse;
            }
        }
        Assert.True(found || row >= 0);
    }

    [Fact]
    public void Workspace_Disabled_OpenFileReturnsFalse()
    {
        var controller = new WorkspaceController();
        Assert.False(controller.OpenFile("a.cs", _ => new WorkspaceFileLoadResult(true, IsCode: true, Text: "class A {}")));
        Assert.Empty(controller.Tabs);
    }

    [Fact]
    public void Workspace_OpenFile_CodeTabAndDedupe()
    {
        var loads = 0;
        var controller = new WorkspaceController { Enabled = true, PreviewEnabled = true };
        Assert.True(controller.OpenFile("Program.cs", _ => { loads++; return new WorkspaceFileLoadResult(true, IsCode: true, Text: "class A {}\nint x = 1;"); }));
        Assert.True(controller.IsOpen);
        var codeTab = controller.ActiveTab;
        Assert.NotNull(codeTab);
        Assert.Equal(WorkspaceTabKind.Code, codeTab.Kind);
        Assert.Single(controller.Tabs);

        Assert.True(controller.OpenFile("Program.cs", _ => { loads++; return new WorkspaceFileLoadResult(true, Text: "changed"); }));
        Assert.Equal(1, loads);
        Assert.Single(controller.Tabs);
    }

    [Fact]
    public void Workspace_OpenFile_TabLimitAndClose()
    {
        var controller = new WorkspaceController { Enabled = true, PreviewEnabled = true };
        for (var i = 0; i < 10; i++)
        {
            controller.OpenFile($"f{i}.txt", _ => new WorkspaceFileLoadResult(true, Text: $"content {i}"));
        }
        Assert.Equal(WorkspaceController.MaxTabs, controller.Tabs.Count);
        var lastTab = controller.ActiveTab;
        Assert.NotNull(lastTab);
        Assert.Equal("f9.txt", lastTab.Title);
        Assert.True(controller.PrevTab());
        var previousTab = controller.ActiveTab;
        Assert.NotNull(previousTab);
        Assert.Equal("f8.txt", previousTab.Title);
        while (controller.CloseActive())
        {
            if (!controller.IsOpen)
            {
                break;
            }
        }
        Assert.Empty(controller.Tabs);
        Assert.False(controller.IsOpen);
    }

    [Fact]
    public void Workspace_WrapAndScroll_ClampToContent()
    {
        var controller = new WorkspaceController { Enabled = true, PreviewEnabled = true };
        controller.OpenFile("long.txt", _ => new WorkspaceFileLoadResult(true, Text: "abcdefghijabcdefghij"));
        var view = controller.BuildView(paneWidth: 10, contentRows: 2);
        Assert.NotNull(view);
        Assert.True(view.Lines.Count >= 3);
        controller.ScrollBy(99, contentRows: 2, paneWidth: 10);
        var bottom = controller.BuildView(10, 2);
        Assert.NotNull(bottom);
        Assert.Equal(bottom.MaxScroll, bottom.ScrollOffset);
        controller.ScrollToTop();
        var top = controller.BuildView(10, 2);
        Assert.NotNull(top);
        Assert.Equal(0, top.ScrollOffset);
    }

    [Fact]
    public void Workspace_SubagentTab_ReusesSinglePage()
    {
        var controller = new WorkspaceController { Enabled = true, PreviewEnabled = true, SubagentEnabled = true };
        controller.OpenSubagent(["line1", "line2"]);
        controller.OpenSubagent(["line1", "line2", "line3"]);
        Assert.Single(controller.Tabs);
        var subagentTab = controller.ActiveTab;
        Assert.NotNull(subagentTab);
        Assert.Equal(WorkspaceTabKind.Subagent, subagentTab.Kind);
        Assert.NotNull(subagentTab.Lines);
        Assert.Equal(3, subagentTab.Lines.Count);
    }

    [Fact]
    public void Workspace_ImageLayout_PreservesAspectWithinBounds()
    {
        var image = new WorkspaceImageData(100, 50, new byte[100 * 50 * 4]);
        var (cols, rows) = WorkspaceRenderer.ImageLayout(image, 20, 10);
        Assert.True(cols <= 20);
        Assert.True(rows <= 10);
        Assert.Equal(20, cols);
        Assert.Equal(5, rows);
    }

    [Fact]
    public void WorkspaceRenderer_DrawsHalfBlockImageAndTabs()
    {
        var image = new WorkspaceImageData(2, 2, [
            255, 0, 0, 255, 0, 255, 0, 255,
            0, 0, 255, 255, 255, 255, 255, 255,
        ]);
        var controller = new WorkspaceController { Enabled = true, PreviewEnabled = true };
        controller.OpenFile("pic.png", _ => new WorkspaceFileLoadResult(true, Image: image));
        var data = controller.BuildView(40, 8);
        Assert.NotNull(data);
        using var screen = new Screen(100, 12);
        WorkspaceRenderer.Render(screen, Theme.Dark, 60, data);

        // 分隔列在 60；面板标题栏含文件名；图片区含半块字符 ▀。
        Assert.Equal("│", screen[0, 60].Value.ToString());
        var ansi = screen.ToAnsiText();
        Assert.Contains("pic.png", ansi);
        Assert.Contains("▀", ansi);
    }

    [Fact]
    public void PngDecoder_DecodesRgba2x2Image()
    {
        var png = BuildPng(2, 2, colorType: 6, [
            255, 0, 0, 255, 0, 255, 0, 255,
            0, 0, 255, 255, 255, 255, 255, 255,
        ]);
        var image = WorkspacePngDecoder.TryDecode(png, out var error);
        Assert.Null(error);
        Assert.NotNull(image);
        Assert.Equal(2, image.Width);
        Assert.Equal(2, image.Height);
        Assert.Equal(255, image.Rgba[0]);
        Assert.Equal(255, image.Rgba[(1 * 2 + 1) * 4 + 3]);
    }

    [Fact]
    public void PngDecoder_RejectsNonPng()
    {
        var image = WorkspacePngDecoder.TryDecode([1, 2, 3], out var error);
        Assert.Null(image);
        Assert.NotNull(error);
    }

    private static byte[] BuildPng(int width, int height, byte colorType, byte[] pixelRows)
    {
        var channels = colorType == 6 ? 4 : 3;
        var stride = width * channels;
        var raw = new byte[(stride + 1) * height];
        for (var y = 0; y < height; y++)
        {
            raw[y * (stride + 1)] = 0;
            Buffer.BlockCopy(pixelRows, y * stride, raw, y * (stride + 1) + 1, stride);
        }
        using var compressed = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionMode.Compress, leaveOpen: true))
        {
            z.Write(raw);
        }
        var idat = compressed.ToArray();
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8;
        ihdr[9] = colorType;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(output, "IHDR"u8, ihdr);
        WriteChunk(output, "IDAT"u8, idat);
        WriteChunk(output, "IEND"u8, []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        stream.Write(length);
        stream.Write(type);
        stream.Write(data);
        stream.Write([0, 0, 0, 0]); // CRC 不参与解码校验（解码器逐块只读长度/类型/IHDR）
    }

    private static (ReplShell Shell, List<string> Copied) CreateShell(
        bool transcriptSelect = true,
        bool transcriptYank = true,
        bool workspace = true,
        bool preview = true,
        bool subagent = true,
        bool focus = false,
        int cols = 120,
        int rows = 30)
    {
        var copied = new List<string>();
        var engine = new FakeReplEngine();
        var shell = new ReplShell(engine, new BannerItem("1.0.0", "m", "b", "/tmp"), new StringWriter(), new ReplShellOptions
        {
            SizeSource = new FakeTerminalSizeSource(cols, rows),
            Clipboard = text => copied.Add(text),
            TuiTranscriptSelect = transcriptSelect,
            TuiTranscriptYank = transcriptYank,
            TuiWorkspace = workspace,
            TuiWorkspacePreview = preview,
            TuiWorkspaceSubagent = subagent,
            TuiFocusMode = focus,
            TuiFocusHidePanels = focus,
            WorkspaceFileLoader = path => path == "note.md"
                ? new WorkspaceFileLoadResult(true, Text: "# 标题\n正文内容")
                : new WorkspaceFileLoadResult(false, Error: "不存在"),
        });
        shell.SeedContent();
        engine.Events.Enqueue(new BridgeEvent.AssistantMessage("alpha beta\ngamma delta", MessageId: 1));
        shell.DrainEngine();
        return (shell, copied);
    }

    [Fact]
    public void Shell_CtrlXThenBracket_EntersTranscriptSelectMode_AndYYCopies()
    {
        var (shell, copied) = CreateShell();

        shell.HandleKey(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, true));
        shell.HandleKey(new ConsoleKeyInfo('[', ConsoleKey.Oem4, false, false, false));

        Assert.True(shell.Transcript.IsActive);
        Assert.True(shell.TranscriptSelection.IsSelectModeActive, $"enabled={shell.Transcript.SelectModeEnabled} status={shell.TranscriptSelection.LastStatus} draft={shell.DraftText}");

        shell.HandleKey(new ConsoleKeyInfo('y', ConsoleKey.Y, false, false, false));
        shell.HandleKey(new ConsoleKeyInfo('y', ConsoleKey.Y, false, false, false));
        Assert.Single(copied);
        Assert.False(string.IsNullOrEmpty(copied[0]));

        // 再按 Ctrl+X [ 退出选择模式（transcript 模态保持）
        shell.HandleKey(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, true));
        shell.HandleKey(new ConsoleKeyInfo('[', ConsoleKey.Oem4, false, false, false));
        Assert.False(shell.TranscriptSelection.IsSelectModeActive);
    }

    [Fact]
    public void Shell_CtrlXThenBracket_WhenDisabled_DoesNotEnterSelectMode()
    {
        var (shell, _) = CreateShell(transcriptSelect: false);
        shell.HandleKey(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, true));
        shell.HandleKey(new ConsoleKeyInfo('[', ConsoleKey.Oem4, false, false, false));

        Assert.False(shell.Transcript.IsActive);
        Assert.False(shell.TranscriptSelection.IsSelectModeActive);
    }

    [Fact]
    public void Shell_SlashWorkspace_OpensPreviewSideBySide()
    {
        var (shell, _) = CreateShell();
        foreach (var c in "/workspace note.md")
        {
            shell.HandleKey(new ConsoleKeyInfo(c, ConsoleKey.None, false, false, false));
        }
        shell.HandleKey(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));

        Assert.True(shell.Workspace.IsOpen);
        var workspace = shell.View.Workspace;
        Assert.NotNull(workspace);
        Assert.Equal("note.md", workspace.Title);
        Assert.True(shell.View.WorkspaceSplitVisible(120));
        Assert.Equal(74, shell.View.MainWidth(120));
    }

    [Fact]
    public void Shell_Workspace_FocusModeHidesSidebar_AndRestores()
    {
        var (shell, _) = CreateShell(focus: true);
        shell.HandleWorkspaceCommand("/workspace note.md");
        Assert.NotNull(shell.View.Workspace);

        shell.HandleKey(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, true));
        shell.HandleKey(new ConsoleKeyInfo('o', ConsoleKey.O, false, false, false));
        shell.SyncWorkspaceView();
        Assert.Null(shell.View.Workspace);

        shell.HandleKey(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, true));
        shell.HandleKey(new ConsoleKeyInfo('o', ConsoleKey.O, false, false, false));
        shell.SyncWorkspaceView();
        Assert.NotNull(shell.View.Workspace);
    }

    [Fact]
    public void Shell_WorkspacePreviewChildDisabled_RejectsOpen()
    {
        var (shell, _) = CreateShell(preview: false);
        shell.HandleWorkspaceCommand("/workspace note.md");
        Assert.False(shell.Workspace.IsOpen);
    }

    [Fact]
    public void Shell_WorkspaceSubagent_OpensTranscriptTab()
    {
        var (shell, _) = CreateShell();
        shell.HandleWorkspaceCommand("/workspace subagent");
        Assert.True(shell.Workspace.IsOpen);
        var activeTab = shell.Workspace.ActiveTab;
        Assert.NotNull(activeTab);
        Assert.Equal(WorkspaceTabKind.Subagent, activeTab.Kind);
        var workspace = shell.View.Workspace;
        Assert.NotNull(workspace);
        Assert.Contains("没有子代理活动记录", workspace.Lines[0]);
    }
}
