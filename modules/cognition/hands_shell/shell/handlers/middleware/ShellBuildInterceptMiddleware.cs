namespace Tools.Shell;

/// <summary>
/// Shell 编译拦截中间件 — 拦截 dotnet build/test/publish/msbuild 命令
/// 同步等待模式：提交编译后等待结果，30s 超时提示 AI 自行决策
/// 缓存命中直接返回结果，同命令编译中共享结果
/// </summary>
public sealed partial class ShellBuildInterceptMiddleware : ServiceEntity, IShellMiddleware {

    /// <summary>
    /// 构造编译拦截中间件
    /// </summary>
    /// <param name="buildQueueService">构建队列服务</param>
    /// <param name="subAgentContextAccessor">子代理上下文访问器</param>
    /// <param name="clock">时钟服务</param>
    public ShellBuildInterceptMiddleware(IBuildQueueService buildQueueService, ISubAgentContextAccessor subAgentContextAccessor, IClockService clock) {
        _buildQueueService = buildQueueService;
        _subAgentContextAccessor = subAgentContextAccessor;
        _clock = clock;
    }
    private static readonly TimeSpan DefaultTimeout = FeatureFlagCatalog.GetTimeSpan("ShellBuildInterceptMiddleware.DefaultTimeoutMs");

    private readonly IBuildQueueService _buildQueueService;
    private readonly ISubAgentContextAccessor _subAgentContextAccessor;
    private readonly IClockService _clock;

    /// <inheritdoc />

    /// <inheritdoc />
    public async Task InvokeAsync(ShellPipelineContext context, MiddlewareDelegate<ShellPipelineContext> next, CancellationToken ct) {
        // 开关打开时用识别器（拆包装器/分段/变量前缀，DSG059）；关闭时保留首 token 旧判定，保证回滚逐字一致。
        var coreCommand = context.Command;
        var matched = JccFeatureFlags.BuildSingleEntryEnabled
            ? BuildCommandDetector.TryMatch(context.Command, out coreCommand)
            : IsBuildCommand(context.Command);
        if (matched) {
            if (string.IsNullOrWhiteSpace(coreCommand))
                coreCommand = context.Command;

            await HandleBuildAsync(context, coreCommand, ct).ConfigureAwait(false);
            return;
        }

        await next(context, ct).ConfigureAwait(false);
    }

    private async Task HandleBuildAsync(ShellPipelineContext context, string coreCommand, CancellationToken ct) {
        var agentId = _subAgentContextAccessor.Current?.AgentId ?? AgentId.From("main");
        var request = BuildRequest.Parse(coreCommand, context.WorkingDirectory) with { AgentId = agentId };
        var buildId = await _buildQueueService.SubmitAsync(request, ct).ConfigureAwait(false);

        var entry = _buildQueueService.GetBuild(buildId);

        if (entry?.Status is BuildQueueEntryStatus.Completed or BuildQueueEntryStatus.Failed) {
            SetResultFromEntry(context, entry);
            return;
        }

        if (entry?.Status == BuildQueueEntryStatus.Cancelled) {
            SetCancelledResult(context, buildId);
            return;
        }

        try {
            await WaitForBuildAsync(context, buildId, ct).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            throw;
        }
    }

    private void SetCancelledResult(ShellPipelineContext context, BuildId buildId) {
        context.ExecutionResult = new SystemActuatorExecutionResult {
            Stdout = string.Empty,
            Stderr = "Build was cancelled",
            ExitCode = -1,
            Interrupted = true,
        };
        var cancelDiag = BuildCancelledDiagnostic(buildId);
        context.Result = ToolResultBuilder.Error().WithText(cancelDiag.FormattedMessage).WithDiagnostic(cancelDiag)
            .WithEntityMetadata(ShellOutputMiddleware.BuildShellEntityMetadata(context.ExecutionResult))
            .Build();
    }

    private async Task WaitForBuildAsync(ShellPipelineContext context, BuildId buildId, CancellationToken ct) {
        var waitTask = _buildQueueService.WaitAsync(buildId, ct);
        var timeoutTask = Task.Delay(DefaultTimeout, ct);
        var completedTask = await Task.WhenAny(waitTask, timeoutTask).ConfigureAwait(false);

        if (completedTask == waitTask) {
            var result = await waitTask.ConfigureAwait(false);
            SetResultFromBuildResult(context, result);
            return;
        }

        var currentEntry = _buildQueueService.GetBuild(buildId);
        var elapsed = currentEntry?.StartedAt.HasValue == true
            ? (int)(_clock.GetUtcNowOffset() - currentEntry.StartedAt.Value).TotalSeconds
            : 0;
        var statusText = currentEntry?.Status == BuildQueueEntryStatus.Queued ? "queued" : "compiling";

        // 同目标合并后，"再跑一次"不再能等到结果（会复用同一 buildId），提示必须改成看队列/看输出。
        var text = JccFeatureFlags.BuildSingleEntryEnabled
            ? currentEntry?.StartedAt.HasValue == true
                ? $"Build {buildId} is {statusText} ({elapsed}s elapsed). 同一目标再提交会复用这个 build_id；看进度 build_queue_status，看输出 build_output build_id=\"{buildId}\"，放弃 build_cancel。"
                : $"Build {buildId} is {statusText}. 同一目标再提交会复用这个 build_id；看进度 build_queue_status，看输出 build_output build_id=\"{buildId}\"，放弃 build_cancel。"
            : $"Build {buildId} is {statusText} ({elapsed}s elapsed). Run the same build command again to wait for the result, or cancel it.";

        context.Result = ToolResultBuilder.Success().WithText(text).Build();
    }

    private static void SetResultFromEntry(ShellPipelineContext context, BuildQueueEntry entry) {
        var r = entry.Result ?? throw new InvalidOperationException("Build queue entry has no result.");
        SetResultFromBuildResult(context, r);
    }

    private static void SetResultFromBuildResult(ShellPipelineContext context, BuildQueueResult r) {
        var fullOutput = r.ExitCode == 0 ? r.Output : $"{r.ErrorOutput}\n{r.Output}";
        var displayOutput = TruncateOutput(fullOutput, r.BuildId);

        context.ExecutionResult = new SystemActuatorExecutionResult {
            Stdout = r.Output,
            Stderr = r.ErrorOutput,
            ExitCode = r.ExitCode,
            ExecutionTime = r.BuildDuration,
        };
        var metadata = ShellOutputMiddleware.BuildShellEntityMetadata(context.ExecutionResult);
        context.Result = r.ExitCode == 0
            ? ToolResultBuilder.Success().WithText(displayOutput).WithEntityMetadata(metadata).Build()
            : ToolResultBuilder.Error().WithText(displayOutput).WithDiagnostic(BuildFailedDiagnostic(r.BuildId, r.ExitCode)).WithEntityMetadata(metadata).Build();
    }

    internal static ToolDiagnostic BuildCancelledDiagnostic(BuildId buildId) =>
        ToolDiagnostic.Create(
            reason: "构建已取消",
            formattedMessage: "Build was cancelled",
            details: [new DiagnosticDetail("build_id", buildId.Value)]);

    internal static ToolDiagnostic BuildFailedDiagnostic(BuildId buildId, int exitCode) =>
        ToolDiagnostic.Create(
            reason: "构建失败",
            formattedMessage: $"Build {buildId} failed with exit code {exitCode}",
            details:
            [
                new DiagnosticDetail("build_id", buildId.Value),
                new DiagnosticDetail("exit_code", exitCode.ToString())
            ],
            suggestions: ["检查编译输出中的错误信息", $"使用 {SystemToolNameEnumConstants.BuildOutput} 工具查看完整编译日志"]);

    private static readonly int MaxTailLines = FeatureFlagCatalog.GetInt("ShellBuildInterceptMiddleware.MaxTailLines"); // yaml默认 15

    /// <summary>
    /// 截断编译输出 — 超过 MaxTailLines 行只返回尾部，附带行数提示
    /// </summary>
    internal static string TruncateOutput(string output, BuildId buildId) {
        if (string.IsNullOrEmpty(output)) return output;

        var lines = output.Split('\n');
        if (lines.Length <= MaxTailLines) return output;

        var tail = lines[^MaxTailLines..];
        var totalLines = lines.Length;
        var startLine = totalLines - MaxTailLines + 1;

        var sb = new StringBuilder();
        sb.AppendLine($"[Output truncated: {totalLines} lines total, showing last {MaxTailLines} lines (L{startLine}-L{totalLines})]");
        sb.AppendLine($"[Use {SystemToolNameEnumConstants.BuildOutput} build_id=\"{buildId}\" start_line=1 end_line={MaxTailLines} to read from the beginning]");
        sb.Append(string.Join('\n', tail));
        return sb.ToString();
    }

    /// <summary>
    /// 检测命令是否为 dotnet 编译类命令
    /// </summary>
    internal static bool IsBuildCommand(string command) {
        if (string.IsNullOrWhiteSpace(command)) return false;

        var trimmed = command.TrimStart();

        if (trimmed.StartsWith('"')) {
            var closingQuote = trimmed.IndexOf('"', 1);
            if (closingQuote < 0) return false;
            var firstToken = trimmed[1..closingQuote];
            var afterQuote = trimmed[(closingQuote + 1)..].TrimStart();
            if (string.IsNullOrEmpty(afterQuote)) return false;
            var secondSpace = afterQuote.IndexOf(' ');
            var subCommand = secondSpace >= 0 ? afterQuote[..secondSpace] : afterQuote;
            return IsDotnetBuildSubCommand(firstToken, subCommand);
        }

        var firstSpace = trimmed.IndexOf(' ');
        if (firstSpace < 0) return false;

        var firstToken2 = trimmed[..firstSpace];
        var remaining = trimmed[(firstSpace + 1)..].TrimStart();
        var secondSpace2 = remaining.IndexOf(' ');
        var subCommand2 = secondSpace2 >= 0 ? remaining[..secondSpace2] : remaining;

        return IsDotnetBuildSubCommand(firstToken2, subCommand2);
    }

    private static bool IsDotnetBuildSubCommand(string executablePath, string subCommand) {
        var executableName = Path.GetFileNameWithoutExtension(executablePath);
        if (!executableName.Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            return false;

        return subCommand switch {
            "build" => true,
            "test" => true,
            "publish" => true,
            "msbuild" => true,
            _ => false
        };
    }
}