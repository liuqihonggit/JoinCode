namespace JoinCode.CliCommands;

/// <summary>
/// perception — 感知 A/B 实验报表（DSG077）。
/// <para>从感知台账聚合指定实验的分组/曝光/决策/执行指标，默认 JSON，<c>--format text</c> 输出紧凑文本。</para>
/// </summary>
internal static class PerceptionCommand {
    private static readonly FrozenSet<string> PerceptionOptions = new[] {
        "--experiment", "--ledger-dir",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>执行 jcc perception report --experiment &lt;id&gt; [--format text|json]。</summary>
    public static int ExecuteAsync(string[] args, CancellationToken ct) {
        if (Array.IndexOf(args, "-h") >= 0 || Array.IndexOf(args, "--help") >= 0) {
            PrintUsage();
            return 0;
        }
        var unknownError = FlatSubCommandRouter.DetectUnknownOptions(
            args, CliArgCliOptionConstants.AllOptionNames, PerceptionOptions);
        if (unknownError is not null)
            return FlatSubCommandRouter.WriteUsageError(args, unknownError);

        var action = FlatSubCommandRouter.GetPositional(args, 0);
        if (string.IsNullOrWhiteSpace(action) || string.Equals(action, "help", StringComparison.OrdinalIgnoreCase)) {
            PrintUsage();
            return string.IsNullOrWhiteSpace(action) ? 1 : 0;
        }
        if (!string.Equals(action, "report", StringComparison.OrdinalIgnoreCase))
            return FlatSubCommandRouter.WriteUsageError(args,
                $"error: 未知 perception 动作 '{action}'。\n可选动作: report\n正确写法: jcc perception report --experiment conflict_option_order");

        if (!TryResolveExperiment(args, out var experimentId, out var error))
            return FlatSubCommandRouter.WriteUsageError(args, error);
        var hasLedgerDir = Array.IndexOf(args, "--ledger-dir") >= 0;
        var ledgerDir = FlatSubCommandRouter.GetOptionValue(args, "--ledger-dir");
        if (hasLedgerDir && string.IsNullOrWhiteSpace(ledgerDir))
            return FlatSubCommandRouter.WriteUsageError(args, "error: --ledger-dir 缺少值。\n正确写法: jcc perception report --experiment conflict_option_order --ledger-dir <dir>");
        ledgerDir ??= Path.Combine(AppDataPaths.Default.JccDirectory, "perception", "ledger");

        try {
            var fs = FileSystemFactory.Create();
            Console.Out.WriteLine(FlatSubCommandRouter.ShouldOutputJson(args)
                ? PerceptionExperimentReport.BuildJson(ledgerDir, experimentId, fs)
                : PerceptionExperimentReport.BuildText(ledgerDir, experimentId, fs));
            return 0;
        } catch (Exception ex) {
            TerminalHelper.WriteError($"读取感知实验报表失败: {ex.GetType().Name}: {ex.Message}");
            TerminalHelper.WriteError("修复方式: 检查感知台账目录权限与 --experiment 参数。");
            return 1;
        }
    }

    private static bool TryResolveExperiment(string[] args, out string experimentId, out string error) {
        experimentId = string.Empty;
        error = string.Empty;
        var raw = FlatSubCommandRouter.GetOptionValue(args, "--experiment");
        if (string.IsNullOrWhiteSpace(raw)) {
            error = "error: 缺少 --experiment 参数。\n正确写法: jcc perception report --experiment conflict_option_order";
            return false;
        }
        experimentId = raw.Trim();
        return true;
    }

    private static void PrintUsage() {
        Console.Out.WriteLine("用法: jcc perception report --experiment <id> [--ledger-dir <dir>] [--format text|json]");
        Console.Out.WriteLine("  report             聚合实验台账（assignment/exposure/decision/execution）");
        Console.Out.WriteLine("  --experiment <id>  实验 ID（如 conflict_option_order）");
        Console.Out.WriteLine("  --ledger-dir <dir> 台账根目录（默认 {JccDirectory}/perception/ledger）");
        Console.Out.WriteLine("示例: jcc perception report --experiment conflict_option_order --format text");
    }
}