namespace JoinCode.Entry;

internal sealed partial class NonInteractiveExecuteStep : ServiceEntity, IMiddleware<StartupContext> {

    /// <summary>执行非交互模式用户输入处理中间件 — 将提示词送入会话处理并捕获超时/取消/通用异常，正常完成后传递给下一个中间件</summary>
    /// <param name="context">启动上下文，包含会话、配置与输出契约</param>
    /// <param name="next">下一个中间件委托</param>
    /// <param name="ct">取消令牌</param>
    public async Task InvokeAsync(StartupContext context, MiddlewareDelegate<StartupContext> next, CancellationToken ct) {
        Diag.WriteLine("[STEP] ExecuteStep start");
        var session = context.Session;
        if (session is null) {
            Diag.WriteLine("[STEP] ExecuteStep ERROR: context.Session is null!");
            context.ExitCode = (int)ExitCode.GeneralError;
            return;
        }
        Diag.WriteLine($"[STEP] ExecuteStep session={session.GetType().Name}");
        try {
            Diag.WriteLine("[STEP] ExecuteStep calling ProcessUserInputAsync...");
            var prompt = context.NonInteractivePrompt;
            var p = context.Config.Provider;
            var isCommandInput = JoinCode.ChatCommands.SlashCommandInput.IsCommandInput(prompt ?? string.Empty);
            if (!isCommandInput) WriteStartupBanner(context, p);
            if (string.IsNullOrEmpty(prompt)) {
                Diag.WriteLine("[STEP] ExecuteStep ERROR: NonInteractivePrompt is null/empty!");
                context.ExitCode = (int)ExitCode.GeneralError;
                return;
            }
            if (CliGuardConfig.MaxPromptLength != CliGuardConfig.Unset && prompt.Length > CliGuardConfig.MaxPromptLength) {
                WritePromptTooLong(prompt.Length);
                context.ExitCode = (int)ExitCode.GeneralError;
                return;
            }
            if (context.Options.DryRun) {
                Diag.WriteLine("[STEP] ExecuteStep dry-run mode, skipping LLM call");
                using (Cli.TerminalHelper.SetColor(ConsoleColor.Yellow)) {
                    Cli.TerminalHelper.WriteLine($"[试跑模式] 将发送提示词到 {p.Vendor}/{p.ModelId}:");
                    Cli.TerminalHelper.WriteLine($"  \"{prompt}\"");
                }
                context.ExitCode = 0;
                await next(context, ct).ConfigureAwait(false);
                return;
            }
            await RunSessionAsync(context, session, prompt, isCommandInput, ct).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            Diag.WriteLine("[STEP] ExecuteStep cancelled");
            context.ExitCode = (int)ExitCode.Interrupted;
            return;
        } catch (TimeoutException ex) {
            HandleTimeoutException(context, ex);
            return;
        } catch (Exception ex) {
            await HandleGeneralExceptionAsync(context, ex).ConfigureAwait(false);
            return;
        }
        Diag.WriteLine("[STEP] ExecuteStep done, calling next");
        if (!JoinCode.ChatCommands.SlashCommandInput.IsCommandInput(context.NonInteractivePrompt ?? string.Empty)) Diag.WriteNotice("[EXIT]");
        await next(context, ct).ConfigureAwait(false);
    }

    private static void WriteStartupBanner(StartupContext context, ProviderConfig p) {
        Diag.WriteNotice("[AI助手] 开始处理");
        using var color = Cli.TerminalHelper.SetColor(ConsoleColor.DarkGray);
        var modelDisplay = string.IsNullOrEmpty(p.ModelId) ? "未设置" : p.ModelId;
        Cli.TerminalHelper.WriteLine($"供应商: {p.Vendor} | 模型: {modelDisplay} | 流式: 是" +
            (context.Config.CurrentProfile is not null ? $" | 预设: {context.Config.CurrentProfile}" : ""));
        if (string.Equals(p.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase)) {
            Cli.TerminalHelper.WriteLine("  凭据与端点由本机 Hub 管理（客户端不可见；不可用时以 Hub 错误提示为准）");
            WriteIgnoredProviderFlags(context.Options);
        } else {
            Cli.TerminalHelper.WriteLine($"  端点: {p.Endpoint ?? "(默认)"} | API Key: {(string.IsNullOrEmpty(p.ApiKey) ? "未配置" : "已配置（未验证）")}");
        }
        if (string.IsNullOrEmpty(p.ModelId)) {
            var isHubMode = string.Equals(p.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase);
            using var warning = Cli.TerminalHelper.SetColor(ConsoleColor.Yellow);
            Cli.TerminalHelper.WriteLine(isHubMode
                ? "  提示: 尚未选定模型 — 运行 /doctor 查看 Hub 与凭据状态（凭据被上游拒绝时以它给出的下一步为准）"
                : "  提示: 尚未选择模型 — 先运行 /login <供应商> 配置凭据，拉取模型后自动选择");
        }
    }

    private static void WritePromptTooLong(int length) {
        Diag.WriteLine($"[STEP] ExecuteStep ERROR: prompt too long ({length} > {CliGuardConfig.MaxPromptLength})");
        using (Cli.TerminalHelper.SetColor(ConsoleColor.Red)) {
            Cli.TerminalHelper.WriteLine($"错误: 提示词过长 ({length} 字符)，上限 {CliGuardConfig.MaxPromptLength} 字符。请缩短输入或通过文件传入。");
        }
    }

    private static async Task RunSessionAsync(StartupContext context, CliSession session, string prompt, bool isCommandInput, CancellationToken ct) {
        var typedSession = session;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try {
            await typedSession.ProcessUserInputAsync(prompt, ct).ConfigureAwait(false);
        } finally {
            context.QueryId = typedSession.LastQueryId;
        }
        sw.Stop();
        context.ElapsedMs = sw.ElapsedMilliseconds;
        context.NumTurns = typedSession.TotalTurns;
        context.TotalCostUsd = typedSession.LastCostUsd;
        context.ApiDurationMs = typedSession.LastApiDurationMs;
        context.StopReason = typedSession.LastStopReason;
        context.StructuredOutput = typedSession.LastStructuredOutput;
        if (typedSession.PermissionDenials is { } denials) context.PermissionDenials.AddRange(denials);
        context.Usage = typedSession.LastUsage is { } usage
            ? new Cli.Output.SdkUsage {
                InputTokens = usage.PromptTokens,
                OutputTokens = usage.CompletionTokens,
                CacheCreationInputTokens = usage.CacheCreationInputTokens,
                CacheReadInputTokens = usage.CacheReadInputTokens,
            }
            : null;
        await Console.Out.FlushAsync().ConfigureAwait(false);
        context.FullResponse = typedSession.LastResponse;
        if (!isCommandInput) Diag.WriteNotice("[AI对话结束]");
        Diag.WriteLine("[STEP] ExecuteStep ProcessUserInputAsync returned, stdout flushed");
    }

    private static void HandleTimeoutException(StartupContext context, TimeoutException ex) {
        Diag.WriteLine($"[STEP] ExecuteStep timeout: {ex.Message}");
        var message = ChatCommandBase.FormatUserError(ex);
        context.StructuredError = new Cli.Output.CliStructuredError("LLM_TIMEOUT", message, null, true);
        if (context.OutputContract is null) Cli.TerminalHelper.WriteLine($"错误: 请求超时 — {message}");
        context.ExitCode = (int)ExitCode.LlmCallTimeout;
    }

    private static async Task HandleGeneralExceptionAsync(StartupContext context, Exception ex) {
        Diag.WriteLine($"[STEP] ExecuteStep exception: {ex.GetType().Name}: {ex.Message}");
        var message = ChatCommandBase.FormatUserError(ex);
        var errorLog = await WriteErrorLogAsync(ex).ConfigureAwait(false);
        var retryable = ex is JoinCode.Abstractions.Exceptions.ApiException apiEx && apiEx.IsRetryable;
        var (exitCode, errorCode) = ClassifyException(ex);
        context.StructuredError = new Cli.Output.CliStructuredError(errorCode, message, $"详细日志: {Cli.Output.XdgPathResolver.ShortenPath(errorLog)}", retryable);
        if (context.OutputContract is null) {
            Cli.TerminalHelper.WriteLine($"错误: {message}");
            if (retryable) Cli.TerminalHelper.WriteLine("  此错误通常可重试，请稍后重试。");
            if (NeedsGenericChecklist(message)) Cli.TerminalHelper.WriteLine("  请检查：1. API Key 配置  2. 网络连接  3. API 服务状态（也可运行 /doctor 看完整诊断）");
            Cli.TerminalHelper.WriteLine($"  详细日志: {Cli.Output.XdgPathResolver.ShortenPath(errorLog)}");
        }
        context.ExitCode = (int)exitCode;
    }

    /// <summary>
    /// 写入错误日志到 ~/.jcc/runtime/jcc_error.log（ADR 0055）
    /// </summary>
    private static async Task<string> WriteErrorLogAsync(Exception ex, ILogger? logger = null) {
        var errorLog = Cli.Output.XdgPathResolver.GetErrorLogPath();
        var errorContent = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}";
        try {
            await SafeFileIO.WriteAllText(errorLog, errorContent).ConfigureAwait(false);
        } catch (Exception logEx) {
            logger?.LogWarning(logEx, "写入错误日志失败");
        }
        return errorLog;
    }

    /// <summary>
    /// 将异常分类为退出码和错误代码 — 区分 LLM 调用失败、配置错误、工具执行失败和通用错误。
    /// <para>vv099 修复：外层异常未匹配时递归检查 InnerException 链 — HttpRequestException 被包为
    /// InvalidOperationException 后外层 Message 可能不含 IsLlmError 关键词，需递归发现内层类型。</para>
    /// </summary>
    internal static (ExitCode exitCode, string errorCode) ClassifyException(Exception ex) {
        var primary = ClassifyCore(ex);
        if (primary is not (ExitCode.GeneralError, "RUNTIME_ERROR")) return primary;

        var current = ex.InnerException;
        while (current is not null) {
            var inner = ClassifyCore(current);
            if (inner is not (ExitCode.GeneralError, "RUNTIME_ERROR")) return inner;
            current = current.InnerException;
        }

        return primary;
    }

    private static (ExitCode exitCode, string errorCode) ClassifyCore(Exception ex) => ex switch {
        JoinCode.Abstractions.Exceptions.ApiException => (ExitCode.LlmCallFailed, "LLM_CALL_FAILED"),
        System.Net.Http.HttpRequestException => (ExitCode.LlmCallFailed, "LLM_HTTP_ERROR"),
        JoinCode.Abstractions.Exceptions.ConfigurationException => (ExitCode.ConfigurationError, "CONFIG_ERROR"),
        JoinCode.Abstractions.Exceptions.CodeExecutionException => (ExitCode.ToolExecutionFailed, "TOOL_EXECUTION_FAILED"),
        System.NotSupportedException when ex.Message.Contains("scheme", StringComparison.OrdinalIgnoreCase) => (ExitCode.ConfigurationError, "CONFIG_ERROR"),
        System.InvalidOperationException when ex.Message.Contains("scheme", StringComparison.OrdinalIgnoreCase) => (ExitCode.ConfigurationError, "CONFIG_ERROR"),
        System.InvalidOperationException when IsLlmError(ex.Message) => (ExitCode.LlmCallFailed, "LLM_CALL_FAILED"),
        _ => (ExitCode.GeneralError, "RUNTIME_ERROR")
    };

    /// <summary>
    /// Hub 模式下把被忽略的 --vendor / -m 说出来 — ADR 0155 规定模型与供应商由 Hub 下发，
    /// 静默丢弃用户显式传的参数会让后续报错无从解释（真机：-m gpt-4o 仍显示「模型: 未设置」）。
    /// </summary>
    /// <param name="options">命令行选项。</param>
    private static void WriteIgnoredProviderFlags(CommandLineOptions options) {
        if (DescribeIgnoredProviderFlags(options) is not { } note) return;

        using (Cli.TerminalHelper.SetColor(ConsoleColor.Yellow)) {
            Cli.TerminalHelper.WriteLine($"  {note}");
        }
    }

    /// <summary>
    /// 生成「被忽略的参数」提示文本 — 拆成纯函数便于单测，输出层只负责着色打印。
    /// </summary>
    /// <param name="options">命令行选项。</param>
    /// <returns>无需提示时为 null。</returns>
    internal static string? DescribeIgnoredProviderFlags(CommandLineOptions options) {
        var ignored = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(options.Vendor)) ignored.Add($"--vendor {options.Vendor}");
        if (!string.IsNullOrWhiteSpace(options.Model)) ignored.Add($"-m {options.Model}");
        if (ignored.Count == 0) return null;

        return $"注意: Hub 模式下供应商与模型由 Hub 下发，本次忽略 {string.Join(" / ", ignored)}（会话内用 /model 切换）";
    }

    /// <summary>
    /// 是否需要在错误消息后补通用排查清单 — 消息里已经带「请…」这类明确下一步（例如
    /// 「请更新对应环境变量后重启 jcchub」）时不再补，否则两套建议互相稀释，用户不知道该听哪句。
    /// </summary>
    /// <param name="message">异常消息。</param>
    /// <returns>需要补清单时为 true。</returns>
    internal static bool NeedsGenericChecklist(string? message) {
        if (string.IsNullOrWhiteSpace(message)) return true;

        // 只认真正的祈使句（「请更新」「请运行」），不能按单个「请」匹配 —— 「请求失败」里的「请」不是建议
        string[] actionableMarkers = ["请更新", "请检查", "请运行", "请先", "请执行", "请配置", "请重启", "运行 /", "执行 /", "查看 /", "/doctor", "/login"];
        return !actionableMarkers.Any(marker => message.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 判断异常消息是否表示 LLM 调用失败 — CliSession.StreamResponseAsync 把 LLM 错误包装成 InvalidOperationException。
    /// 覆盖：LLM 标识、HTTP 状态码、连接拒绝/网络错误（中英文）。
    /// </summary>
    internal static bool IsLlmError(string message) =>
        message.Contains("LLM", StringComparison.Ordinal) ||
        message.Contains("HTTP", StringComparison.Ordinal) ||
        message.Contains("连接", StringComparison.Ordinal) ||
        message.Contains("refused", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("unreachable", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("网络", StringComparison.Ordinal) ||
        message.Contains("network", StringComparison.OrdinalIgnoreCase);
}
