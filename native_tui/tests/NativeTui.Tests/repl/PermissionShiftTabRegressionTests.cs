namespace NativeTui.Tests.Repl;

/// <summary>
/// 真机回归（TASK422 后修）：WT/ConPTY 启用 kitty 键盘协议后 Shift+Tab 实际发送 CSI 9;130u
/// （以及旧通道 ESC[Z / CSI 9;2u）。本组覆盖原始字节 → RawStdinPump → ReplShell 全链路：
/// 空闲、补全激活、回合忙态、权限确认挂起态都切换权限模式；且引擎回执后 footer 模式与提示同步。
/// </summary>
public sealed class PermissionShiftTabRegressionTests
{
    /// <summary>测试命令集（用于激活斜杠补全）。</summary>
    private static readonly IReadOnlyList<CommandSuggestion> Commands =
    [
        new("help", "显示帮助", [], IsHidden: false),
        new("hello", "问候", [], IsHidden: false),
    ];

    /// <summary>构造带命令清单的测试 shell（默认键位表 — chat:cycleMode = shift+tab）。</summary>
    private static (ReplShell Shell, FakeReplEngine Engine) CreateShell()
    {
        var engine = new FakeReplEngine();
        var banner = new BannerItem("1.0.0", "test-model", "API 按量计费", "/tmp");
        var shell = new ReplShell(engine, banner, new StringWriter(), new ReplShellOptions { Commands = Commands });
        shell.SeedContent();
        return (shell, engine);
    }

    /// <summary>原始终端字节 → 生产解码/解析/通道全链（RawStdinPump.FeedBytesForTest 经 UTF-8 解码与 KeyPressParser）。</summary>
    private static void FeedRawBytes(ReplShell shell, string raw)
    {
        using var pump = new RawStdinPump(querier: null, clock: () => 0, startReader: false);
        pump.FeedBytesForTest(Encoding.UTF8.GetBytes(raw));
        pump.Drain(shell.HandleRawKeyPress);
    }

    /// <summary>键入文本（经 ConsoleKey 全链，触发建议刷新）。</summary>
    private static void Type(ReplShell shell, string text)
    {
        foreach (var c in text)
        {
            shell.HandleKey(new ConsoleKeyInfo(c, ConsoleKey.None, false, false, false));
        }
    }

    /// <summary>空闲态：三种合法 Shift+Tab 原始序列都向后端发 plan（模式循环第一步）。</summary>
    [Theory]
    [InlineData("\u001b[Z")]       // 传统 xterm backtab（ReadKey/VT 退化路径）
    [InlineData("\u001b[9;2u")]    // kitty CSI u：Shift+Tab
    [InlineData("\u001b[9;130u")]  // WT/ConPTY kitty flags=1 真机实测：128+Shift 附加位
    public void RawShiftTab_Idle_RequestsNextPermissionMode(string raw)
    {
        var (shell, engine) = CreateShell();

        FeedRawBytes(shell, raw);

        Assert.Equal(["plan"], engine.PermissionModes);
        Assert.Equal(string.Empty, shell.Input.Text);
    }

    /// <summary>补全激活态：Shift+Tab 不得被当成 Tab 接受补全，必须切权限且保留输入。</summary>
    [Fact]
    public void RawKittyShiftTab_WithSlashSuggestions_DoesNotAcceptSuggestion_CyclesPermission()
    {
        var (shell, engine) = CreateShell();
        Type(shell, "/he");
        Assert.True(shell.Suggester?.IsActive);

        FeedRawBytes(shell, "\u001b[9;130u");

        Assert.Equal(["/he"], [shell.Input.Text]); // 未被补全成 "/help "
        Assert.True(shell.Suggester?.IsActive);
        Assert.Equal(["plan"], engine.PermissionModes);
    }

    /// <summary>回合忙态（spinner/生成中）不拦截 Shift+Tab，仍切权限模式。</summary>
    [Fact]
    public void RawKittyShiftTab_BusyTurn_CyclesPermissionMode()
    {
        var (shell, engine) = CreateShell();
        engine.Events.Enqueue(new BridgeEvent.TurnStarted());
        shell.DrainEngine();
        Assert.True(shell.IsBusy);

        FeedRawBytes(shell, "\u001b[9;130u");

        Assert.Equal(["plan"], engine.PermissionModes);
        Assert.True(shell.IsBusy);
    }

    /// <summary>权限确认对话框挂起态：真实 kitty 序列也转发 ModeCycleRequested（不吞键、不误当 Tab 输入框切换）。</summary>
    [Fact]
    public void RawKittyShiftTab_PermissionDialogPending_ForwardsModeCycle()
    {
        var (shell, engine) = CreateShell();
        engine.Events.Enqueue(new BridgeEvent.TurnStarted());
        engine.Events.Enqueue(new BridgeEvent.PermissionRequest("Bash", "运行演示命令"));
        shell.DrainEngine();
        Assert.True(shell.Permission.IsPending);

        FeedRawBytes(shell, "\u001b[9;130u");

        Assert.True(shell.Permission.IsPending);
        Assert.False(shell.Permission.FeedbackInputActive);
        Assert.Equal(["plan"], engine.PermissionModes);
    }

    /// <summary>模式循环 + 引擎回执后 footer 模式/文案同步（auto→plan→ask→bypass→unattended→auto）。</summary>
    [Fact]
    public void RawKittyShiftTab_FullCycle_FooterAndInputModeLabelSyncWithEngineReceipt()
    {
        var (shell, engine) = CreateShell();
        Assert.Equal(PermissionMode.Auto, shell.View.Footer.Mode);

        (string Requested, PermissionMode Mode, string FooterExpects)[] steps =
        [
            ("plan", PermissionMode.Plan, "⏸ 计划模式 已开启"),
            ("ask", PermissionMode.Ask, "⏵⏵ 询问模式 已开启"),
            ("bypass", PermissionMode.Bypass, "⏵⏵ 全放行 已开启"),
            ("unattended", PermissionMode.Unattended, "⏵⏵ 无人值守 已开启"),
            ("auto", PermissionMode.Auto, "? 查看快捷键"),
        ];

        foreach (var (requested, mode, footerExpects) in steps)
        {
            FeedRawBytes(shell, "\u001b[9;130u");
            Assert.Equal(requested, engine.PermissionModes[^1]);

            // 回执前 footer 不本地直改（引擎事件为准）
            Assert.NotEqual(mode, shell.View.Footer.Mode);
            engine.Events.Enqueue(new BridgeEvent.PermissionModeChanged(requested));
            shell.DrainEngine();
            Assert.Equal(mode, shell.View.Footer.Mode);

            // footer 实际渲染文本与输入框右上角模式标签同源同步
            using var screen = new Screen(cols: 70, rows: 1);
            new FooterBar().Render(screen, new Rect(0, 0, 70, 1), Theme.Dark, new FooterState { Mode = shell.View.Footer.Mode });
            Assert.Contains(footerExpects, RowText.Of(screen, 0, 0, 70));
            Assert.Equal(requested, PermissionModeInfo.ToValue(shell.View.Footer.Mode));
        }

        Assert.Equal(["plan", "ask", "bypass", "unattended", "auto"], engine.PermissionModes);
    }
}
