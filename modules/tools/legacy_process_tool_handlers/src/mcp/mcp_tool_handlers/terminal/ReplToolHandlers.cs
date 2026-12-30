

namespace McpToolDispatch;

/// <summary>
/// REPL 工具处理器 — 提供 REPL 交互式代码执行功能（支持 csharp/powershell/python）
/// </summary>
[McpToolDispatch(ToolCategory.Repl, Optional = true)]
public partial class ReplToolHandlers : LongRunningGroup {
    private readonly ILogger<ReplToolHandlers>? _logger;
    private readonly IReplService? _replService;

    /// <summary>
    /// 初始化 REPL 工具处理器
    /// </summary>
    /// <param name="logger">日志记录器（可选）</param>
    /// <param name="replService">REPL 服务（可选）</param>
    public ReplToolHandlers(ILogger<ReplToolHandlers>? logger = null, IReplService? replService = null) {
        _logger = logger;
        _replService = replService;
    }

    /// <summary>
    /// 在 REPL 交互式模式下执行代码 — 支持 execute/enable/disable/status 四种操作
    /// </summary>
    /// <param name="language">REPL 语言：csharp/powershell/python（默认 csharp）</param>
    /// <param name="code">要执行的代码（可选，不提供则显示 REPL 状态）</param>
    /// <param name="timeout_seconds">超时秒数（可选，默认 30）</param>
    /// <param name="action">操作：execute/enable/disable/status（默认 execute）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含执行结果的工具执行结果</returns>
    [McpTool(SystemToolNameEnumConstants.Repl, "Execute code in REPL interactive mode", "execution")]
    public async Task<ToolResult> ReplAsync(
        [McpToolParameter("REPL language: csharp/powershell/python (default: csharp)", Required = false)] string language = "csharp",
        [McpToolParameter("Code to execute (optional, shows REPL status if not provided)", Required = false)] string? code = null,
        [McpToolParameter("Timeout in seconds (optional, default: 30)", Required = false)] int? timeout_seconds = 30,
        [McpToolParameter("Action: execute/enable/disable/status (default: execute)", Required = false)] string action = "execute",
        CancellationToken cancellationToken = default) {
        try {
            if (_replService == null) {
                return ToolResultBuilder.Error()
                    .WithText(L.T(StringKey.ReplServiceNotEnabled))
                    .Build();
            }

            var replAction = ReplActionExtensions.FromValue(action);
            if (replAction == null)
                return ToolResultBuilder.Error().WithText($"Unknown REPL action: {action}").Build();

            var replLanguage = ReplLanguageExtensions.FromValue(language) ?? ReplLanguage.CSharp;

            switch (replAction.Value) {
                case ReplAction.Enable:
                _replService.EnableReplMode();
                return ToolResultBuilder.Success()
                    .WithText(L.T(StringKey.ReplModeEnabled))
                    .Build();

                case ReplAction.Disable:
                _replService.DisableReplMode();
                return ToolResultBuilder.Success()
                    .WithText(L.T(StringKey.ReplModeDisabled))
                    .Build();

                case ReplAction.Status:
                return BuildReplStatusResult();
            }

            if (string.IsNullOrEmpty(code)) {
                return BuildReplInfoResult(replLanguage);
            }

            var result = await _replService.ExecuteAsync(code, replLanguage.ToValue(), timeout_seconds ?? 30, cancellationToken).ConfigureAwait(false);
            return BuildReplExecutionResult(result);
        } catch (OperationCanceledException) { throw; } catch (Exception ex) {
            _logger?.LogError(ex, L.T(StringKey.ReplExecutionFailedLog));
            return ToolExceptionDiagnosticHelper.BuildErrorResult("repl", ex, _logger);
        }
    }

    private ToolResult BuildReplStatusResult() {
        var statusResponse = new System.Text.StringBuilder();
        statusResponse.AppendLine(L.T(StringKey.ReplLabelMode, _replService is not null && _replService.IsReplModeEnabled ? L.T(StringKey.ReplEnabled) : L.T(StringKey.ReplDisabled)));
        if (_replService is not null && _replService.IsReplModeEnabled) {
            statusResponse.AppendLine(L.T(StringKey.ReplLabelHiddenTools));
            foreach (var tool in _replService.GetHiddenTools()) {
                statusResponse.AppendLine($"  - {tool}");
            }
        }
        return ToolResultBuilder.Success().WithText(statusResponse.ToString()).Build();
    }

    private ToolResult BuildReplInfoResult(ReplLanguage replLanguage) {
        var infoResponse = new System.Text.StringBuilder();
        infoResponse.AppendLine(L.T(StringKey.ReplLabelLanguage, replLanguage.ToValue()));
        infoResponse.AppendLine(L.T(StringKey.ReplLabelMode, _replService is not null && _replService.IsReplModeEnabled ? L.T(StringKey.ReplEnabled) : L.T(StringKey.ReplDisabled)));
        infoResponse.AppendLine();
        infoResponse.AppendLine(L.T(StringKey.ProvideCodeOrManageMode));
        return ToolResultBuilder.Success().WithText(infoResponse.ToString()).Build();
    }

    private static ToolResult BuildReplExecutionResult(ReplResult result) {
        var response = new System.Text.StringBuilder();
        response.AppendLine(L.T(StringKey.ReplResultLabel, result.Language, result.Success ? L.T(StringKey.ReplSuccess) : L.T(StringKey.ReplFailed)));
        response.AppendLine(L.T(StringKey.TerminalLabelExecutionTime, result.ExecutionTime.TotalMilliseconds.ToString("F0")));
        response.AppendLine();

        if (!string.IsNullOrEmpty(result.Output)) {
            response.AppendLine(L.T(StringKey.TerminalLabelOutput));
            response.AppendLine(result.Output);
        }

        if (!string.IsNullOrEmpty(result.Error)) {
            response.AppendLine(L.T(StringKey.TerminalLabelError));
            response.AppendLine(result.Error);
        }

        return result.Success
            ? ToolResultBuilder.Success().WithText(response.ToString()).Build()
            : ToolResultBuilder.Error().WithText(response.ToString()).Build();
    }
}