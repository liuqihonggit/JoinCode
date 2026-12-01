namespace Core.Query.DToT;

/// <summary>单路检索命中记录。</summary>
/// <param name="Source">来源：git / docs / memory。</param>
/// <param name="Query">实际执行的检索式。</param>
/// <param name="HitCount">命中条数。</param>
/// <param name="TopRefs">前 N 条引用（commit 行 / 文件:行号）。</param>
internal sealed record DToTProbeHit(string Source, string Query, int HitCount, string[] TopRefs);

/// <summary>S1 三路历史检索结果。</summary>
/// <param name="Hits">各来源命中记录。</param>
internal sealed record DToTHistoryProbeResult(IReadOnlyList<DToTProbeHit> Hits) {
    /// <summary>三路命中总数。</summary>
    public int TotalHits => Hits.Sum(hit => hit.HitCount);

    /// <summary>命中来源（逗号分隔）。</summary>
    public string Sources => string.Join(",", Hits.Where(hit => hit.HitCount > 0).Select(hit => hit.Source));
}

/// <summary>S2 完成度验证结果。</summary>
/// <param name="Verdict">完成度判定。</param>
/// <param name="EvidenceText">可直接回显的证据摘要。</param>
/// <param name="TopRefs">代表性命中位置。</param>
internal sealed record DToTCompletionProbeResult(CompletionVerdict Verdict, string EvidenceText, string[] TopRefs);

/// <summary>S2b 缺陷/变更级代码检索结果。</summary>
/// <param name="HitCount">命中文件数。</param>
/// <param name="EvidenceText">可直接回显的证据摘要。</param>
/// <param name="TopRefs">代表性命中位置。</param>
internal sealed record DToTCodeProbeResult(int HitCount, string EvidenceText, string[] TopRefs);

/// <summary>
/// 确定性探针执行器接口 — 把 S1/S2 的检索行为与状态机解耦，纯内存测试可注入假实现。
/// </summary>
internal interface IDToTProbeExecutor {
    /// <summary>三路并行历史检索。</summary>
    /// <param name="taskDescription">任务描述。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>检索结果。</returns>
    Task<DToTHistoryProbeResult> SearchHistoryAsync(string taskDescription, CancellationToken ct);

    /// <summary>实现/测试存在性验证。</summary>
    /// <param name="taskDescription">任务描述（关键词唯一来源，避免 commit/路径噪声放大误判）。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>完成度结果。</returns>
    Task<DToTCompletionProbeResult> VerifyCompletionAsync(string taskDescription, CancellationToken ct);

    /// <summary>缺陷/变更描述级代码检索（2b/2c 的「搜索代码」一半）。</summary>
    /// <param name="description">用户对缺陷/技术要求的描述。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>相关代码命中。</returns>
    Task<DToTCodeProbeResult> SearchCodeAsync(string description, CancellationToken ct);
}

/// <summary>
/// 确定性探针执行器 — git log / docs 全文 / 记忆目录 / 符号与测试文件。
/// <para>
/// 全部按「只读 + 有文件数上限」实现，避免把一次查询拖成全仓扫描；
/// 任何单路失败都只让该路记 0 命中，不影响另外两路（D-ToT 是增强，不是关卡）。
/// </para>
/// </summary>
internal sealed class DToTProbeExecutor : IDToTProbeExecutor {
    private const int GitLogLimit = 300;
    private const int MaxDocFiles = 4000;
    private const int MaxMemoryFiles = 1000;
    private const int MaxCodeFiles = 6000;
    private const int MaxRefs = 5;
    private const long MaxFileBytes = 512 * 1024;

    private readonly string _workspaceRoot;
    private readonly IGitCommandRunner? _gitCommandRunner;
    private readonly IFileSystem _fileSystem;
    private readonly string _memoryDirectory;

    /// <summary>
    /// 构造探针执行器。
    /// </summary>
    /// <param name="workspaceRoot">工作区根目录（通常为 <see cref="Environment.CurrentDirectory"/>）。</param>
    /// <param name="gitCommandRunner">git 执行器；为空时跳过 git 路。</param>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <param name="memoryDirectory">记忆目录；为空时用默认值。</param>
    public DToTProbeExecutor(string workspaceRoot, IGitCommandRunner? gitCommandRunner, IFileSystem fileSystem, string? memoryDirectory = null) {
        _workspaceRoot = string.IsNullOrWhiteSpace(workspaceRoot) ? Environment.CurrentDirectory : workspaceRoot;
        _gitCommandRunner = gitCommandRunner;
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _memoryDirectory = string.IsNullOrWhiteSpace(memoryDirectory) ? AppDataConstants.Paths.MemoryDirectory : memoryDirectory;
    }

    /// <inheritdoc />
    public async Task<DToTHistoryProbeResult> SearchHistoryAsync(string taskDescription, CancellationToken ct) {
        var keywords = DToTKeywordExtractor.Extract(taskDescription);
        if (keywords.Length == 0) {
            return new DToTHistoryProbeResult([]);
        }

        var hits = new List<DToTProbeHit>(3);
        var elapsed = Stopwatch.StartNew();
        hits.Add(await SearchGitLogAsync(keywords, ct).ConfigureAwait(false));
        var gitMs = elapsed.ElapsedMilliseconds;
        elapsed.Restart();
        hits.Add(await SearchDocsAsync(keywords, ct).ConfigureAwait(false));
        var docsMs = elapsed.ElapsedMilliseconds;
        elapsed.Restart();
        hits.Add(SearchDirectory(
            "memory",
            [_memoryDirectory],
            ["*.md", "*.jsonl"],
            MaxMemoryFiles,
            keywords,
            ct));
        var memoryMs = elapsed.ElapsedMilliseconds;
        Diag.WriteLine($"[DTOT-S1-TIME] git={gitMs}ms, docs={docsMs}ms, memory={memoryMs}ms");
        return new DToTHistoryProbeResult(hits);
    }

    /// <summary>docs 检索 — 优先 git grep（已跟踪文档，毫秒级），不可用才逐文件扫描。</summary>
    private async Task<DToTProbeHit> SearchDocsAsync(string[] keywords, CancellationToken ct) {
        const string source = "docs";
        var query = $"{source}: implemented,proposed (keywords: {string.Join("|", keywords)})";
        var files = await TryGitGrepFilesAsync(keywords, "docs", ct).ConfigureAwait(false);
        if (files is not null) {
            var matched = files
                .Where(file => file.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                    && (file.StartsWith("docs/implemented/", StringComparison.OrdinalIgnoreCase)
                        || file.StartsWith("docs/proposed/", StringComparison.OrdinalIgnoreCase)))
                .ToArray();
            return new DToTProbeHit(source, query, matched.Length, matched.Take(MaxRefs).ToArray());
        }

        return SearchDirectory(
            source,
            [Path.Combine(_workspaceRoot, "docs", "implemented"), Path.Combine(_workspaceRoot, "docs", "proposed")],
            ["*.md"],
            MaxDocFiles,
            keywords,
            ct);
    }

    /// <inheritdoc />
    public async Task<DToTCompletionProbeResult> VerifyCompletionAsync(string taskDescription, CancellationToken ct) {
        var keywords = DToTKeywordExtractor.Extract(taskDescription);
        if (keywords.Length == 0) {
            return new DToTCompletionProbeResult(CompletionVerdict.Absent, "关键词为空，未做代码检索", []);
        }

        // 优先 git grep（C 实现，毫秒级）；不可用时才退回文件系统扫描，避免把一次查询拖成全仓读盘
        var gitFiles = await TryGitGrepFilesAsync(keywords, "*.cs", ct).ConfigureAwait(false);
        if (gitFiles is not null) {
            var gitCodeHits = 0;
            var gitTestHits = 0;
            var gitRefs = new List<string>();
            foreach (var file in gitFiles) {
                ct.ThrowIfCancellationRequested();
                if (IsTestPath(file)) {
                    gitTestHits++;
                } else {
                    gitCodeHits++;
                }

                if (gitRefs.Count < MaxRefs) {
                    gitRefs.Add(file);
                }
            }

            return new DToTCompletionProbeResult(
                Classify(gitCodeHits, gitTestHits),
                $"git grep 关键词 {string.Join("|", keywords)}：代码命中 {gitCodeHits} 个文件，测试命中 {gitTestHits} 个文件",
                gitRefs.ToArray());
        }

        var roots = new[] { Path.Combine(_workspaceRoot, "modules"), Path.Combine(_workspaceRoot, "test") }
            .Where(_fileSystem.DirectoryExists)
            .ToArray();
        if (roots.Length == 0) {
            return new DToTCompletionProbeResult(CompletionVerdict.Absent, "未找到 modules/test 目录", []);
        }

        var codeHits = 0;
        var testHits = 0;
        var refs = new List<string>();
        var scanned = 0;
        var completed = false;
        foreach (var root in roots) {
            foreach (var file in EnumerateSourceFiles(root, "*.cs", MaxCodeFiles - scanned)) {
                ct.ThrowIfCancellationRequested();
                scanned++;
                if (!TryReadText(file, out var text) || !ContainsAny(text, keywords)) {
                    continue;
                }

                if (IsTestPath(file)) {
                    testHits++;
                } else {
                    codeHits++;
                }

                if (refs.Count < MaxRefs) {
                    refs.Add(RelativePath(file));
                }

                if (codeHits >= 3 && testHits >= 3) {
                    completed = true;
                    break;
                }
            }

            if (completed) {
                break;
            }
        }

        return new DToTCompletionProbeResult(
            Classify(codeHits, testHits),
            $"关键词 {string.Join("|", keywords)}：代码命中 {codeHits} 个文件，测试命中 {testHits} 个文件",
            refs.ToArray());
    }

    /// <inheritdoc />
    public async Task<DToTCodeProbeResult> SearchCodeAsync(string description, CancellationToken ct) {
        var keywords = DToTKeywordExtractor.Extract(description);
        if (keywords.Length == 0) {
            return new DToTCodeProbeResult(0, "缺陷/变更描述无可检索关键词", []);
        }

        var files = await TryGitGrepFilesAsync(keywords, "*.cs", ct).ConfigureAwait(false);
        if (files is not null) {
            return new DToTCodeProbeResult(
                files.Length,
                $"git grep 关键词 {string.Join("|", keywords)}：相关代码文件 {files.Length} 个",
                files.Take(MaxRefs).ToArray());
        }

        var refs = new List<string>();
        var hits = 0;
        foreach (var root in new[] { Path.Combine(_workspaceRoot, "modules"), Path.Combine(_workspaceRoot, "test") }.Where(_fileSystem.DirectoryExists)) {
            foreach (var file in EnumerateSourceFiles(root, "*.cs", MaxCodeFiles)) {
                ct.ThrowIfCancellationRequested();
                if (!TryReadText(file, out var text) || !ContainsAny(text, keywords)) {
                    continue;
                }

                hits++;
                if (refs.Count < MaxRefs) {
                    refs.Add(RelativePath(file));
                }
            }
        }

        return new DToTCodeProbeResult(hits, $"关键词 {string.Join("|", keywords)}：相关代码文件 {hits} 个", refs.ToArray());
    }

    /// <summary>用 <c>git grep -l</c> 一次列出命中文件；不可用或失败返回 <see langword="null"/>。</summary>
    /// <param name="keywords">检索关键词。</param>
    /// <param name="pathspec">git 路径过滤（如 <c>*.cs</c> / <c>docs</c>）。</param>
    /// <param name="ct">取消令牌。</param>
    private async Task<string[]?> TryGitGrepFilesAsync(string[] keywords, string pathspec, CancellationToken ct) {
        if (_gitCommandRunner is null) {
            return null;
        }

        var arguments = new StringBuilder("grep -l -i -F --no-color");
        foreach (var keyword in keywords) {
            arguments.Append(" -e \"").Append(keyword).Append('"');
        }
        arguments.Append(" -- \"").Append(pathspec).Append('"');

        try {
            var result = await _gitCommandRunner.ExecuteAsync(arguments.ToString(), _workspaceRoot, ct).ConfigureAwait(false);
            if (result.ExitCode is not (0 or 1)) {
                Diag.WriteLine($"[DTOT-GREP] git grep 不可用（ExitCode={result.ExitCode}, pathspec={pathspec}），退回文件扫描");
                return null;
            }

            return result.Output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(file => !file.Contains("Binary file", StringComparison.OrdinalIgnoreCase))
                .ToArray();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[DTOT-GREP] git grep 异常（pathspec={pathspec}），退回文件扫描: {ex.Message}");
            return null;
        }
    }

    private static CompletionVerdict Classify(int codeHits, int testHits) =>
        codeHits > 0
            ? (testHits > 0 ? CompletionVerdict.Fully : CompletionVerdict.Partial)
            : (testHits > 0 ? CompletionVerdict.Partial : CompletionVerdict.Absent);

    private async Task<DToTProbeHit> SearchGitLogAsync(string[] keywords, CancellationToken ct) {
        const string source = "git";
        var query = $"git log --oneline -n {GitLogLimit} (keywords: {string.Join("|", keywords)})";
        if (_gitCommandRunner is null) {
            return new DToTProbeHit(source, query, 0, []);
        }

        try {
            var result = await _gitCommandRunner.ExecuteAsync($"log --no-decorate --oneline -n {GitLogLimit}", _workspaceRoot, ct).ConfigureAwait(false);
            if (!result.Success) {
                return new DToTProbeHit(source, query, 0, []);
            }

            var matches = result.Output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(line => ContainsAny(line, keywords))
                .ToList();
            var refs = matches.Take(MaxRefs).Select(line => line.Length > 120 ? line[..120] : line).ToArray();
            return new DToTProbeHit(source, query, matches.Count, refs);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[DTOT-S1] git 检索失败: {ex.Message}");
            return new DToTProbeHit(source, query, 0, []);
        }
    }

    private DToTProbeHit SearchDirectory(
        string source,
        string[] directories,
        string[] patterns,
        int maxFiles,
        string[] keywords,
        CancellationToken ct) {
        var existing = directories.Where(_fileSystem.DirectoryExists).ToArray();
        var query = $"{source}: {string.Join(",", directories.Select(Path.GetFileName))} (keywords: {string.Join("|", keywords)})";
        if (existing.Length == 0) {
            return new DToTProbeHit(source, query, 0, []);
        }

        var hits = 0;
        var refs = new List<string>();
        var scanned = 0;
        foreach (var directory in existing) {
            foreach (var pattern in patterns) {
                foreach (var file in EnumerateSourceFiles(directory, pattern, maxFiles - scanned)) {
                    ct.ThrowIfCancellationRequested();
                    scanned++;
                    if (!TryReadText(file, out var text)) {
                        continue;
                    }

                    var line = FindFirstMatchingLine(text, keywords);
                    if (line <= 0) {
                        continue;
                    }

                    hits++;
                    if (refs.Count < MaxRefs) {
                        refs.Add($"{RelativePathOf(file, directory)}:{line}");
                    }
                }
            }
        }

        return new DToTProbeHit(source, query, hits, refs.ToArray());
    }

    private IEnumerable<string> EnumerateSourceFiles(string root, string pattern, int remaining) {
        if (remaining <= 0) {
            yield break;
        }

        string[] files;
        try {
            files = _fileSystem.GetFiles(root, pattern, SearchOption.AllDirectories);
        } catch (Exception) {
            yield break;
        }

        var yielded = 0;
        foreach (var file in files) {
            if (IsExcludedPath(file)) {
                continue;
            }

            yield return file;
            if (++yielded >= remaining) {
                yield break;
            }
        }
    }

    private static bool IsExcludedPath(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
        || path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
        || path.Contains($"{Path.DirectorySeparatorChar}artifacts{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
        || path.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
        || path.Contains($"{Path.DirectorySeparatorChar}.xxx{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    private static bool IsTestPath(string path) =>
        path.Contains("_tests", StringComparison.OrdinalIgnoreCase)
        || path.Contains("tests", StringComparison.OrdinalIgnoreCase)
        || Path.GetFileName(path).EndsWith("Tests.cs", StringComparison.OrdinalIgnoreCase);

    private bool TryReadText(string file, out string text) {
        text = string.Empty;
        try {
            if (_fileSystem.GetFileLength(file) > MaxFileBytes) {
                return false;
            }

            using var stream = _fileSystem.OpenRead(file);
            using var reader = new StreamReader(stream);
            text = reader.ReadToEnd();
            return true;
        } catch (Exception) {
            return false;
        }
    }

    private static bool ContainsAny(string text, string[] keywords) =>
        keywords.Any(keyword => text.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    private static int FindFirstMatchingLine(string text, string[] keywords) {
        var lineNumber = 0;
        foreach (var line in text.Split('\n')) {
            lineNumber++;
            if (ContainsAny(line, keywords)) {
                return lineNumber;
            }
        }
        return 0;
    }

    private string RelativePath(string file) => RelativePathOf(file, _workspaceRoot);

    private static string RelativePathOf(string file, string root) {
        try {
            var relative = Path.GetRelativePath(root, file);
            return relative.Replace('\\', '/');
        } catch (ArgumentException) {
            return file;
        }
    }
}

/// <summary>
/// 关键词提取 — 只保留「有区分度」的检索词：ASCII 标识符 + 中文四字滑窗，过滤通用动词/名词。
/// <para>
/// 这不是语义理解，是确定性启发式：漏判的代价只是不走 D-ToT（放行旧链路），
/// 因此宁可少提取几个词，也不要让「实现」「功能」这类通用词把任意任务都判成"已实现"。
/// </para>
/// </summary>
internal static partial class DToTKeywordExtractor {
    private const int MaxKeywords = 8;
    private const int CjkGramLength = 4;

    private static readonly FrozenSet<string> Generic = new[] {
        "实现", "优化", "编译", "功能", "代码", "测试", "提示词", "设计", "修复", "配置",
        "系统", "状态", "文档", "工程", "流程", "接口", "数据", "服务", "任务", "方案",
        "问题", "方法", "支持", "增加", "新增", "删除", "修改", "重构", "迁移", "对齐",
        "完成", "需求", "目前", "现在", "这个", "那个", "什么", "如何", "可以", "需要",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// 从任务描述中提取检索关键词（去重、保持出现顺序、上限 8 个）。
    /// </summary>
    /// <param name="text">任务描述。</param>
    /// <returns>关键词数组；无可用词时为空数组。</returns>
    public static string[] Extract(string text) {
        if (string.IsNullOrWhiteSpace(text)) {
            return [];
        }

        var result = new List<string>(MaxKeywords);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match match in AsciiTokenRegex().Matches(text)) {
            Add(match.Value);
        }

        foreach (Match match in CjkRunRegex().Matches(text)) {
            var run = match.Value;
            for (var start = 0; start + CjkGramLength <= run.Length; start++) {
                Add(run.Substring(start, CjkGramLength));
            }
        }

        return result.ToArray();

        void Add(string candidate) {
            if (result.Count >= MaxKeywords || candidate.Length < 2 || Generic.Contains(candidate)) {
                return;
            }

            if (seen.Add(candidate)) {
                result.Add(candidate);
            }
        }
    }

    [GeneratedRegex(@"[A-Za-z_][A-Za-z0-9_\.\-]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex AsciiTokenRegex();

    [GeneratedRegex(@"[\u4e00-\u9fff]+", RegexOptions.CultureInvariant)]
    private static partial Regex CjkRunRegex();
}
