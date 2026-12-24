namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 系统执行器执行结果
/// </summary>
public sealed record SystemActuatorExecutionResult : ICommandExecutionResult {
    /// <summary>
    /// 内联输出上限（30K）
    /// </summary>
    public static readonly int MaxInlineOutputChars = FeatureFlagCatalog.GetInt("SystemActuatorExecutionResult.MaxInlineOutputChars"); // yaml默认 30_000

    /// <summary>
    /// 持久化输出硬上限（64MB）
    /// </summary>
    public static readonly long MaxPersistedSizeBytes = FeatureFlagCatalog.GetLong("SystemActuatorExecutionResult.MaxPersistedSizeBytes"); // yaml默认 64 * 1024 * 1024

    /// <summary>
    /// 预览大小（2KB）
    /// </summary>
    public const int PreviewSizeBytes = 2048;

    /// <summary>获取标准输出内容。</summary>
    public required string Stdout { get; init; }
    /// <summary>获取标准错误内容。</summary>
    public required string Stderr { get; init; }
    /// <summary>获取进程退出码。</summary>
    public int? ExitCode { get; init; }
    /// <summary>获取进程 ID。</summary>
    public int? ProcessId { get; init; }
    /// <summary>获取是否被中断。</summary>
    public bool Interrupted { get; init; }
    /// <summary>获取命令是否执行成功。</summary>
    public bool Success => ExitCode == 0 && !Interrupted;
    /// <summary>获取错误信息。</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 执行时长 — 从进程启动到退出
    /// </summary>
    public TimeSpan ExecutionTime { get; init; } = TimeSpan.Zero;

    string ICommandExecutionResult.Output => Stdout;
    string ICommandExecutionResult.Error => Stderr;

    /// <summary>
    /// 大输出持久化路径 — 输出超过 MaxInlineOutputChars 时，完整输出保存到磁盘
    /// </summary>
    public string? PersistedOutputPath { get; init; }

    /// <summary>
    /// 持久化输出原始大小（字节）
    /// </summary>
    public long? PersistedOutputSize { get; init; }

    /// <summary>
    /// 是否被用户手动后台化
    /// </summary>
    public bool BackgroundedByUser { get; init; }

    /// <summary>
    /// 是否被 Assistant 模式自动后台化
    /// </summary>
    public bool AssistantAutoBackgrounded { get; init; }

    /// <summary>
    /// 后台任务 ID
    /// </summary>
    public TaskId? BackgroundTaskId { get; init; }

    /// <summary>
    /// CWD 是否被重置
    /// </summary>
    public bool CwdWasReset { get; init; }

    /// <summary>
    /// 简洁单行摘要 — 用于日志/调试,格式: [Shell 状态] ExitCode=x, PID=y, 耗时zms
    /// </summary>
    public override string ToString() {
        var status = Interrupted ? "INT" : Success ? "OK" : "FAIL";
        var pid = ProcessId.HasValue ? $", PID={ProcessId}" : string.Empty;
        var bg = BackgroundTaskId is not null ? $", BG={BackgroundTaskId}" : string.Empty;
        return $"[Shell {status}] ExitCode={ExitCode?.ToString() ?? "null"}{pid}{bg}, {ExecutionTime.TotalMilliseconds:F0}ms";
    }

    /// <summary>
    /// 完整 Markdown 表格 — 包含所有字段(含后台化/持久化/进程等扩展信息),供 AI/用户消费
    /// </summary>
    public string ToMarkdownTable() {
        var builder = new MarkdownTableBuilder()
            .WithTitle("命令执行结果")
            .AddHeader("字段", "值")
            .AddRow("退出码", ExitCode?.ToString() ?? "null")
            .AddRow("成功", Success ? "是" : "否")
            .AddRow("中断", Interrupted ? "是" : "否")
            .AddRow("执行时长", FormatDuration(ExecutionTime))
            .AddRow("进程ID", ProcessId?.ToString() ?? "null")
            .AddRow("输出摘要", Summarize(Stdout))
            .AddRow("错误摘要", Summarize(Stderr));

        if (ErrorMessage is not null)
            builder.AddRow("错误信息", Summarize(ErrorMessage));
        if (BackgroundTaskId is not null)
            builder.AddRow("后台任务ID", BackgroundTaskId.Value.Value);
        if (PersistedOutputPath is not null)
            builder.AddRow("持久化路径", PersistedOutputPath);
        if (PersistedOutputSize.HasValue)
            builder.AddRow("持久化大小", $"{PersistedOutputSize.Value / 1024.0:F1}KB");
        if (BackgroundedByUser)
            builder.AddRow("用户后台化", "是");
        if (AssistantAutoBackgrounded)
            builder.AddRow("自动后台化", "是");
        if (CwdWasReset)
            builder.AddRow("CWD重置", "是");

        return builder.Build();
    }

    private static string FormatDuration(TimeSpan duration) {
        var ms = duration.TotalMilliseconds;
        return ms switch {
            0 => "0ms",
            < 1 => $"{ms:F2}ms",
            < 1000 => $"{ms:F0}ms",
            < 60000 => $"{duration.TotalSeconds:F2}s",
            _ => $"{duration.TotalMinutes:F2}min",
        };
    }

    private static string Summarize(string text) {
        if (string.IsNullOrEmpty(text)) return "(空)";
        var trimmed = text.Trim();
        return trimmed.Length <= 80 ? trimmed : string.Concat(trimmed.AsSpan(0, 77), "...");
    }

    /// <summary>
    /// 生成大输出持久化消息
    /// </summary>
    public string BuildPersistedOutputMessage() {
        if (PersistedOutputPath is null) return Stdout;

        var preview = Stdout.Length > PreviewSizeBytes
            ? Stdout[..PreviewSizeBytes]
            : Stdout;

        var hasMore = Stdout.Length > PreviewSizeBytes;
        var result = new PersistedToolResult {
            Filepath = PersistedOutputPath,
            OriginalSize = (int)(PersistedOutputSize ?? Stdout.Length),
            IsJson = false,
            Preview = preview,
            HasMore = hasMore
        };

        return ContentReplacementConstants.BuildPersistedOutputMessage(result);
    }

    /// <summary>
    /// 创建成功执行结果。
    /// </summary>
    /// <param name="stdout">标准输出内容。</param>
    /// <param name="stderr">标准错误内容。</param>
    /// <param name="exitCode">进程退出码。</param>
    public static SystemActuatorExecutionResult SuccessResult(string stdout, string stderr, int? exitCode = 0)
        => new() {
            Stdout = stdout,
            Stderr = stderr,
            ExitCode = exitCode,
            Interrupted = false
        };

    /// <summary>
    /// 创建失败执行结果。
    /// </summary>
    /// <param name="errorMessage">错误信息。</param>
    /// <param name="stdout">标准输出内容。</param>
    /// <param name="stderr">标准错误内容。</param>
    public static SystemActuatorExecutionResult FailureResult(string errorMessage, string stdout = "", string stderr = "")
        => new() {
            Stdout = stdout,
            Stderr = stderr,
            ExitCode = -1,
            Interrupted = false,
            ErrorMessage = errorMessage
        };

    /// <summary>
    /// 创建超时执行结果。
    /// </summary>
    /// <param name="timeoutMs">超时时间（毫秒）。</param>
    public static SystemActuatorExecutionResult TimeoutResult(int timeoutMs)
        => new() {
            Stdout = string.Empty,
            Stderr = $"Command timed out ({timeoutMs}ms)",
            ExitCode = -1,
            Interrupted = true,
            ErrorMessage = "Timeout",
            ExecutionTime = TimeSpan.FromMilliseconds(timeoutMs)
        };
}
