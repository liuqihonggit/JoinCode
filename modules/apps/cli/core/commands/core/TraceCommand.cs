namespace JoinCode.CliCommands;

/// <summary>
/// trace — 工具执行 trace 的诊断读取入口（DSG071）。
/// <para>默认 JSON；<c>--format text</c> 输出紧凑 XML 摘要/逐条 XML，供外部 AI 快速定位慢工具与错误。</para>
/// </summary>
internal static class TraceCommand {
    private static readonly Lazy<ToolCatalog> s_catalog = new(ToolCatalog.LoadDefault);
    private static readonly FrozenSet<string> TraceOptions = new[] {
        "--limit", "--errors-only",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>执行 jcc trace summary|tail [--limit N] [--errors-only]。</summary>
    public static int ExecuteAsync(string[] args, CancellationToken ct) {
        if (Array.IndexOf(args, "-h") >= 0 || Array.IndexOf(args, "--help") >= 0) {
            PrintUsage();
            return 0;
        }

        var unknownError = FlatSubCommandRouter.DetectUnknownOptions(
            args, CliArgCliOptionConstants.AllOptionNames, TraceOptions);
        if (unknownError is not null)
            return FlatSubCommandRouter.WriteUsageError(args, unknownError);

        var action = FlatSubCommandRouter.GetPositional(args, 0);
        if (string.IsNullOrWhiteSpace(action) || string.Equals(action, "help", StringComparison.OrdinalIgnoreCase)) {
            PrintUsage();
            return string.IsNullOrWhiteSpace(action) ? 1 : 0;
        }
        if (!string.Equals(action, "summary", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(action, "tail", StringComparison.OrdinalIgnoreCase)) {
            return FlatSubCommandRouter.WriteUsageError(args,
                $"error: 未知 trace 动作 '{action}'。\n可选动作: summary | tail\n正确写法: jcc trace summary --limit 50 --format text");
        }

        if (!TryResolveLimit(args, out var limit, out var limitError))
            return FlatSubCommandRouter.WriteUsageError(args, limitError);
        var errorsOnly = FlatSubCommandRouter.HasFlag(args, "--errors-only");

        try {
            var records = ToolTraceStore.Default.ReadRecent(limit);
            if (errorsOnly)
                records = records.Where(static r => !string.Equals(r.Status, "ok", StringComparison.Ordinal)).ToList();
            return WriteOutput(action, records, FlatSubCommandRouter.ShouldOutputJson(args));
        } catch (Exception ex) {
            TerminalHelper.WriteError($"读取 tool trace 失败: {ex.GetType().Name}: {ex.Message}");
            TerminalHelper.WriteError("修复方式: 检查 ~/.jcc/traces 权限；或设置 JCC_TOOL_TRACE=0 关闭后续记录。");
            return 1;
        }
    }

    private static bool TryResolveLimit(string[] args, out int limit, out string error) {
        limit = FeatureFlagCatalog.GetInt("ToolTrace.SummaryLimit");
        error = string.Empty;
        var rawLimit = FlatSubCommandRouter.GetOptionValue(args, "--limit");
        if (rawLimit is not null
            && (!int.TryParse(rawLimit, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit) || limit <= 0)) {
            error = $"error: --limit 需要正整数，收到 '{rawLimit}'。\n正确写法: jcc trace summary --limit 50";
            return false;
        }
        limit = Math.Clamp(limit, 1, 5000);
        return true;
    }

    private static int WriteOutput(string action, IReadOnlyList<ToolTraceRecord> rawRecords, bool json) {
        var records = EnrichMetadata(rawRecords);
        if (string.Equals(action, "tail", StringComparison.OrdinalIgnoreCase)) {
            if (json) {
                Console.Out.WriteLine(RelaxedJsonSerializer.SerializeForCli(records.ToList(), ToolTraceJsonContext.Default));
            } else {
                foreach (var record in records)
                    Console.Out.WriteLine(ToolTraceAnalyzer.RenderRecordXml(record));
            }
            return 0;
        }
        var summary = ToolTraceAnalyzer.Summarize(records);
        if (json)
            Console.Out.WriteLine(RelaxedJsonSerializer.SerializeForCli(summary, ToolTraceJsonContext.Default));
        else
            Console.Out.WriteLine(ToolTraceAnalyzer.RenderSummaryXml(summary));
        return 0;
    }

    private static List<ToolTraceRecord> EnrichMetadata(IReadOnlyList<ToolTraceRecord> records) {
        var catalog = s_catalog.Value;
        var enriched = new List<ToolTraceRecord>(records.Count);
        foreach (var record in records) {
            if (!string.Equals(record.Tier, "unknown", StringComparison.Ordinal)
                && !string.Equals(record.Group, "unknown", StringComparison.Ordinal)) {
                enriched.Add(record);
                continue;
            }
            var entry = catalog.Get(record.Tool);
            enriched.Add(entry is null
                ? record
                : record with {
                    Group = string.Equals(record.Group, "unknown", StringComparison.Ordinal) ? entry.Group : record.Group,
                    Tier = string.Equals(record.Tier, "unknown", StringComparison.Ordinal)
                        ? entry.Tier.ToString().ToLowerInvariant()
                        : record.Tier,
                });
        }
        return enriched;
    }

    private static void PrintUsage() {
        Console.Out.WriteLine("用法: jcc trace summary|tail [--limit N] [--errors-only] [--format text|json]");
        Console.Out.WriteLine("  summary   聚合最近 trace（默认 JSON；--format text 输出紧凑 XML）");
        Console.Out.WriteLine("  tail      最近记录（默认 JSON；--format text 每条一行 XML）");
        Console.Out.WriteLine("  --limit N       读取最近 N 条（默认 ToolTrace.SummaryLimit，上限 5000）");
        Console.Out.WriteLine("  --errors-only   只统计/输出错误与取消");
        Console.Out.WriteLine("示例: jcc trace summary --limit 50 --format text");
    }
}