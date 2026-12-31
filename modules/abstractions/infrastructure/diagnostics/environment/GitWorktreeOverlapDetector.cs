namespace Infrastructure.Diagnostics;

/// <summary>worktree 列表条目（解析 git worktree list --porcelain）。</summary>
internal sealed record WorktreeEntry(string Path, string Head, string Branch);

/// <summary>重叠候选（其他 worktree 或最近本地分支）。</summary>
internal sealed record OverlapCandidate(string Label, string RefName, IReadOnlyList<string> DirtyFiles);

/// <summary>一次检测命中的重叠结果。</summary>
internal sealed record OverlapHit(
    string Label, string RefName, IReadOnlyList<string> Paths, string Severity, bool MergeConflict, string Evidence);

/// <summary>
/// Git 跨分支/worktree 同文件重叠检测器（DSG072）。
/// <para>按需扫描（工具边界 / jcc inbox / hint 注入前），按仓库节流；不常驻、不修改工作区；
/// 文件级交集命中后经 <see cref="EnvironmentEventRouter"/> 写收件箱并按规则直接发邮件。</para>
/// </summary>
public sealed class GitWorktreeOverlapDetector {
    private readonly IGitCommandRunner _git;
    private readonly IFileSystem _fs;
    private readonly EnvironmentEventLog _log;
    private readonly EnvironmentEventRouter? _router;
    private readonly Func<DateTimeOffset> _clock;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastScan = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>按 git 执行器、文件系统、日志与可选路由创建检测器（测试可注入 clock）。</summary>
    public GitWorktreeOverlapDetector(
        IGitCommandRunner git,
        IFileSystem fileSystem,
        EnvironmentEventLog log,
        EnvironmentEventRouter? router = null,
        Func<DateTimeOffset>? clock = null) {
        _git = git ?? throw new ArgumentNullException(nameof(git));
        _fs = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _router = router;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>默认实例（真实 git 进程 + ~/.jcc/environment）。</summary>
    public static GitWorktreeOverlapDetector CreateDefault() {
        var git = new global::IO.ProcessService.GitCommandRunner(
            global::IO.ProcessService.ProcessServiceFactory.Create());
        return new GitWorktreeOverlapDetector(git, FileSystemFactory.Create(), EnvironmentEventLog.Default, EnvironmentEventRouter.Default);
    }

    /// <summary>按仓库节流扫描；未到间隔直接返回空。</summary>
    public async Task<IReadOnlyList<EnvironmentEvent>> ScanIfDueAsync(string root, CancellationToken ct = default) {
        if (string.IsNullOrWhiteSpace(root)) return [];
        var key = SafeFullPath(root);
        if (string.IsNullOrEmpty(key) || !IsRepoRoot(key)) return [];
        var now = _clock();
        if (_lastScan.TryGetValue(key, out var last)
            && (now - last).TotalSeconds < RuntimeEventSettings.WorktreeScanIntervalSeconds)
            return [];
        _lastScan[key] = now;
        return await ScanAsync(key, ct).ConfigureAwait(false);
    }

    /// <summary>执行一次完整重叠扫描并落事件；签名未变不重复产出。</summary>
    public async Task<IReadOnlyList<EnvironmentEvent>> ScanAsync(string root, CancellationToken ct = default) {
        var core = await ScanCoreAsync(root, ct).ConfigureAwait(false);
        return core is null ? [] : SaveAndEmit(core.Value.Root, core.Value.Branch, core.Value.Hits);
    }

    /// <summary>fresh 检测当前重叠（不节流、不写快照、不发事件/邮件；DSG073 0 轮引导用）。</summary>
    public async Task<IReadOnlyList<EnvironmentConflict>> DetectAsync(string root, CancellationToken ct = default) {
        var core = await ScanCoreAsync(root, ct).ConfigureAwait(false);
        if (core is null) return [];
        return core.Value.Hits.Select(hit => new EnvironmentConflict {
            Root = core.Value.Root,
            CurrentBranch = core.Value.Branch,
            OtherLabel = hit.Label,
            OtherRef = hit.RefName,
            Paths = hit.Paths,
            Severity = hit.Severity,
            MergeConflict = hit.MergeConflict,
            Evidence = hit.Evidence,
        }).ToList();
    }

    private async Task<(string Root, string Branch, List<OverlapHit> Hits)?> ScanCoreAsync(string root, CancellationToken ct) {
        if (string.IsNullOrWhiteSpace(root)) return null;
        var canonical = SafeFullPath(root);
        if (string.IsNullOrEmpty(canonical) || !IsRepoRoot(canonical)) return null;
        try {
            var worktrees = await GetWorktreesAsync(canonical, ct).ConfigureAwait(false);
            if (worktrees.Count == 0) return null;
            var current = FindCurrentWorktree(worktrees, canonical);
            if (current is null) return null;
            var branch = NormalizeBranch(current);
            var currentDirty = await GetDirtyFilesAsync(canonical, ct).ConfigureAwait(false);
            var candidates = await BuildCandidatesAsync(canonical, worktrees, current, branch, ct).ConfigureAwait(false);
            var hits = await ComputeOverlapsAsync(canonical, branch, currentDirty, candidates, ct).ConfigureAwait(false);
            return (canonical, branch, hits);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-OVERLAP] scan failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private async Task<List<WorktreeEntry>> GetWorktreesAsync(string root, CancellationToken ct) {
        var result = await _git.ExecuteAsync("worktree list --porcelain", DirectoryPath.From(root), ct).ConfigureAwait(false);
        if (!result.Success) return [];
        return ParseWorktrees(result.Output);
    }

    private static List<WorktreeEntry> ParseWorktrees(string output) {
        var list = new List<WorktreeEntry>();
        string? path = null, head = string.Empty, branch = string.Empty;
        foreach (var rawLine in output.Split('\n')) {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0) {
                FlushWorktree(list, ref path, ref head, ref branch);
                continue;
            }
            if (line.StartsWith("worktree ", StringComparison.Ordinal)) {
                FlushWorktree(list, ref path, ref head, ref branch);
                path = line["worktree ".Length..].Trim();
            } else if (line.StartsWith("HEAD ", StringComparison.Ordinal)) {
                head = ShortSha(line["HEAD ".Length..].Trim());
            } else if (line.StartsWith("branch refs/heads/", StringComparison.Ordinal)) {
                branch = line["branch refs/heads/".Length..].Trim();
            } else if (line == "detached") {
                branch = string.Empty;
            }
        }
        FlushWorktree(list, ref path, ref head, ref branch);
        return list;
    }

    private static void FlushWorktree(List<WorktreeEntry> list, ref string? path, ref string head, ref string branch) {
        var resolvedPath = path;
        if (!string.IsNullOrWhiteSpace(resolvedPath))
            list.Add(new WorktreeEntry(resolvedPath, head, branch));
        path = null;
        head = string.Empty;
        branch = string.Empty;
    }

    private static WorktreeEntry? FindCurrentWorktree(List<WorktreeEntry> worktrees, string root) =>
        worktrees.FirstOrDefault(w => PathEquals(w.Path, root));

    private static string NormalizeBranch(WorktreeEntry current) =>
        string.IsNullOrWhiteSpace(current.Branch)
            ? (string.IsNullOrWhiteSpace(current.Head) ? "(detached)" : $"detached@{current.Head}")
            : current.Branch;

    private async Task<List<OverlapCandidate>> BuildCandidatesAsync(
        string root, List<WorktreeEntry> worktrees, WorktreeEntry current, string branch, CancellationToken ct) {
        var candidates = new List<OverlapCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { branch };
        foreach (var wt in worktrees) {
            if (PathEquals(wt.Path, current.Path)) continue;
            var refName = string.IsNullOrWhiteSpace(wt.Branch) ? wt.Head : wt.Branch;
            if (string.IsNullOrWhiteSpace(refName)) continue;
            var label = string.IsNullOrWhiteSpace(wt.Branch) ? $"worktree:{Path.GetFileName(wt.Path.TrimEnd('/', '\\'))}" : wt.Branch;
            if (!seen.Add(label)) continue;
            var dirty = _fs.DirectoryExists(wt.Path)
                ? await GetDirtyFilesAsync(wt.Path, ct).ConfigureAwait(false)
                : [];
            candidates.Add(new OverlapCandidate(label, refName, dirty));
        }
        await AddRecentBranchesAsync(root, branch, candidates, seen, ct).ConfigureAwait(false);
        return candidates;
    }

    private async Task AddRecentBranchesAsync(
        string root, string currentBranch, List<OverlapCandidate> candidates, HashSet<string> seen, CancellationToken ct) {
        var result = await _git.ExecuteAsync("branch --sort=-committerdate --no-color", DirectoryPath.From(root), ct).ConfigureAwait(false);
        if (!result.Success) return;
        var cutoff = _clock().ToUnixTimeSeconds() - RuntimeEventSettings.RecentBranchDays * 86400L;
        var added = 0;
        foreach (var rawLine in result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
            if (added >= RuntimeEventSettings.WorktreeMaxBranches) break;
            var name = ParseBranchLine(rawLine);
            if (name.Length == 0 || name == currentBranch || !seen.Add(name)) continue;
            if (await IsBranchRecentAsync(root, name, cutoff, ct).ConfigureAwait(false)) {
                candidates.Add(new OverlapCandidate(name, name, []));
                added++;
            }
        }
    }

    private static string ParseBranchLine(string rawLine) {
        var line = rawLine.Trim();
        if (line.StartsWith("* ", StringComparison.Ordinal)) line = line[2..].Trim();
        if (line.Length == 0 || line.StartsWith("(", StringComparison.Ordinal)) return string.Empty;
        var space = line.IndexOf(' ');
        return space > 0 ? line[..space] : line;
    }

    private async Task<bool> IsBranchRecentAsync(string root, string branch, long cutoff, CancellationToken ct) {
        var result = await _git.ExecuteAsync($"log -1 --format=%ct {branch}", DirectoryPath.From(root), ct).ConfigureAwait(false);
        if (!result.Success) return true;
        return !long.TryParse(result.Output.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var updatedAt)
            || updatedAt >= cutoff;
    }

    private async Task<List<OverlapHit>> ComputeOverlapsAsync(
        string root, string currentBranch, IReadOnlyList<string> currentDirty, List<OverlapCandidate> candidates, CancellationToken ct) {
        var hits = new List<OverlapHit>();
        foreach (var candidate in candidates) {
            ct.ThrowIfCancellationRequested();
            var currentSet = new HashSet<string>(currentDirty, StringComparer.Ordinal);
            var otherSet = new HashSet<string>(candidate.DirtyFiles, StringComparer.Ordinal);
            await AddCommittedDiffAsync(root, candidate.RefName, currentSet, otherSet, ct).ConfigureAwait(false);
            var overlap = currentSet.Intersect(otherSet)
                .Where(static p => !string.IsNullOrWhiteSpace(p))
                .OrderBy(static p => p, StringComparer.Ordinal)
                .Take(RuntimeEventSettings.MaxPathsPerEvent)
                .ToList();
            if (overlap.Count == 0) continue;
            var hasConflict = await HasMergeConflictAsync(root, currentBranch, candidate.RefName, ct).ConfigureAwait(false);
            var severity = hasConflict ? "critical" : "warn";
            var evidence = $"branch={currentBranch}; other={candidate.RefName}; merge_conflict={(hasConflict ? "true" : "false")}";
            hits.Add(new OverlapHit(candidate.Label, candidate.RefName, overlap, severity, hasConflict, evidence));
        }
        return hits;
    }

    private async Task AddCommittedDiffAsync(
        string root, string otherRef, HashSet<string> currentSet, HashSet<string> otherSet, CancellationToken ct) {
        var baseResult = await _git.ExecuteAsync($"merge-base HEAD {otherRef}", DirectoryPath.From(root), ct).ConfigureAwait(false);
        if (!baseResult.Success) return;
        var mergeBase = baseResult.Output.Trim();
        if (mergeBase.Length == 0) return;
        foreach (var path in await DiffNamesAsync(root, mergeBase, "HEAD", ct).ConfigureAwait(false))
            currentSet.Add(path);
        foreach (var path in await DiffNamesAsync(root, mergeBase, otherRef, ct).ConfigureAwait(false))
            otherSet.Add(path);
    }

    private async Task<IReadOnlyList<string>> DiffNamesAsync(string root, string baseRef, string targetRef, CancellationToken ct) {
        var result = await _git.ExecuteAsync($"-c core.quotepath=false diff --name-only {baseRef} {targetRef}", DirectoryPath.From(root), ct).ConfigureAwait(false);
        if (!result.Success) return [];
        return ParsePathLines(result.Output);
    }

    private async Task<bool> HasMergeConflictAsync(string root, string currentBranch, string otherRef, CancellationToken ct) {
        if (currentBranch.StartsWith("detached@", StringComparison.Ordinal)) return false;
        try {
            var conflict = await _git.DetectMergeConflictAsync(currentBranch, otherRef, DirectoryPath.From(root), ct).ConfigureAwait(false);
            return conflict.HasConflict;
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-OVERLAP] merge-tree failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private async Task<IReadOnlyList<string>> GetDirtyFilesAsync(string workingDirectory, CancellationToken ct) {
        var result = await _git.ExecuteAsync("-c core.quotepath=false status --porcelain", DirectoryPath.From(workingDirectory), ct).ConfigureAwait(false);
        if (!result.Success) return [];
        return ParsePorcelainStatus(result.Output);
    }

    private static IReadOnlyList<string> ParsePorcelainStatus(string output) {
        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in output.Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
            var line = raw.TrimEnd('\r');
            if (line.Length < 4) continue;
            var payload = line[3..].Trim();
            if (payload.Length == 0) continue;
            var arrow = payload.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow >= 0) {
                AddStatusPath(files, payload[..arrow]);
                AddStatusPath(files, payload[(arrow + 4)..]);
            } else {
                AddStatusPath(files, payload);
            }
        }
        return files.OrderBy(static p => p, StringComparer.Ordinal).ToList();
    }

    private static void AddStatusPath(HashSet<string> files, string rawPath) {
        var path = rawPath.Trim().Trim('"').Replace('\\', '/');
        if (path.Length > 0) files.Add(path);
    }

    private static IReadOnlyList<string> ParsePathLines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(static l => l.Trim().Trim('"').Replace('\\', '/'))
            .Where(static p => p.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static p => p, StringComparer.Ordinal)
            .ToList();

    private IReadOnlyList<EnvironmentEvent> SaveAndEmit(string root, string currentBranch, List<OverlapHit> hits) {
        var snapshotPath = Path.Combine(_log.DirectoryPath, $"git-overlap-{Sha16(root)}.json");
        var previous = LoadSnapshot(snapshotPath);
        var current = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var hit in hits)
            current[hit.Label] = string.Join("\n", hit.Paths);
        var events = new List<EnvironmentEvent>();
        foreach (var hit in hits) {
            if (previous.Overlaps.TryGetValue(hit.Label, out var oldSig)
                && string.Equals(oldSig, current[hit.Label], StringComparison.Ordinal))
                continue;
            events.Add(EmitOverlapEvent(root, currentBranch, hit));
        }
        if (!SnapshotEquals(previous.Overlaps, current))
            WriteSnapshot(snapshotPath, current);
        return events;
    }

    private EnvironmentEvent EmitOverlapEvent(string root, string currentBranch, OverlapHit hit) {
        var preview = string.Join(", ", hit.Paths.Take(5));
        if (hit.Paths.Count > 5) preview += $" …(+{hit.Paths.Count - 5})";
        var evt = new EnvironmentEvent {
            Kind = "git_worktree_overlap",
            Key = root,
            OldValue = currentBranch,
            NewValue = hit.Label,
            Severity = hit.Severity,
            Source = "git",
            Summary = $"分支 {currentBranch} 与 {hit.Label} 同时修改了 {hit.Paths.Count} 个文件：{preview}",
            Paths = hit.Paths,
            Evidence = hit.Evidence,
        };
        if (_router is not null) return _router.Route(evt);
        var appended = evt with {
            Id = Guid.NewGuid().ToString("N")[..12],
            Ts = _clock().ToString("O", CultureInfo.InvariantCulture),
        };
        _log.Append(appended);
        return appended;
    }

    private GitOverlapSnapshot LoadSnapshot(string path) {
        try {
            if (!_fs.FileExists(path)) return new GitOverlapSnapshot();
            var raw = _fs.ReadAllText(path).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步重叠扫描契约: ScanIfDue 由环境观测同步调用
            return RelaxedJsonSerializer.Deserialize(raw, EnvironmentInboxJsonContext.Default.GitOverlapSnapshot)
                ?? new GitOverlapSnapshot();
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-OVERLAP] snapshot read failed: {ex.Message}");
            return new GitOverlapSnapshot();
        }
    }

    private void WriteSnapshot(string path, Dictionary<string, string> overlaps) {
        try {
            _fs.CreateDirectory(_log.DirectoryPath);
            var snapshot = new GitOverlapSnapshot { Overlaps = overlaps };
            var json = RelaxedJsonSerializer.Serialize(snapshot, EnvironmentInboxJsonContext.Default);
            _fs.WriteAllText(path, json).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步重叠快照写入: ScanIfDue 同步路径内落盘
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-OVERLAP] snapshot write failed: {ex.Message}");
        }
    }

    private static bool SnapshotEquals(Dictionary<string, string> left, Dictionary<string, string> right) =>
        left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var value) && value == pair.Value);

    private bool IsRepoRoot(string root) => GitRepoLocator.IsRepoRoot(_fs, root);

    private static string SafeFullPath(string path) {
        try {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-OVERLAP] invalid path: {ex.Message}");
            return string.Empty;
        }
    }

    private static bool PathEquals(string left, string right) {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(SafeFullPath(left), SafeFullPath(right), comparison);
    }

    private static string ShortSha(string sha) => sha.Length <= 12 ? sha : sha[..12];

    private static string Sha16(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..16];
}