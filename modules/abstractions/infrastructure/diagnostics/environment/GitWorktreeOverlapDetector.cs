namespace Infrastructure.Diagnostics;

/// <summary>worktree 列表条目（解析 git worktree list --porcelain）。</summary>
internal sealed record WorktreeEntry(string Path, string Head, string HeadFull, string Branch);

/// <summary>重叠候选（其他 worktree 或最近本地分支）。</summary>
internal sealed record OverlapCandidate(string Label, string RefName, CommitSha HeadSha, IReadOnlyList<string> DirtyFiles);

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
            // 三路独立 git 调用同时发起：worktree 列表、分支引用、当前工作区 status，互不等待
            var worktreesTask = GetWorktreesAsync(canonical, ct);
            var branchRefsTask = GetBranchRefsAsync(canonical, ct);
            var currentDirtyTask = GetDirtyFilesAsync(canonical, ct);

            var worktrees = await worktreesTask.ConfigureAwait(false);
            if (worktrees.Count == 0) return null;
            var current = FindCurrentWorktree(worktrees, canonical);
            if (current is null) return null;
            var branch = NormalizeBranch(current);

            // worktree 列表到手后立刻并发拉起其它 worktree 的 status，不等分支引用
            var statusTasks = worktrees
                .Where(w => !PathEquals(w.Path, current.Path))
                .Select(wt => (wt, Dirty: _fs.DirectoryExists(wt.Path)
                    ? GetDirtyFilesAsync(wt.Path, ct)
                    : Task.FromResult<IReadOnlyList<string>>([])))
                .ToList();

            var branchRefs = await branchRefsTask.ConfigureAwait(false);
            var currentDirty = await currentDirtyTask.ConfigureAwait(false);
            await Task.WhenAll(statusTasks.Select(t => t.Dirty)).ConfigureAwait(false);

            var cutoff = _clock().ToUnixTimeSeconds() - RuntimeEventSettings.RecentBranchDays * 86400L;
            var candidates = BuildCandidates(branch, branchRefs, statusTasks, cutoff);
            var hits = await ComputeOverlapsAsync(canonical, branch, CommitSha.From(current.HeadFull), currentDirty, candidates, ct).ConfigureAwait(false);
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
        string? path = null, headFull = string.Empty, branch = string.Empty;
        foreach (var rawLine in output.Split('\n')) {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0) {
                FlushWorktree(list, ref path, ref headFull, ref branch);
                continue;
            }
            if (line.StartsWith("worktree ", StringComparison.Ordinal)) {
                FlushWorktree(list, ref path, ref headFull, ref branch);
                path = line["worktree ".Length..].Trim();
            } else if (line.StartsWith("HEAD ", StringComparison.Ordinal)) {
                headFull = line["HEAD ".Length..].Trim();
            } else if (line.StartsWith("branch refs/heads/", StringComparison.Ordinal)) {
                branch = line["branch refs/heads/".Length..].Trim();
            } else if (line == "detached") {
                branch = string.Empty;
            }
        }
        FlushWorktree(list, ref path, ref headFull, ref branch);
        return list;
    }

    private static void FlushWorktree(List<WorktreeEntry> list, ref string? path, ref string headFull, ref string branch) {
        var resolvedPath = path;
        if (!string.IsNullOrWhiteSpace(resolvedPath))
            list.Add(new WorktreeEntry(resolvedPath, ShortSha(headFull), headFull, branch));
        path = null;
        headFull = string.Empty;
        branch = string.Empty;
    }

    private static WorktreeEntry? FindCurrentWorktree(List<WorktreeEntry> worktrees, string root) =>
        worktrees.FirstOrDefault(w => PathEquals(w.Path, root));

    private static string NormalizeBranch(WorktreeEntry current) =>
        string.IsNullOrWhiteSpace(current.Branch)
            ? (string.IsNullOrWhiteSpace(current.Head) ? "(detached)" : $"detached@{current.Head}")
            : current.Branch;

    private static List<OverlapCandidate> BuildCandidates(
        string branch,
        IReadOnlyList<(string Name, CommitSha Sha, long? UpdatedAt)> branchRefs,
        IReadOnlyList<(WorktreeEntry Wt, Task<IReadOnlyList<string>> Dirty)> statusTasks, long cutoff) {
        var candidates = new List<OverlapCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { branch };
        var branchShas = branchRefs.ToDictionary(r => r.Name, r => r.Sha, StringComparer.Ordinal);

        foreach (var item in statusTasks) {
            var wt = item.Wt;
            var refName = string.IsNullOrWhiteSpace(wt.Branch) ? wt.HeadFull : wt.Branch;
            if (string.IsNullOrWhiteSpace(refName)) continue;
            var label = string.IsNullOrWhiteSpace(wt.Branch) ? $"worktree:{Path.GetFileName(wt.Path.TrimEnd('/', '\\'))}" : wt.Branch;
            if (!seen.Add(label)) continue;
            // 快捷比较用分支 ref 尖端 sha（worktree 检出 HEAD 可能与 ref 不一致）；
            // detached 退回检出 HEAD；分支 ref 缺失时留空，强制走旧的 diff 路径
            var headSha = wt.Branch.Length == 0
                ? CommitSha.From(wt.HeadFull)
                : branchShas.TryGetValue(wt.Branch, out var refSha) ? refSha : CommitSha.Empty;
            candidates.Add(new OverlapCandidate(label, refName, headSha, item.Dirty.Result));
        }

        var added = 0;
        foreach (var (name, sha, updatedAt) in branchRefs) {
            if (added >= RuntimeEventSettings.WorktreeMaxBranches) break;
            if (name.Length == 0 || name == branch || !seen.Add(name)) continue;
            // 时间戳缺失按最近处理（与旧 log 失败/解析失败 fail-open 语义一致）
            if (!updatedAt.HasValue || updatedAt.Value >= cutoff) {
                candidates.Add(new OverlapCandidate(name, name, sha, []));
                added++;
            }
        }
        return candidates;
    }

    private async Task<IReadOnlyList<(string Name, CommitSha Sha, long? UpdatedAt)>> GetBranchRefsAsync(string root, CancellationToken ct) {
        // 单次 for-each-ref 同时取分支名、尖端 sha 与提交时间，消除每分支一次 git log 子进程；
        // format 表达式含括号，走 argv 路径（ExecuteArgvAsync 已 SkipArgumentValidation）
        var result = await _git.ExecuteArgvAsync(
            ["for-each-ref", "--sort=-committerdate", "refs/heads",
                "--format=%(refname:short)%09%(objectname)%09%(committerdate:unix)"],
            DirectoryPath.From(root), ct).ConfigureAwait(false);
        if (!result.Success) return [];
        return result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(ParseBranchRefLine)
            .Where(static r => r.Name.Length > 0)
            .ToList();
    }

    private static (string Name, CommitSha Sha, long? UpdatedAt) ParseBranchRefLine(string rawLine) {
        var parts = rawLine.Trim().Split('\t');
        if (parts.Length == 0 || parts[0].Length == 0) return ("", CommitSha.Empty, null);
        var name = parts[0];
        var sha = CommitSha.From(parts.Length >= 2 ? parts[1] : null);
        long? updatedAt = parts.Length >= 3
            && long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var timestamp)
            ? timestamp
            : null;
        return (name, sha, updatedAt);
    }

    private async Task<List<OverlapHit>> ComputeOverlapsAsync(
        string root, string currentBranch, CommitSha currentHeadSha, IReadOnlyList<string> currentDirty,
        List<OverlapCandidate> candidates, CancellationToken ct) {
        // 候选之间的 merge-base/diff/merge-tree 相互独立，并发计算；各任务只写自己的槽位，无共享可变状态
        var slots = new Task<OverlapHit?>[candidates.Count];
        for (var i = 0; i < candidates.Count; i++) {
            var candidate = candidates[i];
            slots[i] = Task.Run(() => ComputeOneAsync(root, currentBranch, currentHeadSha, currentDirty, candidate, ct), ct);
        }
        await Task.WhenAll(slots).ConfigureAwait(false);
        var hits = new List<OverlapHit>();
        for (var i = 0; i < slots.Length; i++) {
            var hit = await slots[i].ConfigureAwait(false);
            if (hit is not null) hits.Add(hit);
        }
        return hits;
    }

    private async Task<OverlapHit?> ComputeOneAsync(
        string root, string currentBranch, CommitSha currentHeadSha, IReadOnlyList<string> currentDirty,
        OverlapCandidate candidate, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        var currentSet = new HashSet<string>(currentDirty, StringComparer.Ordinal);
        var otherSet = new HashSet<string>(candidate.DirtyFiles, StringComparer.Ordinal);
        // 候选尖端与当前 HEAD 同提交时：merge-base 即该提交，两侧 committed diff 均为空，跳过 merge-base+2×diff
        if (!SameHead(candidate.HeadSha, currentHeadSha))
            await AddCommittedDiffAsync(root, candidate.RefName, currentSet, otherSet, ct).ConfigureAwait(false);
        var overlap = currentSet.Intersect(otherSet)
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .OrderBy(static p => p, StringComparer.Ordinal)
            .Take(RuntimeEventSettings.MaxPathsPerEvent)
            .ToList();
        if (overlap.Count == 0) return null;
        var hasConflict = await HasMergeConflictAsync(root, currentBranch, candidate.RefName, ct).ConfigureAwait(false);
        var severity = hasConflict ? "critical" : "warn";
        var evidence = $"branch={currentBranch}; other={candidate.RefName}; merge_conflict={(hasConflict ? "true" : "false")}";
        return new OverlapHit(candidate.Label, candidate.RefName, overlap, severity, hasConflict, evidence);
    }

    private static bool SameHead(CommitSha candidateSha, CommitSha currentSha) =>
        !candidateSha.IsEmpty && !currentSha.IsEmpty
        && candidateSha == currentSha;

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