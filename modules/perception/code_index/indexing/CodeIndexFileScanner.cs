namespace JoinCode.CodeIndex;

/// <summary>
/// 代码索引文件扫描 — 工作区 .cs/.md 文件收集、排除目录过滤、已跟踪文件与已存哈希读取。
/// <para>从 <see cref="CodeIndexer"/> 拆出的独立只读职责，不持有索引写入能力。</para>
/// </summary>
internal sealed class CodeIndexFileScanner {
    private readonly IFileSystem _fs;
    private readonly InMemoryIndexStore _store;
    private readonly ILogger<CodeIndexer>? _logger;

    /// <summary>构造扫描器。</summary>
    public CodeIndexFileScanner(IFileSystem fs, InMemoryIndexStore store, ILogger<CodeIndexer>? logger) {
        _fs = fs;
        _store = store;
        _logger = logger;
    }

    /// <summary>收集工作区内的 .cs/.md 文件（跳过 bin/obj/.git/.xxx 与自定义排除目录）。</summary>
    public IReadOnlyList<string> CollectCsFiles(string workspaceRoot, IEnumerable<string>? excludePatterns) {
        // 默认排除 bin/obj/.git/.xxx — 避免扫描编译产物和临时目录
        var excludes = (excludePatterns ?? [])
            .Select(p => p.TrimEnd('/', '\\'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 强制加入 bin/obj/.git/.xxx (用户明确要求跳过 bin/obj) — 委托 CodeIndexExcludedDirCatalog
        foreach (var forced in CodeIndexExcludedDirCatalog.DefaultExcludedDirs) {
            excludes.Add(forced);
        }

        var result = new List<string>();
        CollectCsFilesRecursive(workspaceRoot, excludes, result);
        return result;
    }

    private void CollectCsFilesRecursive(string currentDir, HashSet<string> excludes, List<string> result) {
        var pending = new Stack<(string Dir, bool Expanded)>();
        pending.Push((currentDir, false));
        while (pending.Count > 0) {
            var (dir, expanded) = pending.Pop();
            if (expanded) {
                CollectFilesInDirectory(dir, result);
                continue;
            }

            try {
                var subDirs = new List<string>();
                foreach (var subDir in _fs.EnumerateDirectories(dir, "*", SearchOption.TopDirectoryOnly)) {
                    var span = subDir.AsSpan();
                    var lastSep = span.LastIndexOfAny(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    var dirName = lastSep >= 0 ? span[(lastSep + 1)..] : span;
                    if (!excludes.Contains(dirName.ToString())) {
                        subDirs.Add(subDir);
                    }
                }
                pending.Push((dir, true));
                for (var i = subDirs.Count - 1; i >= 0; i--) pending.Push((subDirs[i], false));
            } catch (UnauthorizedAccessException ex) { _logger?.LogWarning(ex, "CodeIndexer: 扫描目录时访问被拒绝"); }
        }
    }

    private void CollectFilesInDirectory(string dir, List<string> result) {
        try {
            foreach (var file in _fs.EnumerateFiles(dir, "*.cs", SearchOption.TopDirectoryOnly)) {
                result.Add(file);
            }
            foreach (var file in _fs.EnumerateFiles(dir, "*.md", SearchOption.TopDirectoryOnly)) {
                result.Add(file);
            }
        } catch (UnauthorizedAccessException ex) { _logger?.LogWarning(ex, "CodeIndexer: 扫描目录时访问被拒绝"); }
    }

    /// <summary>按通配模式收集工作区顶层文件（如 *.slnx / *.csproj）。</summary>
    public List<string> CollectFiles(string workspaceRoot, string pattern) {
        var result = new List<string>();
        try {
            foreach (var file in _fs.EnumerateFiles(workspaceRoot, pattern, SearchOption.TopDirectoryOnly)) {
                result.Add(file);
            }
        } catch (UnauthorizedAccessException ex) { _logger?.LogWarning(ex, "CodeIndexer: 按模式 {Pattern} 收集文件时访问被拒绝", pattern); }
        return result;
    }

    /// <summary>批量读取已存哈希（来自索引快照的文件跟踪表）。</summary>
    public Dictionary<string, string> BatchGetStoredHashes(IReadOnlyList<string> filePaths) {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (filePaths.Count == 0) return result;

        var snap = _store.GetSnapshot();
        foreach (var fp in filePaths) {
            if (snap.FileTracking.TryGetValue(fp, out var entry)) {
                result[fp] = entry.Hash;
            }
        }
        return result;
    }

    /// <summary>读取工作区范围内已被索引跟踪的文件路径。</summary>
    public IReadOnlyList<string> GetTrackedFilesInWorkspace(string workspaceRoot) {
        var snap = _store.GetSnapshot();
        return snap.FileTracking.Keys
            .Where(p => p.StartsWith(workspaceRoot, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }
}