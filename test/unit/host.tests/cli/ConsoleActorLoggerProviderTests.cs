namespace Host.Tests.Cli;

/// <summary>
/// 终端日志格式契约 — 无 ConsoleActor 的路径（-p 非交互 / mcp serve / bridge）也必须走同一套规则：
/// 错误行带消息与异常类型，但不把 at ... 堆栈打到用户屏幕上（真机：git 不在 PATH 时 /worktree 打出 6 行堆栈）。
/// </summary>
public sealed class ConsoleActorLoggerProviderTests {
    private static Exception ThrownInvalidOperation() {
        try {
            throw new InvalidOperationException("An error occurred trying to start process 'git'");
        } catch (Exception ex) {
            return ex;
        }
    }

    [Fact]
    public void Log_ErrorWithException_HidesStackFramesFromTerminal() {
        var lines = new List<string>();
        var logger = new JoinCode.Cli.Display.ConsoleActorLoggerProvider(lines.Add).CreateLogger("IO.ProcessService.GitCommandRunner");

        logger.LogError(ThrownInvalidOperation(), "执行 Git 命令失败: git worktree list --porcelain");

        var text = string.Join("\n", lines);
        text.Should().Contain("fail: IO.ProcessService.GitCommandRunner");
        text.Should().Contain("执行 Git 命令失败: git worktree list --porcelain");
        text.Should().Contain("System.InvalidOperationException: An error occurred trying to start process 'git'");
        if (!JoinCode.Abstractions.Utils.Diagnostics.Diag.IsDebugLog)
            text.Should().NotContain("   at ", "非调试模式下堆栈不进终端（仅 JCC_DEBUGLOG=1 才出现）");
    }

    [Fact]
    public void Log_BelowMinLevel_IsDropped() {
        var lines = new List<string>();
        var logger = new JoinCode.Cli.Display.ConsoleActorLoggerProvider(lines.Add).CreateLogger("Some.Category");

        logger.LogDebug("debug noise");
        logger.LogInformation("info noise");

        lines.Should().BeEmpty("默认 minLevel=Warning，info/debug 不应打到终端");
    }
}