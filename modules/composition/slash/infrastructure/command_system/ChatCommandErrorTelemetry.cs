namespace JoinCode.ChatCommands;

/// <summary>
/// 命令内部已捕获错误的遥测作用域 — 命令自身用 <see cref="ChatCommandBase.HandleError"/> 输出错误时，
/// 通过 AsyncLocal 携带当前执行上下文里的遥测服务与命令名，保证「用户看到了错误」与「遥测收到错误」同步发生。
/// </summary>
public static class ChatCommandErrorTelemetry {
    private static readonly AsyncLocal<ScopeState?> s_current = new();

    /// <summary>进入一条命令的错误遥测作用域；释放时恢复上一层状态。</summary>
    public static IDisposable Begin(ITelemetryService? telemetry, string commandName) {
        var previous = s_current.Value;
        s_current.Value = new ScopeState(telemetry, commandName, previous);
        return new Scope(previous);
    }

    /// <summary>记录命令内部已通过 HandleError 呈现给用户的错误。</summary>
    public static void RecordHandled(string operation, Exception exception) {
        var state = s_current.Value;
        if (state is null) {
            return;
        }

        state.Telemetry.RecordError(
            "command",
            exception,
            new Dictionary<string, string> {
                ["command"] = state.CommandName,
                ["phase"] = "handled",
                ["operation"] = operation,
            });
    }

    /// <summary>记录命令内部直接输出给用户的错误文本（参数错误/未找到等）。</summary>
    public static void RecordMessage(string operation, string message) {
        var state = s_current.Value;
        if (state is null || !state.TryMarkReported(message)) {
            return;
        }

        state.Telemetry.RecordError(
            "command",
            message,
            new Dictionary<string, string> {
                ["command"] = state.CommandName,
                ["phase"] = "handled",
                ["operation"] = operation,
            });
    }

    /// <summary>命令通过终端错误色输出时，自动把呈现给用户的错误文本纳入遥测（与显式上报去重）。</summary>
    public static void RecordOutput(string? rawText) {
        var state = s_current.Value;
        if (state is null || string.IsNullOrWhiteSpace(rawText)) {
            return;
        }

        var message = JoinCode.Abstractions.Utils.AnsiStripper.Strip(rawText).Trim();
        if (message.Length == 0) {
            return;
        }

        RecordMessage("output", message);
    }

    private sealed class ScopeState(ITelemetryService? telemetry, string commandName, ScopeState? previous) {
        private readonly HashSet<string> _reportedMessages = new(StringComparer.Ordinal);

        /// <summary>当前作用域的遥测服务（可空）。</summary>
        public ITelemetryService? Telemetry { get; } = telemetry;
        /// <summary>当前执行的命令名。</summary>
        public string CommandName { get; } = commandName;
        /// <summary>上一层作用域，释放时恢复。</summary>
        public ScopeState? Previous { get; } = previous;

        /// <summary>同一作用域内同一错误文本只上报一次。</summary>
        public bool TryMarkReported(string message) {
            var normalized = JoinCode.Abstractions.Utils.AnsiStripper.Strip(message).Trim();
            return normalized.Length > 0 && _reportedMessages.Add(normalized);
        }
    }

    private sealed class Scope(ScopeState? previous) : IDisposable {
        private bool _disposed;

        /// <summary>退出当前错误遥测作用域并恢复上一层状态。</summary>
        public void Dispose() {
            if (_disposed) {
                return;
            }

            _disposed = true;
            s_current.Value = previous;
        }
    }
}