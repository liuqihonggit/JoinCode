namespace JoinCode.Cli.Display;

/// <summary>
/// 自定义 LoggerProvider — 直接输出到 ConsoleActor，确保 logger 输出经过 Actor 串行化。
/// <para>替代 AddConsole（AnsiLogConsole 在构造时捕获 Console.Out，可能绕过 SetOut 重定向）。</para>
/// <para>格式对齐 AddConsole 的 simple formatter：warn: CategoryName[EventId]\n      Message</para>
/// <para>架构决策见 ADR 0100。</para>
/// <para>无 ConsoleActor 的路径（-p 非交互 / mcp serve / bridge）经 <see cref="WriteToStderr"/> 走同一套格式与堆栈规则 —
/// 否则引擎回退到 AddConsole，异常堆栈整段打在用户屏幕上（真机：git 不在 PATH 时 /worktree 打出 6 行 at ...）。</para>
/// </summary>
public sealed class ConsoleActorLoggerProvider : ILoggerProvider {
    private readonly Action<string> _writeLine;
    private readonly LogLevel _minLevel;

    /// <summary>
    /// 构造 LoggerProvider — 绑定到指定 ConsoleActor 并按最低级别过滤
    /// </summary>
    /// <param name="actor">ConsoleActor 实例，logger 输出将经过其串行化</param>
    /// <param name="minLevel">最低日志级别，低于此级别的日志被丢弃</param>
    public ConsoleActorLoggerProvider(ConsoleActor actor, LogLevel minLevel = LogLevel.Warning)
        : this(actor.WriteLine, minLevel) {
    }

    /// <summary>
    /// 构造 LoggerProvider — 直接写文本输出（无 Actor 的终端路径传 <see cref="WriteToStderr"/>）
    /// </summary>
    /// <param name="writeLine">写出一行文本的委托</param>
    /// <param name="minLevel">最低日志级别，低于此级别的日志被丢弃</param>
    public ConsoleActorLoggerProvider(Action<string> writeLine, LogLevel minLevel = LogLevel.Warning) {
        _writeLine = writeLine;
        _minLevel = minLevel;
    }

    /// <summary>
    /// 无 ConsoleActor 时的终端出口 — 写 stderr（与引擎原 AddConsole 的 LogToStandardErrorThreshold=Trace 一致，不污染 stdout 的 JSON 输出）
    /// </summary>
    public static Action<string> WriteToStderr => static text => Console.Error.WriteLine(text);

    /// <summary>
    /// 创建指定分类名称的 logger 实例
    /// </summary>
    /// <param name="name">logger 分类名称</param>
    /// <returns>绑定到输出的 logger 实例</returns>
    public ILogger CreateLogger(string name) => new ConsoleActorLogger(name, _writeLine, _minLevel);

    /// <summary>
    /// 释放资源 — 无托管资源需要释放
    /// </summary>
    public void Dispose() { }
}

internal sealed class ConsoleActorLogger : ILogger {
    private readonly string _name;
    private readonly Action<string> _writeLine;
    private readonly LogLevel _minLevel;

    internal ConsoleActorLogger(string name, Action<string> writeLine, LogLevel minLevel) {
        _name = name;
        _writeLine = writeLine;
        _minLevel = minLevel;
    }

    /// <summary>开始日志作用域 — 不支持作用域，返回 null</summary>
    /// <typeparam name="TState">作用域状态类型</typeparam>
    /// <param name="state">作用域状态</param>
    /// <returns>null（不支持作用域）</returns>
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    /// <summary>判断指定日志级别是否启用 — 不低于最低级别即启用</summary>
    /// <param name="logLevel">要判断的日志级别</param>
    /// <returns>启用返回 true，否则 false</returns>
    public bool IsEnabled(LogLevel logLevel) => logLevel >= _minLevel;

    /// <summary>记录日志 — 格式化后经 ConsoleActor 串行化输出</summary>
    /// <typeparam name="TState">日志状态类型</typeparam>
    /// <param name="logLevel">日志级别</param>
    /// <param name="eventId">事件 ID</param>
    /// <param name="state">日志状态</param>
    /// <param name="exception">异常对象</param>
    /// <param name="formatter">格式化函数</param>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) {
        if (!IsEnabled(logLevel)) return;

        var message = formatter(state, exception);
        if (string.IsNullOrEmpty(message) && exception is null) return;

        var levelStr = logLevel switch {
            LogLevel.Trace => "trce",
            LogLevel.Debug => "dbug",
            LogLevel.Information => "info",
            LogLevel.Warning => "warn",
            LogLevel.Error => "fail",
            LogLevel.Critical => "crit",
            _ => "????"
        };

        var sb = new StringBuilder();
        sb.Append(levelStr).Append(": ").Append(_name);
        if (eventId.Id != 0)
            sb.Append('[').Append(eventId.Id).Append(']');
        sb.Append('\n').Append("      ").Append(message);

        if (exception is not null) {
            sb.Append('\n').Append("      ").Append(exception.GetType().FullName).Append(": ").Append(exception.Message);
            // 堆栈只在调试日志（JCC_DEBUGLOG=1）里出现 —— 日志行会直接进终端，
            // 一行 at JoinCode... 对用户是噪音，而且会掩盖真正要读的那句消息。
            if (JoinCode.Abstractions.Utils.Diagnostics.Diag.IsDebugLog && exception.StackTrace is not null) {
                var stackLines = exception.StackTrace.Split('\n');
                foreach (var line in stackLines)
                    sb.Append('\n').Append("      ").Append(line.TrimStart());
            }
        }

        _writeLine(sb.ToString());
    }
}