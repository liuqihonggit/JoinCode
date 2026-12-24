namespace Tools.Shell;

/// <summary>
/// Shell 输出格式化中间件 — 处理执行结果的输出格式化
/// 包括中断检测、图片输出检测、输出构建、命令语义解释
/// </summary>
public sealed partial class ShellOutputMiddleware : ServiceEntity, IShellMiddleware {

    /// <summary>
    /// 构造输出格式化中间件
    /// </summary>
    /// <param name="telemetryService">遥测服务（可选）</param>
    public ShellOutputMiddleware(ITelemetryService? telemetryService = null) {
        _telemetryService = telemetryService;
    }
    private readonly ITelemetryService? _telemetryService;

    /// <inheritdoc />

    /// <inheritdoc />
    public ErrorBehavior OnError => ErrorBehavior.Continue;

    /// <inheritdoc />
    public async Task InvokeAsync(ShellPipelineContext context, MiddlewareDelegate<ShellPipelineContext> next, CancellationToken ct) {
        var result = context.ExecutionResult;
        if (result is null) {
            var diag = BuildNoExecutionResultDiagnostic();
            context.Result = ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            return;
        }

        var shellType = context.Provider.Kind.Id;

        if (result.Interrupted) {
            RecordExecutionCount(shellType, "interrupted");
            var interruptDiag = BuildInterruptedDiagnostic(context.Command, result.ExitCode ?? -1);
            context.Result = ToolResultBuilder.Error()
                .WithText(BuildOutputResponse(result, context.Command))
                .WithDiagnostic(interruptDiag)
                .WithEntityMetadata(EntityMetadataEntry.Int("exit_code", result.ExitCode ?? -1))
                .WithEntityMetadata(EntityMetadataEntry.Bool("interrupted", true))
                .WithEntityMetadata(EntityMetadataEntry.Long("execution_time_ms", (long)result.ExecutionTime.TotalMilliseconds))
                .Build();
            return;
        }

        if (await TryBuildImageResultAsync(result, shellType).ConfigureAwait(false) is { } imageResult) {
            context.Result = imageResult;
            return;
        }

        var output = ProcessPluginHints(BuildOutputResponse(result, context.Command), context.Command);

        var interpretation = InterpretCommandResult(context.Command, result.ExitCode ?? 0, result.Stdout ?? string.Empty, result.Stderr ?? string.Empty);
        if (interpretation.IsError) {
            RecordExecutionCount(shellType, "failed");
            var failedDiag = BuildCommandFailedDiagnostic(context.Command, result.ExitCode ?? -1);
            context.Result = ToolResultBuilder.Error()
                .WithText(output)
                .WithDiagnostic(failedDiag)
                .WithEntityMetadata(EntityMetadataEntry.Int("exit_code", result.ExitCode ?? -1))
                .WithEntityMetadata(EntityMetadataEntry.Long("execution_time_ms", (long)result.ExecutionTime.TotalMilliseconds))
                .Build();
            return;
        }

        RecordExecutionCount(shellType, "ok");
        context.Result = ToolResultBuilder.Success()
            .WithText(output)
            .WithEntityMetadata(EntityMetadataEntry.Int("exit_code", result.ExitCode ?? 0))
            .WithEntityMetadata(EntityMetadataEntry.Long("execution_time_ms", (long)result.ExecutionTime.TotalMilliseconds))
            .Build();
    }

    private void RecordExecutionCount(string shellType, string resultKind) =>
        ToolTelemetryHelper.RecordToolCount(_telemetryService, "shell.execution.count", new Dictionary<string, string> { ["shell"] = shellType, ["operation"] = "execute", ["result"] = resultKind });

    private async Task<ToolResult?> TryBuildImageResultAsync(SystemActuatorExecutionResult result, string shellType) {
        if (!ShellImageOutputDetector.IsImageOutput(result.Stdout)) return null;

        var parsed = ShellImageOutputDetector.ParseDataUri(result.Stdout);
        if (parsed is not { } img) return null;

        var (resizedMediaType, resizedBase64Data) = (await ShellImageOutputDetector.ResizeIfOversizedAsync(img.MediaType, img.Base64Data).ConfigureAwait(false)) ?? img;
        RecordExecutionCount(shellType, "ok");
        return new ToolResult {
            Content = [new ToolContent { Type = ToolContentType.Image, Data = resizedBase64Data, MimeType = resizedMediaType }],
            IsImage = true,
            EntityMetadata = BuildShellEntityMetadata(result),
        };
    }

    private string ProcessPluginHints(string output, string command) {
        var hintResult = ShellPluginHintExtractor.Extract(output, command);
        if (hintResult.Hints.Count > 0) {
            _telemetryService?.RecordCount("shell.hints.detected", new Dictionary<string, string> { ["type"] = string.Join(",", hintResult.Hints.Select(h => h.Type)) }, description: "Shell plugin hints detected");
        }
        return hintResult.StrippedOutput;
    }

    /// <summary>
    /// 构建 Shell 执行实体元数据 — 用于回填 BashProcessEntity 子类字段
    /// </summary>
    internal static List<EntityMetadataEntry> BuildShellEntityMetadata(SystemActuatorExecutionResult result) {
        var metadata = new List<EntityMetadataEntry>();
        if (result.ExitCode.HasValue)
            metadata.Add(EntityMetadataEntry.Int("exit_code", result.ExitCode.Value));
        if (result.ProcessId.HasValue)
            metadata.Add(EntityMetadataEntry.Int("process_id", result.ProcessId.Value));
        if (result.Interrupted)
            metadata.Add(EntityMetadataEntry.Bool("interrupted", true));
        if (result.BackgroundTaskId is not null)
            metadata.Add(EntityMetadataEntry.String("background_task_id", result.BackgroundTaskId.Value.Value));
        metadata.Add(EntityMetadataEntry.Long("execution_time_ms", (long)result.ExecutionTime.TotalMilliseconds));
        return metadata;
    }

    /// <summary>
    /// 构建输出响应 — 对齐 TS mapToolResultToToolResultBlockParam
    /// 供 PowerShellToolHandlers 等非管道路径复用，避免重复实现输出格式化
    /// </summary>
    internal static string BuildOutputResponse(SystemActuatorExecutionResult result, string? command = null) {
        // 对齐 TS mapToolResultToToolResultBlockParam: stdout 处理
        var processedStdout = result.Stdout ?? string.Empty;
        if (processedStdout.Length > 0) {
            // 去除前导空行 — 对齐 TS stdout.replace(/^(\s*\n)+/, '')
            processedStdout = LeadingBlankLineRegex().Replace(processedStdout, string.Empty);
            processedStdout = processedStdout.TrimEnd();
        }

        // 大输出持久化 — 对齐 TS persistedOutputPath
        if (result.PersistedOutputPath is not null) {
            processedStdout = result.BuildPersistedOutputMessage();
        }

        // stderr 处理 — 对齐 TS errorMessage；中断标记保留独立 <error> 标签
        var stderrText = (result.Stderr ?? string.Empty).Trim();

        // 后台任务信息 — 对齐 TS backgroundInfo
        var backgroundInfo = BuildBackgroundInfo(result);

        // 退出码语义解释 — 对齐 TS returnCodeInterpretation
        var interpretation = InterpretCommandResult(command, result.ExitCode ?? 0, result.Stdout ?? string.Empty, result.Stderr ?? string.Empty);
        var interpretationInfo = interpretation.Message is not null
            ? $"[Exit code: {result.ExitCode} — {interpretation.Message}]"
            : result.ExitCode.HasValue && result.ExitCode.Value != 0
                ? $"[Exit code: {result.ExitCode}]"
                : null;

        // 按边界标签拼接：stdout/stderr 是命令输出数据，元数据页脚单独包裹
        var parts = new List<string>(7);
        if (processedStdout.Length > 0) parts.Add($"<stdout>\n{processedStdout}\n</stdout>");
        if (stderrText.Length > 0) parts.Add($"<stderr>\n{stderrText}\n</stderr>");
        if (result.Interrupted) parts.Add("<error>Command was aborted before completion</error>");
        if (backgroundInfo.Length > 0) parts.Add($"<background_info>{backgroundInfo}</background_info>");
        if (result.ExitCode.HasValue) parts.Add($"<exit_code>{result.ExitCode.Value}</exit_code>");

        var metadataParts = new List<string>(3);
        if (interpretationInfo is not null) metadataParts.Add(interpretationInfo);
        metadataParts.Add(result.ToMarkdownSummary().TrimEnd());
        metadataParts.Add(result.ToJsonBlock());
        parts.Add($"<execution_metadata>\n{string.Join(Environment.NewLine, metadataParts)}\n</execution_metadata>");

        var output = string.Join(Environment.NewLine, parts);
        return string.IsNullOrEmpty(output) ? "(No output)" : output;
    }

    /// <summary>
    /// 构建后台任务信息 — 对齐 TS mapToolResultToToolResultBlockParam backgroundInfo
    /// </summary>
    private static string BuildBackgroundInfo(SystemActuatorExecutionResult result) {
        if (result.BackgroundTaskId is null) return string.Empty;

        // 对齐 TS: 区分 assistantAutoBackgrounded / backgroundedByUser / 默认
        if (result.AssistantAutoBackgrounded) {
            return $"Command exceeded the assistant-mode blocking budget and was moved to the background with ID: {result.BackgroundTaskId}. It is still running — you will be notified when it completes.";
        }

        if (result.BackgroundedByUser) {
            return $"Command was manually backgrounded by user with ID: {result.BackgroundTaskId}.";
        }

        return $"Command running in background with ID: {result.BackgroundTaskId}.";
    }

    /// <summary>
    /// 退出码语义解释 — 对齐 TS commandSemantics.ts interpretCommandResult
    /// 供 PowerShellToolHandlers 等非管道路径复用
    /// </summary>
    internal static (bool IsError, string? Message) InterpretCommandResult(string? command, int exitCode, string stdout, string stderr) {
        if (string.IsNullOrEmpty(command)) return (exitCode != 0, exitCode != 0 ? $"Command failed with exit code {exitCode}" : null);
        var baseCmd = GetBaseCommand(command);
        return baseCmd switch {
            // grep/rg: 0=匹配, 1=无匹配(非错误), 2+=错误 — 对齐 TS COMMAND_SEMANTICS
            "grep" or "rg" or "ack" or "ag" or "findstr" => exitCode switch {
                1 => (false, "No matches found"),
                >= 2 => (true, null),
                _ => (false, null)
            },
            // find: 0=成功, 1=部分成功, 2+=错误
            "find" => exitCode switch {
                1 => (false, "Some directories were inaccessible"),
                >= 2 => (true, null),
                _ => (false, null)
            },
            // diff: 0=无差异, 1=有差异(非错误), 2+=错误
            "diff" => exitCode switch {
                1 => (false, "Files differ"),
                >= 2 => (true, null),
                _ => (false, null)
            },
            // test/[: 0=条件真, 1=条件假(非错误), 2+=错误
            "test" or "[" => exitCode switch {
                1 => (false, "Condition is false"),
                >= 2 => (true, null),
                _ => (false, null)
            },
            // 默认语义 — 对齐 TS DEFAULT_SEMANTIC
            _ => (exitCode != 0, exitCode != 0 ? $"Command failed with exit code {exitCode}" : null)
        };
    }

    /// <summary>
    /// 提取命令的基础命令名（去除路径和参数）
    /// </summary>
    private static string GetBaseCommand(string command) {
        var trimmed = command.TrimStart();
        var spaceIndex = trimmed.IndexOf(' ');
        var firstToken = spaceIndex > 0 ? trimmed[..spaceIndex] : trimmed;
        return Path.GetFileNameWithoutExtension(firstToken).ToLowerInvariant();
    }

    [GeneratedRegex(@"^(\s*\n)+")]
    private static partial Regex LeadingBlankLineRegex();

    internal static ToolDiagnostic BuildNoExecutionResultDiagnostic() =>
        ToolDiagnostic.Create(
            reason: "无执行结果",
            formattedMessage: "No execution result available");

    internal static ToolDiagnostic BuildInterruptedDiagnostic(string? command, int exitCode) =>
        ToolDiagnostic.Create(
            reason: "命令中断",
            formattedMessage: "Command was aborted before completion",
            details:
            [
                new DiagnosticDetail("command", command ?? string.Empty),
                new DiagnosticDetail("exit_code", exitCode.ToString())
            ]);

    internal static ToolDiagnostic BuildCommandFailedDiagnostic(string? command, int exitCode) =>
        ToolDiagnostic.Create(
            reason: "命令执行失败",
            formattedMessage: $"Command failed with exit code {exitCode}",
            details:
            [
                new DiagnosticDetail("command", command ?? string.Empty),
                new DiagnosticDetail("exit_code", exitCode.ToString())
            ],
            suggestions: ["检查命令语法和参数", "查看 stderr 输出获取详细错误信息"]);
}