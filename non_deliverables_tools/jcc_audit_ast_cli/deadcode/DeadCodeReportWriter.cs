namespace JccAuditCli;

/// <summary>
/// deadcode 报告写出与退出码计算。
/// </summary>
internal static class DeadCodeReportWriter {
    /// <summary>
    /// 写出报告并返回退出码。
    /// </summary>
    /// <param name="report">报告。</param>
    /// <param name="options">选项。</param>
    /// <returns>进程退出码。</returns>
    public static async Task<int> WriteAsync(DeadCodeReport report, DeadCodeOptions options) {
        var exitCode = ComputeExitCode(report, options);
        if (exitCode == DeadCodeExitCodes.UsageError) return exitCode;
        var json = JsonSerializer.Serialize(report, DeadCodeJsonContext.Default.DeadCodeReport);
        var hasOutput = !string.IsNullOrWhiteSpace(options.Output);
        if (hasOutput) {
            await WriteToFileAsync(json, options).ConfigureAwait(false);
            Console.WriteLine(BuildSummaryLine(report));
            if (options.Format == "text") PrintTextReport(report);
        } else if (options.Format == "json") {
            Console.WriteLine(json);
        } else {
            PrintTextReport(report);
        }
        return exitCode;
    }

    private static async Task WriteToFileAsync(string json, DeadCodeOptions options) {
        var fullOutput = Path.GetFullPath(options.Output ?? string.Empty);
        var directory = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        await SafeFileIO.WriteAllTextAsync(fullOutput, json).ConfigureAwait(false);
        Console.WriteLine($"[deadcode] 报告已写入: {fullOutput}");
    }

    /// <summary>
    /// 生成单行摘要。
    /// </summary>
    /// <param name="report">报告。</param>
    /// <returns>摘要行。</returns>
    internal static string BuildSummaryLine(DeadCodeReport report) =>
        $"[deadcode] mode={report.Mode} projects={report.TotalProjects} total={report.Summary.Total} dead={report.Summary.Dead} test-only={report.Summary.TestOnly} uncertain={report.Summary.Uncertain} protected={report.Summary.Protected} elapsed={report.TimingsMs.TotalMs:F1}ms";

    private static void PrintTextReport(DeadCodeReport report) {
        Console.WriteLine("=== deadcode 报告 ===");
        Console.WriteLine($"模式: {report.Mode}");
        Console.WriteLine($"目标: {report.TargetPath}");
        Console.WriteLine($"项目数: {report.TotalProjects}");
        Console.WriteLine(BuildSummaryLine(report));
        Console.WriteLine($"耗时(ms): load={report.TimingsMs.LoadMs:F1} parse={report.TimingsMs.ParseMs:F1} graph={report.TimingsMs.GraphMs:F1} reach={report.TimingsMs.ReachabilityMs:F1} report={report.TimingsMs.ReportMs:F1}");
        foreach (var f in report.Findings) {
            Console.WriteLine($"  [{f.Verdict}] {f.DisplayName}  {f.FilePath}:{f.Line}  ({f.Reason})");
        }
    }

    private static int ComputeExitCode(DeadCodeReport report, DeadCodeOptions options) {
        if (options.FailOn == "none") return DeadCodeExitCodes.Ok;
        if (options.FailOn == "dead") return report.Summary.Dead > 0 ? DeadCodeExitCodes.Findings : DeadCodeExitCodes.Ok;
        return ComputeNewExitCode(report, options);
    }

    private static int ComputeNewExitCode(DeadCodeReport report, DeadCodeOptions options) {
        if (string.IsNullOrWhiteSpace(options.Baseline)) {
            Console.Error.WriteLine("deadcode: --fail-on new 需要 --baseline <file>");
            return DeadCodeExitCodes.UsageError;
        }
        if (!DeadCodeBaseline.TryLoad(options.Baseline, out var baseline, out var error)) {
            Console.Error.WriteLine($"deadcode: {error}");
            return DeadCodeExitCodes.UsageError;
        }
        var evaluation = DeadCodeBaseline.Evaluate(report, baseline);
        Console.Error.WriteLine(
            $"[deadcode] baseline={evaluation.BaselineCount} new={evaluation.NewDead.Count} resolved={evaluation.Resolved.Count}");
        foreach (var symbol in evaluation.NewDead) Console.Error.WriteLine($"  [new-dead] {symbol}");
        return evaluation.NewDead.Count > 0 ? DeadCodeExitCodes.Findings : DeadCodeExitCodes.Ok;
    }
}