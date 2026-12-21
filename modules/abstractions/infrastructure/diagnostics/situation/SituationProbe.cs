namespace Infrastructure.Diagnostics;

/// <summary>一次环境探测结果 — 客观事实 + 切换比较 + 各阶段降级信息。</summary>
public sealed record SituationProbeResult {
    /// <summary>感知快照。</summary>
    public required SituationSnapshot Snapshot { get; init; }
    /// <summary>与上一锚点的比较结果。</summary>
    public required SituationSwitch Switch { get; init; }
    /// <summary>本次生成的锚点。</summary>
    public required SituationAnchor Anchor { get; init; }
    /// <summary>OS 探测异常（空=正常）。</summary>
    public string OsError { get; init; } = string.Empty;
    /// <summary>Git 仓库/历史探测异常（空=正常）。</summary>
    public string GitError { get; init; } = string.Empty;
    /// <summary>项目感知失败阶段（kind/language/toolchain/history/docs，空=正常）。</summary>
    public string ProjectErrorStage { get; init; } = string.Empty;
    /// <summary>项目感知失败原因。</summary>
    public string ProjectError { get; init; } = string.Empty;
    /// <summary>整体采集失败原因（空=可用）。</summary>
    public string CollectionError { get; init; } = string.Empty;
}

/// <summary>
/// 环境/项目/Git 探测器 — 产出结构化事实，复用第 0 轮工具探测缓存；
/// 按 host+cwd 缓存，检测到会话换电脑/换目录时使缓存失效并强制重探（DSG075 / ADR 0237）。
/// </summary>
public sealed class SituationProbe {
    private sealed record CacheEntry(DateTimeOffset At, SituationSnapshot Snapshot);

    private sealed record ProjectBasics(
        SituationProjectKind Kind,
        IReadOnlyList<string> Languages,
        IReadOnlyList<string> RequiredTools,
        bool HasDocumentation,
        IReadOnlyList<string> DocConventions,
        bool IsGitRepo,
        string GitRoot);

    private static readonly Lazy<SituationProbe> s_default = new(static () =>
        new SituationProbe(FileSystemFactory.Create(), global::IO.ProcessService.ProcessServiceFactory.Create()));

    private static readonly ConcurrentDictionary<string, CacheEntry> s_cache = new(StringComparer.Ordinal);

    private static readonly (string Language, string Tool, string[] Markers, string[] Extensions)[] s_languageRules = [
        ("C#", "dotnet", ["global.json"], [".csproj", ".sln", ".slnx", ".cs"]),
        ("JavaScript/TypeScript", "node", ["package.json", "tsconfig.json", "package-lock.json", "pnpm-lock.yaml", "yarn.lock"], [".js", ".ts", ".jsx", ".tsx", ".mjs", ".cjs"]),
        ("Python", "python", ["pyproject.toml", "requirements.txt", "setup.py", "Pipfile"], [".py"]),
        ("Go", "go", ["go.mod"], [".go"]),
        ("Rust", "rustc", ["Cargo.toml"], [".rs"]),
        ("Java", "java", ["pom.xml", "build.gradle", "build.gradle.kts"], [".java"]),
        ("PHP", "php", ["composer.json"], [".php"]),
        ("Ruby", "ruby", ["Gemfile"], [".rb"]),
        ("PowerShell", "powershell", [], [".ps1", ".psm1", ".psd1"]),
    ];

    private static readonly string[] s_docConventionCandidates = [
        "AGENTS.md", "CLAUDE.md", "README.md", "CONTRIBUTING.md", ".editorconfig", "docs",
    ];

    private readonly IFileSystem _fs;
    private readonly IProcessService _processService;
    private readonly EnvironmentRoundZeroProbe _toolProbe;
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>创建探测器（测试可注入文件系统/进程服务/工具探测与时钟）。</summary>
    public SituationProbe(IFileSystem fileSystem, IProcessService processService, EnvironmentRoundZeroProbe? toolProbe = null, Func<DateTimeOffset>? clock = null) {
        _fs = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _processService = processService ?? throw new ArgumentNullException(nameof(processService));
        _toolProbe = toolProbe ?? new EnvironmentRoundZeroProbe(fileSystem, processService);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>默认探测器。</summary>
    public static SituationProbe Default => s_default.Value;

    /// <summary>清空 host+cwd 级探测缓存。</summary>
    public static void ClearCache() => s_cache.Clear();

    /// <summary>采集当前环境；除查询取消外不抛出，任何阶段异常降级为显式错误字段。</summary>
    public async Task<SituationProbeResult> CollectAsync(string? workingDirectory, SituationAnchor? previous, CancellationToken cancellationToken = default) {
        var host = SituationHost.Capture(workingDirectory);
        try {
            var cacheKey = $"{host.HostKey}|{host.WorkingDirectory}";
            var bypassCache = previous is { IsEmpty: false }
                && (!string.Equals(previous.Host, host.HostKey, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(previous.WorkingDirectory, host.WorkingDirectory, StringComparison.OrdinalIgnoreCase));
            SituationSnapshot snapshot;
            if (!bypassCache && s_cache.TryGetValue(cacheKey, out var cached) && _clock() - cached.At < RuntimeEventSettings.RoundZeroProbeCacheTtl) {
                snapshot = cached.Snapshot;
            } else {
                if (bypassCache) _toolProbe.InvalidateToolCache();
                snapshot = await ProbeFreshAsync(host, cancellationToken).ConfigureAwait(false);
                s_cache[cacheKey] = new CacheEntry(_clock(), snapshot);
                PruneCache();
            }
            // 预热或命中缓存时，快照的 Host 始终取当前捕获值，确保主机身份与工作目录准确
            snapshot = snapshot with { Host = host };
            var anchor = SituationAnchor.From(snapshot);
            var comparison = CompareAnchors(previous, anchor);
            return new SituationProbeResult {
                Snapshot = snapshot,
                Switch = comparison,
                Anchor = anchor,
                OsError = snapshot.DegradedReasons.FirstOrDefault(static r => r.StartsWith("os:", StringComparison.Ordinal))?.Split(':', 2).LastOrDefault() ?? string.Empty,
                GitError = snapshot.DegradedReasons.FirstOrDefault(static r => r.StartsWith("git:", StringComparison.Ordinal))?.Split(':', 2).LastOrDefault() ?? string.Empty,
                ProjectErrorStage = snapshot.DegradedReasons.FirstOrDefault(static r => r.StartsWith("project:", StringComparison.Ordinal))?.Split(':').ElementAtOrDefault(1) ?? string.Empty,
                ProjectError = snapshot.DegradedReasons.FirstOrDefault(static r => r.StartsWith("project:", StringComparison.Ordinal)) ?? string.Empty,
            };
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[SITUATION] collect failed: {ex.GetType().Name}: {ex.Message}");
            var fallback = new SituationSnapshot { Host = host, DegradedReasons = [$"collect:{ex.GetType().Name}: {ex.Message}"] };
            var anchor = SituationAnchor.From(fallback);
            return new SituationProbeResult {
                Snapshot = fallback,
                Switch = CompareAnchors(previous, anchor),
                Anchor = anchor,
                CollectionError = $"{ex.GetType().Name}: {ex.Message}",
            };
        }
    }

    private sealed class ProbeState {
        /// <summary>降级原因列表。</summary>
        public List<string> Degraded { get; } = [];
        /// <summary>已探测工具事实（按名称）。</summary>
        public Dictionary<string, EnvironmentFact> Facts { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>项目基础识别结果。</summary>
        public ProjectBasics Basics { get; set; } = new(SituationProjectKind.Unknown, [], [], false, [], false, string.Empty);
        /// <summary>缺失的必需工具。</summary>
        public List<string> MissingTools { get; } = [];
        /// <summary>项目感知失败阶段。</summary>
        public string ProjectErrorStage { get; set; } = string.Empty;
        /// <summary>项目感知失败原因。</summary>
        public string ProjectError { get; set; } = string.Empty;
        /// <summary>Git 探测异常。</summary>
        public string GitError { get; set; } = string.Empty;
        /// <summary>当前分支。</summary>
        public string GitBranch { get; set; } = string.Empty;
        /// <summary>最近提交列表。</summary>
        public List<SituationCommit> RecentCommits { get; set; } = [];
    }

    private async Task<SituationSnapshot> ProbeFreshAsync(SituationHost host, CancellationToken cancellationToken) {
        var cwd = host.WorkingDirectory;
        var state = new ProbeState();
        await ProbeOsAsync(cwd, state, cancellationToken).ConfigureAwait(false);
        await ProbeProjectAsync(cwd, state, cancellationToken).ConfigureAwait(false);
        await ProbeGitAsync(state, cancellationToken).ConfigureAwait(false);

        var pythonFact = PickPresent(state.Facts, "python", "python3");
        var powerShellFact = state.Facts.GetValueOrDefault("powershell");
        var gitFact = state.Facts.GetValueOrDefault("git");
        return new SituationSnapshot {
            Host = host,
            PythonPresent = pythonFact is { Present: true },
            PythonVersion = pythonFact?.Version ?? string.Empty,
            PowerShellPresent = powerShellFact is { Present: true },
            PowerShellVersion = powerShellFact?.Version ?? string.Empty,
            PowerShellDetail = powerShellFact?.Detail ?? string.Empty,
            GitPresent = gitFact is { Present: true },
            GitVersion = gitFact?.Version ?? string.Empty,
            ProjectKind = state.Basics.Kind,
            Languages = state.Basics.Languages,
            RequiredTools = state.Basics.RequiredTools,
            MissingTools = state.MissingTools,
            ToolchainReady = state.ProjectErrorStage != "toolchain" && state.MissingTools.Count == 0,
            HasDocumentation = state.Basics.HasDocumentation,
            IsGitRepo = state.Basics.IsGitRepo,
            GitRoot = state.Basics.GitRoot,
            GitBranch = state.GitBranch,
            RecentCommits = state.RecentCommits,
            DocConventions = state.Basics.DocConventions,
            DegradedReasons = state.Degraded,
        };
    }

    private async Task ProbeOsAsync(string cwd, ProbeState state, CancellationToken cancellationToken) {
        try {
            var facts = await ProbeToolsAsync(cwd, ["python", "python3", "powershell", "git"], cancellationToken).ConfigureAwait(false);
            foreach (var fact in facts) state.Facts[fact.Name] = fact;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            state.Degraded.Add($"os:{ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task ProbeProjectAsync(string cwd, ProbeState state, CancellationToken cancellationToken) {
        try {
            state.Basics = DetectBasics(cwd);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            state.ProjectErrorStage = "kind";
            state.ProjectError = $"{ex.GetType().Name}: {ex.Message}";
            state.Degraded.Add($"project:kind:{state.ProjectError}");
            return;
        }

        try {
            var requiredProbeTools = new List<string>();
            foreach (var tool in state.Basics.RequiredTools) {
                if (tool.Equals("python", StringComparison.OrdinalIgnoreCase)) {
                    requiredProbeTools.Add("python");
                    requiredProbeTools.Add("python3");
                } else if (EnvironmentRoundZeroProbe.IsSupportedTool(tool)) {
                    requiredProbeTools.Add(tool);
                }
            }
            var extraFacts = requiredProbeTools.Count == 0
                ? []
                : await ProbeToolsAsync(cwd, requiredProbeTools, cancellationToken).ConfigureAwait(false);
            foreach (var fact in extraFacts) state.Facts[fact.Name] = fact;
            foreach (var tool in state.Basics.RequiredTools) {
                if (!IsToolAvailable(tool, state.Facts)) state.MissingTools.Add(tool);
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            state.ProjectErrorStage = "toolchain";
            state.ProjectError = $"{ex.GetType().Name}: {ex.Message}";
            state.Degraded.Add($"project:toolchain:{state.ProjectError}");
        }
    }

    private async Task ProbeGitAsync(ProbeState state, CancellationToken cancellationToken) {
        if (!state.Basics.IsGitRepo) return;
        try {
            var history = await ProbeGitHistoryAsync(state.Basics.GitRoot, cancellationToken).ConfigureAwait(false);
            state.GitBranch = history.Branch;
            state.RecentCommits = history.Commits;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            state.GitError = $"{ex.GetType().Name}: {ex.Message}";
            state.Degraded.Add($"git:{state.GitError}");
            if (state.ProjectErrorStage.Length > 0) return;
            state.ProjectErrorStage = "history";
            state.ProjectError = state.GitError;
            state.Degraded.Add($"project:history:{state.ProjectError}");
        }
    }

    private async Task<IReadOnlyList<EnvironmentFact>> ProbeToolsAsync(string cwd, IEnumerable<string> tools, CancellationToken cancellationToken) {
        var distinct = tools.Where(EnvironmentRoundZeroProbe.IsSupportedTool).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (distinct.Length == 0) return [];
        var config = new RuntimeRoundZeroConfig {
            Tools = distinct,
            InstructionFiles = [],
            ToolTimeoutMs = 1500,
            UniversalRecommendTools = [],
            ProjectMarkers = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal),
            InstallMode = RuntimeRoundZeroConfig.InstallModeOff,
        };
        return await _toolProbe.ProbeAsync(cwd, config, cancellationToken).ConfigureAwait(false);
    }

    private ProjectBasics DetectBasics(string cwd) {
        var files = ListTopLevelFiles(cwd);
        var languages = new List<string>();
        var requiredTools = new List<string>();
        foreach (var rule in s_languageRules) {
            var matched = rule.Markers.Any(m => files.Contains(m))
                || files.Any(f => rule.Extensions.Any(ext => f.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));
            if (!matched) continue;
            languages.Add(rule.Language);
            if (!requiredTools.Contains(rule.Tool, StringComparer.OrdinalIgnoreCase))
                requiredTools.Add(rule.Tool);
        }

        var hasDocsFiles = files.Any(static f => IsDocumentFile(f));
        var hasDocsDir = SafeDirectoryExists(Path.Combine(cwd, "docs"));
        var hasDocumentation = hasDocsFiles || hasDocsDir;
        var kind = languages.Count > 0
            ? SituationProjectKind.Programming
            : hasDocumentation ? SituationProjectKind.Document : SituationProjectKind.Unknown;

        var docConventions = new List<string>();
        foreach (var name in s_docConventionCandidates) {
            var present = name == "docs" ? hasDocsDir : files.Contains(name);
            if (present) docConventions.Add(name);
        }
        var (isGitRepo, gitRoot) = FindGitRoot(cwd);
        return new ProjectBasics(kind, languages, requiredTools, hasDocumentation, docConventions, isGitRepo, gitRoot);
    }

    private HashSet<string> ListTopLevelFiles(string cwd) {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!_fs.DirectoryExists(cwd)) return result;
        foreach (var path in _fs.EnumerateFiles(cwd, "*", SearchOption.TopDirectoryOnly)) {
            var name = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(name)) result.Add(name);
        }
        return result;
    }

    private bool SafeDirectoryExists(string path) {
        try {
            return _fs.DirectoryExists(path);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[SITUATION] directory check failed {path}: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private (bool IsRepo, string Root) FindGitRoot(string cwd) {
        var dir = cwd;
        for (var depth = 0; depth < 32 && !string.IsNullOrEmpty(dir); depth++) {
            var gitPath = Path.Combine(dir, ".git");
            if (_fs.DirectoryExists(gitPath) || _fs.FileExists(gitPath))
                return (true, dir);
            var parent = Path.GetDirectoryName(dir);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, dir, StringComparison.OrdinalIgnoreCase)) break;
            dir = parent;
        }
        return (false, string.Empty);
    }

    private async Task<(string Branch, List<SituationCommit> Commits)> ProbeGitHistoryAsync(string repoRoot, CancellationToken cancellationToken) {
        var logTask = RunGitAsync(repoRoot, ["--no-pager", "log", "-10", "--pretty=format:%h\t%s"], cancellationToken);
        var branchTask = RunGitAsync(repoRoot, ["rev-parse", "--abbrev-ref", "HEAD"], cancellationToken);
        await Task.WhenAll(logTask, branchTask).ConfigureAwait(false);
        var logResult = await logTask.ConfigureAwait(false);
        var branchResult = await branchTask.ConfigureAwait(false);
        if (!logResult.Success) throw new InvalidOperationException($"git log failed exit={logResult.ExitCode}: {FirstLine(logResult.StandardError)}");

        var commits = new List<SituationCommit>(10);
        foreach (var rawLine in (logResult.StandardOutput ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)) {
            if (commits.Count >= 10) break;
            var line = rawLine.Trim();
            if (line.Length == 0) continue;
            var tab = line.IndexOf('\t', StringComparison.Ordinal);
            if (tab > 0) {
                commits.Add(new SituationCommit(line[..tab].Trim(), line[(tab + 1)..].Trim()));
            } else {
                var space = line.IndexOf(' ', StringComparison.Ordinal);
                commits.Add(space > 0
                    ? new SituationCommit(line[..space], line[(space + 1)..].Trim())
                    : new SituationCommit(line, string.Empty));
            }
        }
        var branch = branchResult.Success ? branchResult.StandardOutput.Trim() : string.Empty;
        if (branch == "HEAD") branch = "detached";
        return (branch, commits);
    }

    private async Task<ProcessResult> RunGitAsync(string cwd, IReadOnlyList<string> args, CancellationToken cancellationToken) {
        return await _processService.ExecuteAsync(new ProcessOptions {
            FileName = "git",
            ArgumentList = args,
            WorkingDirectory = cwd,
            TimeoutMs = 2000,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }, cancellationToken).ConfigureAwait(false);
    }

    private static EnvironmentFact? PickPresent(Dictionary<string, EnvironmentFact> facts, params string[] names) {
        foreach (var name in names) {
            if (facts.TryGetValue(name, out var fact) && fact.Present) return fact;
        }
        return facts.TryGetValue(names[0], out var fallback) ? fallback : null;
    }

    private static bool IsToolAvailable(string tool, Dictionary<string, EnvironmentFact> facts) {
        if (tool.Equals("python", StringComparison.OrdinalIgnoreCase)) {
            return facts.GetValueOrDefault("python") is { Present: true }
                || facts.GetValueOrDefault("python3") is { Present: true };
        }
        return facts.GetValueOrDefault(tool) is { Present: true };
    }

    private static bool IsDocumentFile(string fileName) {
        var ext = Path.GetExtension(fileName);
        return ext.Equals(".md", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".docx", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".doc", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".pptx", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".rst", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".adoc", StringComparison.OrdinalIgnoreCase);
    }

    private static string FirstLine(string? text) {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var line = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        return line.Length <= 120 ? line : line[..120] + "…";
    }

    private static void PruneCache() {
        var now = DateTimeOffset.UtcNow;
        var ttl = RuntimeEventSettings.RoundZeroProbeCacheTtl;
        foreach (var pair in s_cache) {
            if (now - pair.Value.At >= ttl) s_cache.TryRemove(pair.Key, out _);
        }
        while (s_cache.Count > 32) {
            var oldest = s_cache.OrderBy(static pair => pair.Value.At).FirstOrDefault();
            if (oldest.Key is null || !s_cache.TryRemove(oldest.Key, out _)) break;
        }
    }

    /// <summary>比较上一锚点与当前锚点，列出 host/cwd/toolchain/project 变化维度。</summary>
    public static SituationSwitch CompareAnchors(SituationAnchor? previous, SituationAnchor current) {
        if (previous is null || previous.IsEmpty) {
            return new SituationSwitch { HasPrevious = false, Current = current };
        }
        var aspects = new List<string>();
        var hostChanged = !string.Equals(previous.Host, current.Host, StringComparison.OrdinalIgnoreCase);
        if (hostChanged) aspects.Add("host");
        var dirChanged = !string.Equals(previous.WorkingDirectory, current.WorkingDirectory, StringComparison.OrdinalIgnoreCase);
        if (dirChanged) aspects.Add("cwd");

        var prevParts = ParseSignature(previous.Signature);
        var currParts = ParseSignature(current.Signature);
        var toolchainChanged = false;
        var projectChanged = false;
        foreach (var key in new[] { "py", "pwsh", "git" }) {
            if (!string.Equals(prevParts.GetValueOrDefault(key), currParts.GetValueOrDefault(key), StringComparison.OrdinalIgnoreCase))
                toolchainChanged = true;
        }
        foreach (var key in new[] { "project", "branch" }) {
            if (!string.Equals(prevParts.GetValueOrDefault(key), currParts.GetValueOrDefault(key), StringComparison.OrdinalIgnoreCase))
                projectChanged = true;
        }
        if (toolchainChanged) aspects.Add("toolchain");
        if (projectChanged) aspects.Add("project");
        var signatureChanged = !string.Equals(previous.Signature, current.Signature, StringComparison.OrdinalIgnoreCase);
        if (signatureChanged && !toolchainChanged && !projectChanged) aspects.Add("signature");

        return new SituationSwitch {
            HasPrevious = true,
            HostChanged = hostChanged,
            DirectoryChanged = dirChanged,
            SignatureChanged = signatureChanged,
            ToolchainChanged = toolchainChanged,
            ProjectChanged = projectChanged,
            ChangedAspects = aspects,
            Previous = previous,
            Current = current,
        };
    }

    private static Dictionary<string, string> ParseSignature(string signature) {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(signature)) return result;
        foreach (var part in signature.Split(';', StringSplitOptions.RemoveEmptyEntries)) {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) continue;
            result[part[..eq].Trim()] = part[(eq + 1)..].Trim();
        }
        return result;
    }
}