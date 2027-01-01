namespace NativeTui.Tests.Repl.Vim;

/// <summary>
/// Vim 模式光标形状切换（<c>Vim.CursorShape</c>，对齐 Codex 0.180 steady block/bar）测试：
/// 开关关闭（默认 0）零序列发射；开启时 INSERT → NORMAL 发稳定块状（DECSCUSR 2 q）、
/// NORMAL → INSERT 发稳定竖线（DECSCUSR 6 q）；复位路径发默认光标（DECSCUSR 0 q）。
/// 序列通道为 Shell 注入的 <see cref="StringWriter"/>（对齐 VimWiringTests 接线形态）。
/// </summary>
[Collection("EnvFlags")]
public sealed class VimCursorShapeTests
{
    /// <summary>环境变量 scope — 设置覆盖值并在 Dispose 还原原始值（null = 未设置）。</summary>
    private sealed class EnvScope : IDisposable
    {
        private readonly string _var;
        private readonly string? _original;

        public EnvScope(string var, string? value)
        {
            _var = var;
            _original = Environment.GetEnvironmentVariable(_var);
            Environment.SetEnvironmentVariable(_var, value);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(_var, _original);
    }

    private sealed class Harness
    {
        public ReplShell Shell { get; }
        private readonly StringWriter _output;

        private Harness(ReplShell shell, StringWriter output)
        {
            Shell = shell;
            _output = output;
        }

        public static Harness Create()
        {
            var engine = new FakeReplEngine();
            var output = new StringWriter();
            var shell = new ReplShell(engine, new BannerItem("0.0.0", "m", "b", "C:\\"), output, new ReplShellOptions { VimMode = true });
            shell.SeedContent();
            return new Harness(shell, output);
        }

        public string Sequences => _output.ToString();
    }

    private static void Type(ReplShell shell, string text)
    {
        foreach (var c in text)
        {
            shell.HandleKey(new ConsoleKeyInfo(c, ConsoleKey.None, false, false, false));
        }
    }

    private static void Press(ReplShell shell, char c) =>
        shell.HandleKey(new ConsoleKeyInfo(c, ConsoleKey.None, false, false, false));

    private static ConsoleKeyInfo Esc() => new('\0', ConsoleKey.Escape, false, false, false);

    /// <summary>默认关闭 — 模式切换全程不发射任何 DECSCUSR 光标形状序列（零行为变化契约）。</summary>
    [Fact]
    public void OffByDefault_ModeSwitch_EmitsNoCursorShapeSequence()
    {
        var harness = Harness.Create();
        Type(harness.Shell, "hello");
        harness.Shell.HandleKey(Esc());
        Press(harness.Shell, 'i');

        Assert.DoesNotContain("\x1b[2 q", harness.Sequences);
        Assert.DoesNotContain("\x1b[6 q", harness.Sequences);
        Assert.DoesNotContain("\x1b[0 q", harness.Sequences);
    }

    /// <summary>开启 — INSERT 态 Esc 切 NORMAL：发射稳定块状光标（DECSCUSR 2 q）。</summary>
    [Fact]
    public void Enabled_InsertToNormal_EmitsSteadyBlock()
    {
        using var scope = new EnvScope("JCC_TUI_PARAM_VIM_CURSORSHAPE", "1");
        var harness = Harness.Create();
        Type(harness.Shell, "hello");

        harness.Shell.HandleKey(Esc());

        Assert.NotNull(harness.Shell.Vim);
        var vim = harness.Shell.Vim;
        Assert.NotNull(vim);
        Assert.Equal(VimMode.Normal, vim.Mode);
        Assert.Contains("\x1b[2 q", harness.Sequences);
    }

    /// <summary>开启 — NORMAL 态 i 回 INSERT：发射稳定竖线光标（DECSCUSR 6 q）。</summary>
    [Fact]
    public void Enabled_NormalToInsert_EmitsSteadyBar()
    {
        using var scope = new EnvScope("JCC_TUI_PARAM_VIM_CURSORSHAPE", "1");
        var harness = Harness.Create();
        Type(harness.Shell, "hello");
        harness.Shell.HandleKey(Esc());

        Press(harness.Shell, 'i');

        Assert.NotNull(harness.Shell.Vim);
        var vim = harness.Shell.Vim;
        Assert.NotNull(vim);
        Assert.Equal(VimMode.Insert, vim.Mode);
        Assert.Contains("\x1b[6 q", harness.Sequences);
    }

    /// <summary>开启 — 复位路径发射默认光标形状（DECSCUSR 0 q）。</summary>
    [Fact]
    public void Enabled_ResetCursorShape_EmitsDefault()
    {
        using var scope = new EnvScope("JCC_TUI_PARAM_VIM_CURSORSHAPE", "1");
        var harness = Harness.Create();

        harness.Shell.ResetVimCursorShape();

        Assert.Contains("\x1b[0 q", harness.Sequences);
    }

    /// <summary>关闭 — 复位路径零发射（开关关闭不发任何新序列）。</summary>
    [Fact]
    public void Disabled_ResetCursorShape_EmitsNothing()
    {
        var harness = Harness.Create();

        harness.Shell.ResetVimCursorShape();

        Assert.DoesNotContain("\x1b[0 q", harness.Sequences);
    }

    /// <summary>开启 — 装配即落初始 INSERT 竖线形状（构造期 ApplyVimCursorShape 首帧发射）。</summary>
    [Fact]
    public void Enabled_Construct_EmitsInitialInsertBar()
    {
        using var scope = new EnvScope("JCC_TUI_PARAM_VIM_CURSORSHAPE", "1");
        var harness = Harness.Create();

        Assert.NotNull(harness.Shell.Vim);
        var vim = harness.Shell.Vim;
        Assert.NotNull(vim);
        Assert.Equal(VimMode.Insert, vim.Mode);
        Assert.Contains("\x1b[6 q", harness.Sequences);
    }

    /// <summary>开启 — 正常退出 WriteExit 尾对称复位默认光标（DECSCUSR 0 q）。</summary>
    [Fact]
    public void Enabled_WriteExit_EmitsDefaultReset()
    {
        using var scope = new EnvScope("JCC_TUI_PARAM_VIM_CURSORSHAPE", "1");
        var harness = Harness.Create();

        harness.Shell.WriteExit();

        Assert.Contains("\x1b[0 q", harness.Sequences);
    }

    /// <summary>关闭 — WriteExit 不追加光标形状复位序列（旧退出序列逐字不变）。</summary>
    [Fact]
    public void Disabled_WriteExit_EmitsNoReset()
    {
        var harness = Harness.Create();

        harness.Shell.WriteExit();

        Assert.DoesNotContain("\x1b[0 q", harness.Sequences);
    }
}
