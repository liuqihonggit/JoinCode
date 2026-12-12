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
            // TASK214：斜杠命令不进 LLM，供应商/模型/凭据横幅只对真实模型回合有意义。
            // 此前 `echo "/help" | jcc` 的 stdout 首两行是「供应商: … | 流式: 是 / 凭据与端点由本机 Hub 管理」，
            // 把命令结果挤出可视区并误导用户以为命令走了模型。
            var isCommandInput = JoinCode.ChatCommands.SlashCommandInput.IsCommandInput(prompt ?? string.Empty);
            if (!isCommandInput) {
                Diag.WriteNotice("[AI助手] 开始处理");
                using (Cli.TerminalHelper.SetColor(ConsoleColor.DarkGray)) {
                    // 流式: LLM 请求流式（jcc 默认用 StreamingFallbackDecorator 先尝试流式，失败降级非流式）
                    Cli.TerminalHelper.WriteLine($"供应商: {p.Vendor} | 模型: {p.ModelId} | 流式: 是" +
                        (context.Config.CurrentProfile is not null ? $" | 预设: {context.Config.CurrentProfile}" : ""));
                    // TASK188 — Hub 模式下本地 ApiKey 恒为空（凭据由 Hub 持有），此前这里写「API Key: 未配置」
                    // 与紧随其后的成功回答自相矛盾（真机验收：聊得通却显示未配置）。
                    if (string.Equals(p.Protocol, ProtocolKind.Hub.ToValue(), StringComparison.OrdinalIgnoreCase)) {
                        // TASK211 — 不点名 auth.yml：Hub 的凭据也可能来自供应商环境变量（真机 auth.yml 全空、只有 DEEPSEEK_API_KEY 有值）。
                        // 不写「/login 即生效」：环境变量优先于登录写入，唯一 Key 被上游拒绝时 /login 并不是有效下一步；
                        // 具体原因由紧随其后的 Hub 错误提示说明。
                        Cli.TerminalHelper.WriteLine("  凭据与端点由本机 Hub 管理（客户端不可见；不可用时以 Hub 错误提示为准）");
                    } else {
                        Cli.TerminalHelper.WriteLine($"  端点: {p.Endpoint ?? "(默认)"} | API Key: {(string.IsNullOrEmpty(p.ApiKey) ? "未配置" : "已配置（未验证）")}");
                    }
                    if (string.IsNullOrEmpty(p.ModelId)) {
                        using (Cli.TerminalHelper.SetColor(ConsoleColor.Yellow))
                            Cli.TerminalHelper.WriteLine("  提示: 尚未选择模型 — 先运行 /login <供应商> 配置凭据，Hub 拉取模型后自动选择");
                    }
                }
            }
            if (string.IsNullOrEmpty(prompt)) {
                Diag.WriteLine("[STEP] ExecuteStep ERROR: NonInteractivePrompt is null/empty!");
                context.ExitCode = (int)ExitCode.GeneralError;
                return;
            }
            if (CliGuardConfig.MaxPromptLength != CliGuardConfig.Unset && prompt.Length > CliGuardConfig.MaxPromptLength) {
                Diag.WriteLine($"[STEP] ExecuteStep ERROR: prompt too long ({prompt.Length} > {CliGuardConfig.MaxPromptLength})");
                using (Cli.TerminalHelper.SetColor(ConsoleColor.Red)) {
                    Cli.TerminalHelper.WriteLine($"错误: 提示词过长 ({prompt.Length} 字符)，上限 {CliGuardConfig.MaxPromptLength} 字符。请缩短输入或通过文件传入。");
                }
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
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try {
                await session.ProcessUserInputAsync(prompt, ct).ConfigureAwait(false);
            } finally {
                // TASK137 — 查询身份在回合开始时就已生成；失败/取消路径同样要能归因（catch 里只补错误分类）
                context.QueryId = session.LastQueryId;
            }
            sw.Stop();
            context.ElapsedMs = sw.ElapsedMilliseconds;
            context.NumTurns = session.TotalTurns;
            context.TotalCostUsd = session.LastCostUsd;
            context.ApiDurationMs = session.LastApiDurationMs;
            context.StopReason = session.LastStopReason;
            context.StructuredOutput = session.LastStructuredOutput;
            if (session.PermissionDenials is { } denials)
                context.PermissionDenials.AddRange(denials);
            context.Usage = session.LastUsage is { } usage
                ? new Cli.Output.SdkUsage {
                    InputTokens = usage.PromptTokens,
                    OutputTokens = usage.CompletionTokens,
                    CacheCreationInputTokens = usage.CacheCreationInputTokens,
                    CacheReadInputTokens = usage.CacheReadInputTokens,
                }
                : null;
            await Console.Out.FlushAsync().ConfigureAwait(false);
            context.FullResponse = session.LastResponse;
            // 斜杠命令不是 AI 回合：不打印「AI 对话结束」生命周期行，命令结果不被尾部噪声包住。
            if (!isCommandInput) {
                Diag.WriteNotice("[AI对话结束]");
            }

            Diag.WriteLine("[STEP] ExecuteStep ProcessUserInputAsync returned, stdout flushed");
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            Diag.WriteLine("[STEP] ExecuteStep cancelled");
            context.ExitCode = (int)ExitCode.Interrupted;
            return;
        } catch (TimeoutException ex) {
            Diag.WriteLine($"[STEP] ExecuteStep timeout: {ex.Message}");
            context.StructuredError = new Cli.Output.CliStructuredError("LLM_TIMEOUT", ex.Message, null, true);
            if (context.OutputContract is null)
                Cli.TerminalHelper.WriteLine($"错误: 请求超时 — {ex.Message}");
            context.ExitCode = (int)ExitCode.LlmCallTimeout;
            return;
        } catch (Exception ex) {
            Diag.WriteLine($"[STEP] ExecuteStep exception: {ex.GetType().Name}: {ex.Message}");
            var errorLog = await WriteErrorLogAsync(ex).ConfigureAwait(false);
            var retryable = ex is JoinCode.Abstractions.Exceptions.ApiException apiEx && apiEx.IsRetryable;
            var (exitCode, errorCode) = ClassifyException(ex);
            context.StructuredError = new Cli.Output.CliStructuredError(errorCode, ex.Message, $"详细日志: {Cli.Output.XdgPathResolver.ShortenPath(errorLog)}", retryable);
            if (context.OutputContract is null) {
                Cli.TerminalHelper.WriteLine($"错误: {ex.Message}");
                if (retryable)
                    Cli.TerminalHelper.WriteLine("  此错误通常可重试，请稍后重试。");
                Cli.TerminalHelper.WriteLine("  请检查：1. API Key 配置  2. 网络连接  3. API 服务状态");
                Cli.TerminalHelper.WriteLine($"  详细日志: {Cli.Output.XdgPathResolver.ShortenPath(errorLog)}");
            }
            context.ExitCode = (int)exitCode;
            return;
        }

        Diag.WriteLine("[STEP] ExecuteStep done, calling next");
        if (!JoinCode.ChatCommands.SlashCommandInput.IsCommandInput(context.NonInteractivePrompt ?? string.Empty)) {
            Diag.WriteNotice("[EXIT]");
        }

        await next(context, ct).ConfigureAwait(false);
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