namespace NativeTui.Tests.Terminal;

/// <summary>
/// 崩溃/退出路径终端恢复兜底测试 — CursorLifecycle.cs 注释契约兑现（"宿主全局异常兜底统一补发 Show"）：
/// 钩子触发时同步发射硬件光标 Show + bracketed paste Disable（幂等可重入），写失败静默（兜底不二抛）。
/// </summary>
[Collection("EnvFlags")]
public sealed class TerminalRestoreGuardTests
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

    /// <summary>钩子触发 — 发射 Show + bracketed paste Disable（对齐基准 ink.tsx:1472-1505 signal-exit 恢复链）。</summary>
    [Fact]
    public void Restore_EmitsCursorShow_AndBracketedPasteDisable()
    {
        var output = new StringWriter();
        using var guard = new TerminalRestoreGuard(output);

        guard.RestoreTerminalForTest();

        var text = output.ToString();
        Assert.Contains(CursorLifecycle.Show, text);
        Assert.Contains(DecPrivateMode.Disable(DecPrivateModeKind.BracketedPaste), text);
    }

    /// <summary>附加恢复序列（TASK151 kitty 键盘协议 pop）— 构造注入后随恢复一起发射（兜底路径对称关闭）。</summary>
    [Fact]
    public void Restore_WithExtraSequence_EmitsIt()
    {
        var output = new StringWriter();
        using var guard = new TerminalRestoreGuard(output, extraRestoreSequence: KittyKeyboardProtocol.Disable);

        guard.RestoreTerminalForTest();

        Assert.Contains(KittyKeyboardProtocol.Disable, output.ToString());
    }

    /// <summary>重复触发幂等 — 恢复序列可安全重入（多钩子同时触达不产生破坏）。</summary>
    [Fact]
    public void Restore_IsIdempotent_AcrossMultipleTriggers()
    {
        var output = new StringWriter();
        using var guard = new TerminalRestoreGuard(output);

        guard.RestoreTerminalForTest();
        guard.RestoreTerminalForTest();

        Assert.Contains(CursorLifecycle.Show, output.ToString());
    }

    /// <summary>写失败静默 — 兜底路径不因输出管道已死而二次抛出（崩溃场景输出可能已失效）。</summary>
    [Fact]
    public void Restore_SwallowsWriteFailure()
    {
        using var deadPipe = new DeadWriter();
        using var guard = new TerminalRestoreGuard(deadPipe);

        guard.RestoreTerminalForTest();
    }

    /// <summary>已 Dispose 后不再发射（正常退出路径由 WriteExit 对称恢复，guard 解除钩子）。</summary>
    [Fact]
    public void AfterDispose_NoFurtherEmission()
    {
        var output = new StringWriter();
        var guard = new TerminalRestoreGuard(output);
        guard.Dispose();

        guard.RestoreTerminalForTest();

        Assert.Equal(string.Empty, output.ToString());
    }

    /// <summary>Vim 光标形状开关开启 — 崩溃兜底同步复位默认光标（DECSCUSR 0 q）。</summary>
    [Fact]
    public void Enabled_CrashGuard_EmitsDefaultReset()
    {
        using var scope = new EnvScope("JCC_TUI_PARAM_VIM_CURSORSHAPE", "1");
        var output = new StringWriter();
        using var guard = new TerminalRestoreGuard(output);

        guard.RestoreTerminalForTest();

        Assert.Contains("\x1b[0 q", output.ToString());
    }

    /// <summary>Vim 光标形状开关关闭 — 兜底不追加复位序列（旧恢复序列逐字不变）。</summary>
    [Fact]
    public void Disabled_CrashGuard_EmitsNoReset()
    {
        var output = new StringWriter();
        using var guard = new TerminalRestoreGuard(output);

        guard.RestoreTerminalForTest();

        Assert.DoesNotContain("\x1b[0 q", output.ToString());
    }

    /// <summary>写入即抛的测试管道（模拟崩溃场景下已失效的 stdout）。</summary>
    private sealed class DeadWriter : StringWriter
    {
        public override void Write(char value) => throw new IOException("pipe dead");

        public override void Write(string? value) => throw new IOException("pipe dead");

        public override void Write(ReadOnlySpan<char> buffer) => throw new IOException("pipe dead");

        public override void Flush() => throw new IOException("pipe dead");
    }
}
