namespace Infrastructure.Diagnostics;

/// <summary>
/// 轻量环境观测器（DSG071）— 在工具调用/收件箱读取时按需比较 git 分支与 HEAD，
/// 变化才追加事件到 <see cref="EnvironmentEventLog"/>；不做常驻监控、不发邮件。
/// </summary>
public sealed class EnvironmentMonitor {
    private static readonly Lazy<EnvironmentMonitor> s_default = new(static () =>
        new EnvironmentMonitor(
            FileSystemFactory.Create(),
            EnvironmentEventLog.Default,
            EnvironmentEventRouter.Default,
            GitWorktreeOverlapDetector.CreateDefault()));
    private readonly IFileSystem _fs;
    private readonly EnvironmentEventLog _log;
    private readonly EnvironmentEventRouter? _router;
    private readonly GitWorktreeOverlapDetector? _overlapDetector;

    /// <summary>按文件系统抽象与事件日志创建实例（测试用独立目录；检测器可选）。</summary>
    public EnvironmentMonitor(
        IFileSystem fileSystem,
        EnvironmentEventLog log,
        EnvironmentEventRouter? router = null,
        GitWorktreeOverlapDetector? overlapDetector = null) {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(log);
        _fs = fileSystem;
        _log = log;
        _router = router;
        _overlapDetector = overlapDetector;
    }

    /// <summary>默认实例（真实文件系统 + ~/.jcc/environment）。</summary>
    public static EnvironmentMonitor Default => s_default.Value;

    /// <summary>观测当前工作目录（或指定目录）所属 git 仓库；首次只建基线，变化才记事件。</summary>
    /// <param name="workingDirectory">要观测的目录（为空取当前目录）。</param>
    /// <param name="scanOverlap">是否顺带执行节流的跨分支/worktree 重叠扫描（查询边界已有 fresh 探测时可关闭）。</param>
    public void Observe(string? workingDirectory = null, bool scanOverlap = true) {
        try {
            if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.EnvironmentInbox)) return;
            var start = string.IsNullOrWhiteSpace(workingDirectory) ? _fs.GetCurrentDirectory() : workingDirectory;
            var root = GitRepoLocator.FindRoot(_fs, start);
            if (root is null) return;
            var current = CaptureSnapshot(root);
            if (current is null) return;

            var snapshotPath = SnapshotPath(root);
            var previous = ReadSnapshot(snapshotPath);
            if (previous is null) {
                WriteSnapshot(snapshotPath, current);
                if (scanOverlap) ScanOverlap(root);
                return;
            }
            var changed = false;
            if (!string.Equals(previous.Branch, current.Branch, StringComparison.Ordinal)) {
                Report(new EnvironmentEvent {
                    Kind = "git_branch",
                    Key = root,
                    OldValue = previous.Branch,
                    NewValue = current.Branch,
                    Source = "git",
                    Summary = $"分支切换：{previous.Branch} → {current.Branch}",
                });
                changed = true;
            }
            if (!string.Equals(previous.Head, current.Head, StringComparison.Ordinal)) {
                Report(new EnvironmentEvent {
                    Kind = "git_commit",
                    Key = root,
                    OldValue = previous.Head,
                    NewValue = current.Head,
                    Source = "git",
                    Summary = $"HEAD 变化：{previous.Head} → {current.Head}",
                });
                changed = true;
            }
            if (changed) WriteSnapshot(snapshotPath, current);
            if (scanOverlap) ScanOverlap(root);
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] observe failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void ScanOverlap(string root) {
        if (_overlapDetector is null) return;
        try {
            _overlapDetector.ScanIfDueAsync(root).GetAwaiter().GetResult();  // style-allow: sync-block — 同步观测契约: Observe 由工具调用同步边界调用，节流扫描随其同步完成
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-OVERLAP] monitor scan failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void Report(EnvironmentEvent evt) {
        if (_router is not null)
            _router.Route(evt);
        else
            _log.Append(evt with { Ts = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture) });
    }

    private GitEnvironmentSnapshot? CaptureSnapshot(string root) {
        var gitPath = Path.Combine(root, ".git");
        string gitDir;
        if (_fs.FileExists(gitPath)) {
            var pointer = ReadText(gitPath);
            if (pointer is null || !pointer.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase)) return null;
            var dir = pointer["gitdir:".Length..].Trim();
            gitDir = Path.IsPathRooted(dir) ? dir : Path.GetFullPath(Path.Combine(root, dir));
        } else {
            gitDir = gitPath;
        }

        var headText = ReadText(Path.Combine(gitDir, "HEAD"));
        if (headText is null) return null;
        headText = headText.Trim();
        if (headText.Length == 0) return null;

        if (headText.StartsWith("ref:", StringComparison.Ordinal)) {
            var refName = headText["ref:".Length..].Trim();
            var branch = refName.StartsWith("refs/heads/", StringComparison.Ordinal) ? refName["refs/heads/".Length..] : refName;
            var head = ResolveRef(gitDir, refName) ?? refName;
            return new GitEnvironmentSnapshot { Root = root, Branch = branch, Head = ShortSha(head) };
        }
        return new GitEnvironmentSnapshot { Root = root, Branch = "(detached)", Head = ShortSha(headText) };
    }

    private string? ResolveRef(string gitDir, string refName) {
        var direct = Path.Combine(gitDir, refName);
        if (_fs.FileExists(direct)) return ReadText(direct)?.Trim();

        var commonDir = ReadText(Path.Combine(gitDir, "commondir"))?.Trim();
        var checkDirs = new List<string> { gitDir };
        if (!string.IsNullOrWhiteSpace(commonDir)) {
            var resolved = Path.IsPathRooted(commonDir) ? commonDir : Path.GetFullPath(Path.Combine(gitDir, commonDir));
            checkDirs.Add(resolved);
        }
        foreach (var dir in checkDirs) {
            var candidate = Path.Combine(dir, refName);
            if (_fs.FileExists(candidate)) return ReadText(candidate)?.Trim();
            var packed = Path.Combine(dir, "packed-refs");
            if (!_fs.FileExists(packed)) continue;
            foreach (var line in _fs.ReadAllLines(packed)) {
                if (line.StartsWith('#') || line.Length == 0) continue;
                var space = line.IndexOf(' ');
                if (space <= 0) continue;
                if (string.Equals(line[(space + 1)..].Trim(), refName, StringComparison.Ordinal))
                    return line[..space].Trim();
            }
        }
        return null;
    }

    private GitEnvironmentSnapshot? ReadSnapshot(string path) {
        if (!_fs.FileExists(path)) return null;
        var raw = ReadText(path);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try {
            return RelaxedJsonSerializer.Deserialize(raw, EnvironmentInboxJsonContext.Default.GitEnvironmentSnapshot);
        } catch (JsonException ex) {
            Diag.WriteLine($"[ENV-INBOX] snapshot parse failed: {ex.Message}");
            return null;
        }
    }

    private void WriteSnapshot(string path, GitEnvironmentSnapshot snapshot) {
        try {
            _fs.CreateDirectory(Path.GetDirectoryName(path) ?? _log.DirectoryPath);
            var json = RelaxedJsonSerializer.Serialize(snapshot, EnvironmentInboxJsonContext.Default);
            _fs.WriteAllText(path, json).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步快照写入: Observe 同步 API 内落盘
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] snapshot write failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private string SnapshotPath(string root) {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root))).ToLowerInvariant()[..16];
        return Path.Combine(_log.DirectoryPath, $"git-snapshot-{hash}.json");
    }

    private string? ReadText(string path) {
        try {
            if (!_fs.FileExists(path)) return null;
            return _fs.ReadAllText(path).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步快照读取: Observe 同步 API 内读取
        } catch (Exception ex) {
            Diag.WriteLine($"[ENV-INBOX] read {path} failed: {ex.Message}");
            return null;
        }
    }

    private static string ShortSha(string value) => value.Length > 12 ? value[..12] : value;
}

/// <summary>git 仓库根定位（DSG071）— 环境观测、重叠检测与 0 轮探测共用的唯一实现。</summary>
internal static class GitRepoLocator {
    /// <summary>目录本身是否为仓库根（.git 为目录或 worktree 的 gitdir 文件）。</summary>
    public static bool IsRepoRoot(IFileSystem fs, string directory) {
        var gitPath = Path.Combine(directory, ".git");
        return fs.DirectoryExists(gitPath) || fs.FileExists(gitPath);
    }

    /// <summary>从起始目录向上查找最近的 git 仓库根；找不到返回 null。</summary>
    public static string? FindRoot(IFileSystem fs, string? startDirectory) {
        var current = startDirectory;
        while (!string.IsNullOrWhiteSpace(current)) {
            if (IsRepoRoot(fs, current)) return current;
            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal)) break;
            current = parent;
        }
        return null;
    }
}