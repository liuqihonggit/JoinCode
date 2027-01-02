namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK426 — Ctrl+鼠标滚轮界面密度缩放与 TuiSpacing 联动测试：
/// SGR b=80/81（Ctrl 位 0x10）经 KeyPressMouseParser → MouseController 优先走 TuiZoom，
/// 不滚动主视图/不移动对话框焦点；TuiZoom.DensityOffset 统一叠加到 TuiSpacing 各 token；
/// Interaction.CtrlWheelZoom=0 时回退旧行为（当普通滚轮滚动）。
/// 注：TuiZoom 会话偏移是进程级全局静态，测试项目经 TestParallelization 全局串行，
/// 避免与其它读写 TuiSpacing 环境变量的测试并行串扰。
/// </summary>
public sealed class CtrlWheelZoomTests
{
    private static KeyPress MouseKey(MouseKind kind, bool ctrl = false, bool shift = false) =>
        new(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(kind, MouseButton.Left, 1, 1, Shift: shift, Meta: false, Ctrl: ctrl));

    private static ReplShell CreateShell(bool inline = false, IReadOnlyList<IScrollItem>? seeds = null)
    {
        var shell = new ReplShell(
            new FakeReplEngine(),
            new BannerItem("1.0.0", "test-model", "按量计费", "/tmp"),
            new StringWriter(),
            new ReplShellOptions
            {
                Inline = inline,
                SizeSource = new FakeTerminalSizeSource(80, 24),
                SeedMessages = seeds,
                Selection = new SelectionState(static () => 0),
            });
        shell.SeedContent();
        return shell;
    }

    private static IReadOnlyList<IScrollItem> TallSeeds(int count) =>
        Enumerable.Range(1, count).Select(static i => (IScrollItem)new AssistantMessageItem($"第 {i} 条消息 — Ctrl+滚轮密度测试填充内容")).ToList();

    private static void WithEnv(string name, string? value, Action action)
    {
        var previous = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
        try
        {
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, previous);
            TuiZoom.Reset();
        }
    }

    [Fact]
    public void CtrlWheelUp_IncreasesDensityAndDoesNotScrollMain()
    {
        WithEnv("JCC_TUI_PARAM_INTERACTION_CTRLWHEELZOOM", "1", () =>
        {
            TuiZoom.Reset();
            var shell = CreateShell(inline: false, seeds: TallSeeds(30));
            shell.RenderAndFlush();
            var before = shell.View.Messages.ScrollTop;
            Assert.True(before > 0, "前置：内容超出视口，主视图可滚动");

            shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, ctrl: true));

            Assert.Equal(1, TuiZoom.Level);
            Assert.Equal(before, shell.View.Messages.ScrollTop);
            Assert.Equal(3, TuiSpacing.PageGutterX);
            Assert.Equal(2, TuiSpacing.BlockGap);
            shell.RenderAndFlush();
            Assert.Contains("界面密度", shell.View.Footer?.Notifications?.Current ?? string.Empty);
            Assert.Contains("宽松", shell.View.Footer?.Notifications?.Current ?? string.Empty);
        });
    }

    [Fact]
    public void CtrlWheelDown_ReturnsToStandardAndScrollsNothing()
    {
        WithEnv("JCC_TUI_PARAM_INTERACTION_CTRLWHEELZOOM", "1", () =>
        {
            TuiZoom.Reset();
            var shell = CreateShell(inline: false, seeds: TallSeeds(30));
            shell.RenderAndFlush();
            var before = shell.View.Messages.ScrollTop;

            shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, ctrl: true));
            shell.HandleRawKeyPress(MouseKey(MouseKind.WheelDown, ctrl: true));

            Assert.Equal(0, TuiZoom.Level);
            Assert.Equal(0, TuiZoom.DensityOffset);
            Assert.Equal(before, shell.View.Messages.ScrollTop);
            Assert.Equal(2, TuiSpacing.PageGutterX);
            Assert.Equal(1, TuiSpacing.BlockGap);
        });
    }

    [Fact]
    public void CtrlWheel_WithPermissionDialogOpen_SkipsModalFocusAndZooms()
    {
        WithEnv("JCC_TUI_PARAM_INTERACTION_CTRLWHEELZOOM", "1", () =>
        {
            TuiZoom.Reset();
            var shell = CreateShell(inline: false);
            shell.RenderAndFlush();
            shell.Permission.Begin(new PermissionRequest("Read", "a.cs 预览"));
            var focusBefore = shell.Permission.FocusIndex;

            shell.HandleRawKeyPress(MouseKey(MouseKind.WheelDown, ctrl: true));

            Assert.Equal(focusBefore, shell.Permission.FocusIndex);
            Assert.Equal(-1, TuiZoom.Level);
            Assert.Equal(1, TuiSpacing.PageGutterX);
            Assert.Equal(0, TuiSpacing.BlockGap);
        });
    }

    [Fact]
    public void CtrlWheelDisabled_FallsBackToPlainWheelScroll()
    {
        WithEnv("JCC_TUI_PARAM_INTERACTION_CTRLWHEELZOOM", "0", () =>
        {
            TuiZoom.Reset();
            var shell = CreateShell(inline: false, seeds: TallSeeds(30));
            shell.RenderAndFlush();
            var before = shell.View.Messages.ScrollTop;
            Assert.True(before > 0, "前置：内容超出视口，主视图可滚动");

            shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, ctrl: true));

            Assert.Equal(0, TuiZoom.Level);
            Assert.Equal(before - 1, shell.View.Messages.ScrollTop);
            Assert.Equal(2, TuiSpacing.PageGutterX);
            Assert.Equal(1, TuiSpacing.BlockGap);
        });
    }

    [Fact]
    public void CtrlWheel_WithShiftModifier_DoesNotZoomAndScrolls()
    {
        WithEnv("JCC_TUI_PARAM_INTERACTION_CTRLWHEELZOOM", "1", () =>
        {
            TuiZoom.Reset();
            var shell = CreateShell(inline: false, seeds: TallSeeds(30));
            shell.RenderAndFlush();
            var before = shell.View.Messages.ScrollTop;

            shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, ctrl: true, shift: true));

            Assert.Equal(0, TuiZoom.Level);
            Assert.Equal(before - 1, shell.View.Messages.ScrollTop);
        });
    }

    [Fact]
    public void ZoomStep_ClampsAtBounds_AndAllSpacingTokensFollowDensity()
    {
        WithEnv("JCC_TUI_PARAM_ZOOM_DENSITYLEVEL", "0", () =>
        {
            TuiZoom.Reset();
            Assert.Equal(0, TuiZoom.Level);
            Assert.Equal(2, TuiSpacing.PageGutterX);
            Assert.Equal(1, TuiSpacing.BlockGap);
            Assert.Equal(1, TuiSpacing.BannerBottomGap);
            Assert.Equal(1, TuiSpacing.InputPaddingX);
            Assert.Equal(1, TuiSpacing.InputGapY);
            Assert.Equal(1, TuiSpacing.SuggestionPaddingX);
            Assert.Equal(1, TuiSpacing.SuggestionPaddingY);
            Assert.Equal(1, TuiSpacing.DialogPaddingX);
            Assert.Equal(1, TuiSpacing.MarkdownBlockGap);

            Assert.True(TuiZoom.Step(-1));
            Assert.True(TuiZoom.Step(-1));
            Assert.False(TuiZoom.Step(-1));
            Assert.Equal(-2, TuiZoom.Level);
            Assert.Equal("极紧凑", TuiZoom.LevelLabel);
            Assert.Equal(0, TuiSpacing.PageGutterX);
            Assert.Equal(0, TuiSpacing.BlockGap);
            Assert.Equal(0, TuiSpacing.BannerBottomGap);
            Assert.Equal(0, TuiSpacing.InputPaddingX);
            Assert.Equal(0, TuiSpacing.InputGapY);
            Assert.Equal(0, TuiSpacing.SuggestionPaddingX);
            Assert.Equal(0, TuiSpacing.SuggestionPaddingY);
            Assert.Equal(0, TuiSpacing.DialogPaddingX);
            Assert.Equal(0, TuiSpacing.MarkdownBlockGap);

            Assert.True(TuiZoom.Step(1));
            Assert.True(TuiZoom.Step(1));
            Assert.True(TuiZoom.Step(1));
            Assert.True(TuiZoom.Step(1));
            Assert.False(TuiZoom.Step(1));
            Assert.Equal(2, TuiZoom.Level);
            Assert.Equal("超宽松", TuiZoom.LevelLabel);
            Assert.Equal(4, TuiSpacing.PageGutterX);
            Assert.Equal(3, TuiSpacing.BlockGap);
            Assert.Equal(3, TuiSpacing.BannerBottomGap);
            Assert.Equal(3, TuiSpacing.InputPaddingX);
            Assert.Equal(3, TuiSpacing.InputGapY);
            Assert.Equal(3, TuiSpacing.SuggestionPaddingX);
            Assert.Equal(3, TuiSpacing.SuggestionPaddingY);
            Assert.Equal(3, TuiSpacing.DialogPaddingX);
            Assert.Equal(3, TuiSpacing.MarkdownBlockGap);

            TuiZoom.Reset();
            Assert.Equal(0, TuiZoom.Level);
            Assert.Equal("界面密度 · 标准（0）", TuiZoom.StepNotice());
        });
    }

    [Fact]
    public void ZoomBaseLevel_FromParam_AndOffsetKeepsRelativeClamp()
    {
        WithEnv("JCC_TUI_PARAM_ZOOM_DENSITYLEVEL", "2", () =>
        {
            TuiZoom.Reset();
            Assert.Equal(2, TuiZoom.BaseLevel);
            Assert.Equal(2, TuiZoom.Level);
            Assert.False(TuiZoom.Step(1));
            Assert.True(TuiZoom.Step(-1));
            Assert.Equal(1, TuiZoom.Level);
            Assert.Equal("界面密度 · 宽松（+1）", TuiZoom.StepNotice());
            TuiZoom.Reset();
            Assert.Equal(2, TuiZoom.Level);
        });
    }
}
