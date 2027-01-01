namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK413 — TUI 本地命令 /find 与 /reload-tui 以及 /theme auto 的终端背景联动：
/// ① /find [关键词]（对齐 Kimi Code 2.9）：本地拦截进入详细转录并打开搜索栏，带关键词直接预填并定位到匹配，
/// 不透传引擎；开关关闭时回落普通提交；
/// ② /reload-tui（对齐 Kimi Code 2.12）：重读用户键位、清空 @ 索引、重读主题并汇报；
/// ③ /theme auto（对齐 Kimi Code 2.11）：终端背景探测结果优先于按小时解析。
/// </summary>
public sealed class FindReloadTuiCommandTests
{
    private static (ReplShell Shell, FakeReplEngine Engine) CreateShell(ReplShellOptions? options = null)
    {
        var engine = new FakeReplEngine();
        var shell = new ReplShell(engine, new BannerItem("1.0.0", "m", "b", "/tmp"), new StringWriter(),
            options ?? new ReplShellOptions { SizeSource = new FakeTerminalSizeSource(80, 24) });
        shell.SeedContent();
        return (shell, engine);
    }

    private static void Type(ReplShell shell, string text)
    {
        foreach (var ch in text)
        {
            shell.HandleKey(new ConsoleKeyInfo(ch, ConsoleKey.A, false, false, false));
        }
    }

    /// <summary>/find 带关键词：进入详细转录模态 + 搜索栏预填关键词 + 命中并定位首个匹配；引擎零提交。</summary>
    [Fact]
    public void FindCommand_WithQuery_EntersTranscriptSearchAndLocatesMatch()
    {
        var (shell, engine) = CreateShell();
        engine.Events.Enqueue(new BridgeEvent.AssistantMessage("第一处 needle 命中"));
        engine.Events.Enqueue(new BridgeEvent.AssistantMessage("无关回复"));
        engine.Events.Enqueue(new BridgeEvent.AssistantMessage("第二处 needle 命中"));
        shell.DrainEngine();

        Type(shell, "/find needle");
        shell.Submit();

        Assert.Empty(engine.Submits);
        Assert.True(shell.IsTranscriptMode);
        Assert.NotNull(shell.View.Transcript);
        var footer = shell.View.Transcript.Footer;
        Assert.Equal("needle", footer.SearchQuery);
        // 两条助手消息 + 转录里回显的用户命令 "/find needle" 本身也匹配 → 3
        Assert.Equal(3, footer.SearchCount);
        Assert.Equal(1, footer.SearchCurrent);
    }

    /// <summary>/find 无参数：只打开空搜索栏（不预填）；后续字符进搜索栏而非输入框。</summary>
    [Fact]
    public void FindCommand_NoArgs_OpensEmptySearchBar_KeysGoToSearch()
    {
        var (shell, engine) = CreateShell();
        engine.Events.Enqueue(new BridgeEvent.AssistantMessage("错误修复完成"));
        shell.DrainEngine();

        Type(shell, "/find");
        shell.Submit();

        Assert.Empty(engine.Submits);
        Assert.True(shell.IsTranscriptMode);
        Assert.NotNull(shell.View.Transcript);
        Assert.Equal(string.Empty, shell.View.Transcript.Footer.SearchQuery);

        Type(shell, "错误");
        Assert.Equal("错误", shell.View.Transcript.Footer.SearchQuery);
        Assert.Equal(1, shell.View.Transcript.Footer.SearchCount);
        Assert.Equal(string.Empty, shell.Input.Text);
    }

    /// <summary>/find 开关关闭（ReplShell.FindCommand=false）：按普通文本提交给引擎，不进转录。</summary>
    [Fact]
    public void FindCommand_Disabled_FallsThroughToEngine()
    {
        var (shell, engine) = CreateShell();
        shell.FindCommand = false;

        Type(shell, "/find needle");
        shell.Submit();

        Assert.False(shell.IsTranscriptMode);
        Assert.Contains("/find needle", engine.Submits);
    }

    /// <summary>/theme auto + 终端浅色背景探测 → 无论当前几点都选 Light 色板（跟随终端深浅色）。</summary>
    [Fact]
    public void ThemeAuto_WithLightTerminalBackground_SelectsLight()
    {
        var (shell, engine) = CreateShell(new ReplShellOptions
        {
            SizeSource = new FakeTerminalSizeSource(80, 24),
            IsLightTerminalBackground = () => true,
        });

        Type(shell, "/theme auto");
        shell.Submit();

        Assert.Empty(engine.Submits);
        Assert.Same(Theme.Light, shell._collab.Theme);
    }

    /// <summary>/theme auto + 终端深色背景探测 → 无论当前几点都选 Dark 色板。</summary>
    [Fact]
    public void ThemeAuto_WithDarkTerminalBackground_SelectsDark()
    {
        var (shell, _) = CreateShell(new ReplShellOptions
        {
            SizeSource = new FakeTerminalSizeSource(80, 24),
            IsLightTerminalBackground = () => false,
        });

        Type(shell, "/theme auto");
        shell.Submit();

        Assert.Same(Theme.Dark, shell._collab.Theme);
    }

    /// <summary>/reload-tui：重读键位文件（把 chat:submit 改绑 f9 → Return 不再映射提交）、
    /// 应用宿主重读出的主题（light）、汇报重载结果；全程不透传引擎。</summary>
    [Fact]
    public async Task ReloadTuiCommand_ReloadsKeybindingsAndTheme_ReportsResult()
    {
        var keybindingPath = Path.Combine(Path.GetTempPath(), "jcc-reload-tui-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(keybindingPath, """{"chat": {"chat:submit": ["f9"]}}""");
        try
        {
            var (shell, engine) = CreateShell(new ReplShellOptions
            {
                SizeSource = new FakeTerminalSizeSource(80, 24),
                KeybindingConfigPath = keybindingPath,
                ReloadTuiAsync = () => Task.FromResult<string?>(ThemeSelection.LightName),
            });
            Assert.Equal(KeybindingAction.ChatSubmit,
                shell._keybindings.MatchAction(KeybindingContext.Chat, KeyPress.Named(KeyKind.Return)));

            Type(shell, "/reload-tui");
            shell.Submit();

            Assert.Empty(engine.Submits);
            var reported = false;
            for (var i = 0; i < 40 && !reported; i++)
            {
                await Task.Delay(10);
                shell.DrainEngine();
                reported = shell.View.Messages.Items.OfType<AssistantMessageItem>().Any(m => m.Text.Contains("已重载 TUI"));
            }

            Assert.True(reported, "异步主题重读结果未在收敛窗内消费");
            var feedback = shell.View.Messages.Items.OfType<AssistantMessageItem>().Last(m => m.Text.Contains("已重载 TUI"));
            Assert.Contains("键位已重新加载", feedback.Text);
            Assert.Contains("主题: light", feedback.Text);
            Assert.Same(Theme.Light, shell._collab.Theme);
            // 键位表已替换：Return 不再映射 chat:submit（用户文件改绑为 f9）
            Assert.Null(shell._keybindings.MatchAction(KeybindingContext.Chat, KeyPress.Named(KeyKind.Return)));
        }
        finally
        {
            File.Delete(keybindingPath);
        }
    }

    /// <summary>/reload-tui 无主题重读委托：立即汇报（主题未变更），仍不透传引擎。</summary>
    [Fact]
    public void ReloadTuiCommand_WithoutReloadDelegate_ReportsImmediately()
    {
        var (shell, engine) = CreateShell();

        Type(shell, "/reload-tui");
        shell.Submit();

        Assert.Empty(engine.Submits);
        var feedback = shell.View.Messages.Items.OfType<AssistantMessageItem>().Last();
        Assert.Contains("已重载 TUI", feedback.Text);
        Assert.Contains("主题未变更", feedback.Text);
    }

    /// <summary>/reload-tui 带参数：提示不接受参数，不执行重载、不透传引擎。</summary>
    [Fact]
    public void ReloadTuiCommand_WithArguments_ShowsGuidance()
    {
        var (shell, engine) = CreateShell();

        Type(shell, "/reload-tui now");
        shell.Submit();

        Assert.Empty(engine.Submits);
        var feedback = shell.View.Messages.Items.OfType<AssistantMessageItem>().Last();
        Assert.Contains("不接受参数", feedback.Text);
    }

    /// <summary>/reload-tui 开关关闭（ReloadTuiCommand=false）：按普通文本提交给引擎。</summary>
    [Fact]
    public void ReloadTuiCommand_Disabled_FallsThroughToEngine()
    {
        var (shell, engine) = CreateShell();
        shell.ReloadTuiCommand = false;

        Type(shell, "/reload-tui");
        shell.Submit();

        Assert.Contains("/reload-tui", engine.Submits);
    }
}
