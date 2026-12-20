namespace JoinCode.CliCommands;

/// <summary>
/// inbox — 环境事件惰性收件箱（DSG071）。
/// <para>先按需观测当前工作目录的 git 分支/HEAD 变化，再读取未读摘要；默认只读，<c>--mark-read</c> 才推进游标。</para>
/// </summary>
internal static class InboxCommand {
    private static readonly FrozenSet<string> InboxOptions = new[] {
        "--limit", "--mark-read", "--kind",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>执行 jcc inbox [--limit N] [--mark-read]。</summary>
    public static int ExecuteAsync(string[] args, CancellationToken ct) {
        if (Array.IndexOf(args, "-h") >= 0 || Array.IndexOf(args, "--help") >= 0) {
            PrintUsage();
            return 0;
        }
        var unknownError = FlatSubCommandRouter.DetectUnknownOptions(
            args, CliArgCliOptionConstants.AllOptionNames, InboxOptions);
        if (unknownError is not null)
            return FlatSubCommandRouter.WriteUsageError(args, unknownError);

        if (!TryResolveLimit(args, out var limit, out var limitError))
            return FlatSubCommandRouter.WriteUsageError(args, limitError);

        try {
            EnvironmentMonitor.Default.Observe();
            var log = EnvironmentEventLog.Default;
            var kind = FlatSubCommandRouter.GetOptionValue(args, "--kind");
            if (Array.IndexOf(args, "--kind") >= 0 && string.IsNullOrWhiteSpace(kind))
                return FlatSubCommandRouter.WriteUsageError(args, "error: --kind 缺少值。\n正确写法: jcc inbox --kind git_worktree_overlap");
            var summary = log.ReadInbox(limit, kind);
            var markRead = FlatSubCommandRouter.HasFlag(args, "--mark-read");
            if (markRead) log.MarkRead(kind);

            if (FlatSubCommandRouter.ShouldOutputJson(args))
                Console.Out.WriteLine(RelaxedJsonSerializer.SerializeForCli(summary, EnvironmentInboxJsonContext.Default));
            else
                Console.Out.WriteLine(EnvironmentInboxFormatter.RenderXml(summary));
            return 0;
        } catch (Exception ex) {
            TerminalHelper.WriteError($"读取环境收件箱失败: {ex.GetType().Name}: {ex.Message}");
            TerminalHelper.WriteError("修复方式: 检查 ~/.jcc/environment 权限；或设置 JCC_ENVIRONMENT_INBOX=0 关闭记录。");
            return 1;
        }
    }

    private static bool TryResolveLimit(string[] args, out int limit, out string error) {
        limit = FeatureFlagCatalog.GetInt("EnvironmentInbox.MaxEvents");
        error = string.Empty;
        var hasLimit = Array.IndexOf(args, "--limit") >= 0;
        var raw = FlatSubCommandRouter.GetOptionValue(args, "--limit");
        if (hasLimit && raw is null) {
            error = "error: --limit 缺少值。\n正确写法: jcc inbox --limit 20";
            return false;
        }
        if (raw is not null
            && (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit) || limit <= 0)) {
            error = $"error: --limit 需要正整数，收到 '{raw}'。\n正确写法: jcc inbox --limit 20";
            return false;
        }
        limit = Math.Clamp(limit, 1, 500);
        return true;
    }

    private static void PrintUsage() {
        Console.Out.WriteLine("用法: jcc inbox [--limit N] [--kind TYPE] [--mark-read] [--format text|json]");
        Console.Out.WriteLine("  --limit N      最多展示的未读事件数（默认 EnvironmentInbox.MaxEvents，上限 500）");
        Console.Out.WriteLine("  --kind TYPE    只查看指定事件类型（如 git_worktree_overlap / file_stale_write）");
        Console.Out.WriteLine("  --mark-read    查看后把未读游标推进到最新（默认只读，不改游标）");
        Console.Out.WriteLine("示例: jcc inbox --limit 20 --format text");
    }
}