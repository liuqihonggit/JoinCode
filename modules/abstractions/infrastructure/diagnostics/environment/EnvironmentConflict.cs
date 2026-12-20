namespace Infrastructure.Diagnostics;

/// <summary>一次 fresh 检测到的跨分支/worktree 同文件冲突（DSG073，用于 0 轮引导）。</summary>
public sealed record EnvironmentConflict {
    /// <summary>仓库根目录。</summary>
    public required string Root { get; init; }

    /// <summary>当前分支 / detached 标签。</summary>
    public required string CurrentBranch { get; init; }

    /// <summary>对方分支或 worktree 展示标签。</summary>
    public required string OtherLabel { get; init; }

    /// <summary>对方 ref（分支名或 commit）。</summary>
    public required string OtherRef { get; init; }

    /// <summary>重叠文件列表。</summary>
    public required IReadOnlyList<string> Paths { get; init; }

    /// <summary>warn / critical。</summary>
    public string Severity { get; init; } = "warn";

    /// <summary>是否存在真实合并冲突。</summary>
    public bool MergeConflict { get; init; }

    /// <summary>诊断证据文本。</summary>
    public string Evidence { get; init; } = string.Empty;
}

/// <summary>把 0 轮冲突格式化为带预设选项的紧凑 XML（DSG073）。</summary>
public static class EnvironmentConflictFormatter {
    /// <summary>生成冲突引导卡；无冲突返回空串；超长时保留尾部闭合标签。</summary>
    public static string FormatBootstrap(IReadOnlyList<EnvironmentConflict> conflicts, int maxChars = 560) {
        if (conflicts is null || conflicts.Count == 0) return string.Empty;
        var conflict = conflicts[0];
        var more = conflicts.Count > 1 ? $"（另{conflicts.Count - 1}个分支重叠）" : string.Empty;
        var previewPaths = conflict.Paths.Take(3).ToList();
        var pathList = string.Join(",", previewPaths);
        if (conflict.Paths.Count > previewPaths.Count) pathList += $"…+{conflict.Paths.Count - previewPaths.Count}";
        var cmdPaths = string.Join(" ", previewPaths.Select(QuoteArg));
        var current = QuoteArg(conflict.CurrentBranch);
        var other = QuoteArg(conflict.OtherRef);
        var inspect = $"git diff --stat {current}...{other} -- {cmdPaths}";
        var body = new StringBuilder();
        body.Append($"分支 {conflict.CurrentBranch} 与 {conflict.OtherLabel} 同时改 {conflict.Paths.Count} 文件: {pathList}{more}｜");
        body.Append("预设(选一,中风险不自动执行): ");
        body.Append($"inspect_diff: {inspect} (推荐/只读); ");
        if (conflict.MergeConflict)
            body.Append($"inspect_conflict: git merge-tree --write-tree --name-only {current} {other} (只读); ");
        body.Append($"stash_local: git stash push -m jcc-conflict -- {cmdPaths} (中风险); ");
        body.Append("continue_guarded: 保留现状继续(写前守卫防覆盖)");
        var xml = $"<bootstrap_conflict kind=\"git_worktree_overlap\" severity=\"{Escape(conflict.Severity)}\" " +
            $"current=\"{Escape(conflict.CurrentBranch)}\" other=\"{Escape(conflict.OtherLabel)}\" " +
            $"conflict=\"{(conflict.MergeConflict ? "true" : "false")}\" files=\"{Escape(pathList)}\" ignorable=\"true\">" +
            $"{Escape(body.ToString())}</bootstrap_conflict>";
        return TruncateXml(xml, maxChars);
    }

    private static string QuoteArg(string value) =>
        value.Any(char.IsWhiteSpace) ? $"\"{value.Replace("\"", "\\\"", StringComparison.Ordinal)}\"" : value;

    private static string TruncateXml(string xml, int maxChars) {
        if (maxChars <= 0 || xml.Length <= maxChars) return xml;
        const string close = "</bootstrap_conflict>";
        var keep = Math.Max(1, maxChars - close.Length - 1);
        return string.Concat(xml.AsSpan(0, Math.Min(keep, xml.Length)), "…", close);
    }

    private static string Escape(string text) =>
        System.Security.SecurityElement.Escape(text) ?? string.Empty;
}

/// <summary>
/// 0 轮冲突探测器（DSG073）— 查询开始前 fresh 定位仓库根并调用 <see cref="GitWorktreeOverlapDetector.DetectAsync"/>。
/// <para>5 秒同仓库结果缓存，避免同一轮多个子代理重复跑 git；超时/失败降级为空，不影响主流程。</para>
/// </summary>
public static class EnvironmentBootstrapProbe {
    private static readonly ConcurrentDictionary<string, (DateTimeOffset At, IReadOnlyList<EnvironmentConflict> Items)> s_cache =
        new(StringComparer.OrdinalIgnoreCase);
    private static TimeSpan CacheTtl => RuntimeEventSettings.BootstrapCacheTtl;
    private static TimeSpan ProbeTimeout => RuntimeEventSettings.BootstrapProbeTimeout;

    /// <summary>fresh 探测指定工作目录（null 取当前目录）的跨分支重叠；返回空表示无冲突或不可用。</summary>
    public static async Task<IReadOnlyList<EnvironmentConflict>> ProbeAsync(
        string? workingDirectory = null, CancellationToken cancellationToken = default) {
        var fs = FileSystemFactory.Create();
        var start = string.IsNullOrWhiteSpace(workingDirectory) ? fs.GetCurrentDirectory() : workingDirectory;
        var root = FindRepoRoot(fs, start);
        if (root is null) return [];
        var now = DateTimeOffset.UtcNow;
        if (s_cache.TryGetValue(root, out var cached) && now - cached.At < CacheTtl)
            return cached.Items;
        try {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ProbeTimeout);
            var conflicts = await GitWorktreeOverlapDetector.CreateDefault()
                .DetectAsync(root, timeout.Token).ConfigureAwait(false);
            s_cache[root] = (now, conflicts);
            return conflicts;
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            Diag.WriteLine("[RUNTIME-BOOTSTRAP] probe timeout");
            return [];
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-BOOTSTRAP] probe failed: {ex.GetType().Name}: {ex.Message}");
            return [];
        }
    }

    private static string? FindRepoRoot(IFileSystem fs, string startDirectory) {
        var current = startDirectory;
        while (!string.IsNullOrWhiteSpace(current)) {
            var gitPath = Path.Combine(current, ".git");
            if (fs.DirectoryExists(gitPath) || fs.FileExists(gitPath)) return current;
            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal)) break;
            current = parent;
        }
        return null;
    }
}

/// <summary>进程内 TODO 轮次信号（DSG073）— TODO 列表变更后通知所有活跃感知源提前投递 normal 级事件。</summary>
public static class EnvironmentPerceptionSignals {
    private static long s_todoGeneration;

    /// <summary>当前 TODO 轮次代数（单调递增）。</summary>
    public static long TodoGeneration => Volatile.Read(ref s_todoGeneration);

    /// <summary>标记一次 TODO 列表轮次更新（写成功/清空后调用）。</summary>
    public static void NotifyTodoRound() => Interlocked.Increment(ref s_todoGeneration);
}