namespace JoinCode.App.Builder;

/// <summary>
/// CLI 会话工厂 — CLI 宿主专属会话组装（ADR 0143 Step 3b 从 EngineSessionFactory 拆出）。
/// <para>引擎通用路径在引擎侧 EngineSessionFactory.CreateSessionAsync；此处补充 CLI 模块</para>
/// <para>（CliRegistration/Cli/Pipe）与终端日志 provider（ConsoleActor 串行化，ADR 0100）。</para>
/// </summary>
public static class CliSessionFactory {
    /// <summary>
    /// 创建 CLI 引擎会话 — 含全部 CLI 模块（CliRegistration/Cli/Pipe + 引擎通用五模块）。
    /// CLI 的 Program.Main/McpCommand/BridgeServeCommand 调用此方法。
    /// </summary>
    public static Task<EngineSessionFactory.Result> CreateCliSessionAsync(
        CommandLineOptions options, IFileSystem fs, CancellationToken cancellationToken = default) {
        // ADR 0100: 有 ConsoleActor 走 Actor 串行化；-p 非交互 / mcp serve / bridge 没有 Actor，
        // 仍走 ConsoleActorLoggerProvider（写 stderr、堆栈仅 JCC_DEBUGLOG 出现）——
        // 返回 null 会让引擎回退 AddConsole，异常堆栈整段打在用户屏幕上。
        var consoleActor = Cli.TerminalHelper.GetConsoleActor();
        ILoggerProvider loggerProvider = consoleActor is not null
            ? new Cli.Display.ConsoleActorLoggerProvider(consoleActor)
            : new Cli.Display.ConsoleActorLoggerProvider(Cli.Display.ConsoleActorLoggerProvider.WriteToStderr);

        return EngineSessionFactory.CreateSessionAsync(
            options, fs, CliModuleCatalog.Create(), loggerProvider, cancellationToken);
    }
}
